using System.Net;
using System.Text;
using System.Text.Json;
using Genie.Api.Models;
using Genie.Api.Services.Genie;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace Genie.Api.Tests;

public class GenieExternalProviderTests
{
    [Theory]
    [InlineData(false, "[1,2]", 2)]
    [InlineData(false, "[1,1]", 1)]
    [InlineData(false, "[1,3]", 1)]
    [InlineData(true, "[1,2]", 2)]
    public async Task Chat_UsesProviderFormatAndKeepsOnlyValidReferences(bool useDashScope, string citations,
        int expected)
    {
        var settings = useDashScope ? DashScopeSettings() : Settings();
        var posts = new[] { Evidence(), Evidence() };
        using var handler = new ModelHandler(async request =>
        {
            var body = await request.Content!.ReadAsStringAsync();
            Assert.DoesNotContain("PrivateNickname", body);
            using var json = JsonDocument.Parse(body);
            var payload = json.RootElement;
            Assert.Equal(settings.ChatDeployment, payload.GetProperty("model").GetString());
            if (useDashScope)
            {
                Assert.Equal("/compatible-mode/v1/chat/completions", request.RequestUri!.AbsolutePath);
                Assert.Equal("Bearer local-test-key", request.Headers.Authorization?.ToString());
                Assert.Equal(800, payload.GetProperty("max_tokens").GetInt32());
                Assert.False(payload.GetProperty("enable_thinking").GetBoolean());
                Assert.Equal("json_object", payload.GetProperty("response_format").GetProperty("type").GetString());
                Assert.False(payload.TryGetProperty("max_completion_tokens", out _));
                Assert.False(payload.TryGetProperty("store", out _));
            }
            else
            {
                Assert.Equal("/openai/v1/chat/completions", request.RequestUri!.AbsolutePath);
                Assert.Equal("local-test-key", Assert.Single(request.Headers.GetValues("api-key")));
                Assert.Equal(800, payload.GetProperty("max_completion_tokens").GetInt32());
                Assert.False(payload.GetProperty("store").GetBoolean());
            }

            return JsonSerializer.Serialize(new
            {
                choices = new[]
                {
                    new { finish_reason = "stop", message = new { content = $$"""{"answer":"A grounded answer","citations":{{citations}}}""" } }
                }
            });
        });
        var generator = new ExternalGenieAnswerGenerator(new GenieModelClient(handler, settings));
        var answer = await generator.GenerateAsync("Explain this topic.", posts, CancellationToken.None);

        Assert.True(answer.UsedModel);
        Assert.Equal(expected, answer.CitedPostIds!.Count);
        Assert.All(answer.CitedPostIds, id => Assert.Contains(id, posts.Select(post => post.PostId)));
    }

    [Fact]
    public async Task Chat_WithoutEvidence_UsesGeneralInstructionsAndAcceptsEmptyCitations()
    {
        string? system = null;
        using var handler = new ModelHandler(async request =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var messages = json.RootElement.GetProperty("messages");
            system = messages[0].GetProperty("content").GetString();
            Assert.Contains("\"evidence\":[]", messages[1].GetProperty("content").GetString());
            return JsonSerializer.Serialize(new
            {
                choices = new[]
                {
                    new { finish_reason = "stop", message = new { content = """{"answer":"通用建议","citations":[]}""" } }
                }
            });
        });
        var answer = await new ExternalGenieAnswerGenerator(new GenieModelClient(handler, Settings()))
            .GenerateAsync("Explain this topic.", [], CancellationToken.None);

        Assert.Equal(ExternalGenieAnswerGenerator.GeneralInstructions, system);
        Assert.True(answer.UsedModel);
        Assert.Equal("通用建议", answer.Answer);
        Assert.Empty(answer.CitedPostIds!);
    }

    [Fact]
    public async Task EmbeddingOrdersResponseByIndex()
    {
        using var handler = new ModelHandler(request =>
        {
            Assert.Equal("/openai/v1/embeddings", request.RequestUri!.AbsolutePath);
            return Task.FromResult("""{"data":[{"index":1,"embedding":[0,1]},{"index":0,"embedding":[1,0]}]}""");
        });
        var vectors = await new GenieModelClient(handler, Settings()).EmbedAsync(["question", "source"], CancellationToken.None);
        Assert.Equal(new float[] { 1, 0 }, vectors[0]);
        Assert.Equal(new float[] { 0, 1 }, vectors[1]);
    }

    [Fact]
    public async Task DashScopeEmbedding_SplitsRequestsAndPreservesInputOrder()
    {
        var inputs = Enumerable.Range(1, 33).Select(value => value.ToString()).ToArray();
        var batchSizes = new List<int>();
        using var handler = new ModelHandler(async request =>
        {
            Assert.Equal("/compatible-mode/v1/embeddings", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer local-test-key", request.Headers.Authorization?.ToString());
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("text-embedding-v4", json.RootElement.GetProperty("model").GetString());
            Assert.Equal("float", json.RootElement.GetProperty("encoding_format").GetString());
            var batch = json.RootElement.GetProperty("input").Deserialize<string[]>()!;
            batchSizes.Add(batch.Length);
            var data = batch.Select((value, index) => new { index, embedding = new[] { float.Parse(value) } }).Reverse();
            return JsonSerializer.Serialize(new { data });
        });

        var vectors = await new GenieModelClient(handler, DashScopeSettings()).EmbedAsync(inputs, CancellationToken.None);

        Assert.Equal(new[] { 10, 10, 10, 3 }, batchSizes);
        Assert.Equal(Enumerable.Range(1, 33).Select(value => (float)value), vectors.Select(vector => Assert.Single(vector)));
    }

    [RequiresPgvector]
    public async Task Pgvector_UsesRealRankingAndOnlyCurrentAuthorizedPosts()
    {
        var connectionString = Environment.GetEnvironmentVariable("GENIE_TEST_PGVECTOR_CONNECTION")!;

        var ct = CancellationToken.None;
        await using var db = TestDb.Create();
        await using var pg = NpgsqlDataSource.Create(connectionString);
        var user = await TestDb.CreateUserAsync(db, "vector-user@test.com");
        var other = await TestDb.CreateUserAsync(db, "vector-other@test.com");
        var board = (await TestDb.CreateCourseAsync(db, user.Id, "software")).CourseBoard!;
        var otherBoard = (await TestDb.CreateCourseAsync(db, other.Id, "restricted")).CourseBoard!;
        var related = new Post { Board = board, Author = user, Title = "Relevant", Content = "Matching evidence" };
        var irrelevant = new Post { Board = board, Author = user, Title = "Unrelated", Content = "Different subject" };
        var excluded = new Post { Board = board, Author = user, Title = "Excluded", Content = "Matching evidence" };
        var privatePost = new Post { Board = otherBoard, Author = other, Title = "Restricted", Content = "Matching evidence" };
        db.Posts.AddRange(related, irrelevant, excluded, privatePost);
        await db.SaveChangesAsync(ct);
        var settings = Settings();
        var embeddings = new DeterministicEmbedding();
        var retriever = new PgvectorConceptRetriever(db, new PgvectorEmbeddingStore(pg, settings), embeddings,
            new KeywordConceptRetriever(db), GenieTestFactory.Configuration(),
            NullLogger<PgvectorConceptRetriever>.Instance);

        var results = await retriever.RetrieveAsync(user.Id, "Target question", [], 5, ct, excluded.Id);
        Assert.Equal(related.Id, Assert.Single(results).PostId);
        Assert.Equal(3, embeddings.LastBatch.Length);
        Assert.DoesNotContain(embeddings.LastBatch, input => input.Contains("Restricted") || input.Contains("Excluded"));

        Assert.Equal(related.Id, Assert.Single(await retriever.RetrieveAsync(user.Id, "Target question", [], 5, ct,
            excluded.Id)).PostId);
        Assert.Single(embeddings.LastBatch);

        related.Title = "Unrelated edited";
        await db.SaveChangesAsync(ct);
        Assert.Empty(await retriever.RetrieveAsync(user.Id, "Target question", [], 5, ct, excluded.Id));
        Assert.Equal(2, embeddings.LastBatch.Length);

        related.Title = "Relevant again";
        await db.SaveChangesAsync(ct);
        Assert.Equal(related.Id, Assert.Single(await retriever.RetrieveAsync(user.Id, "Target question", [], 5, ct,
            excluded.Id)).PostId);

        db.Posts.Remove(related);
        await db.SaveChangesAsync(ct);
        Assert.Empty(await retriever.RetrieveAsync(user.Id, "Target question", [], 5, ct, excluded.Id));
    }

    private sealed class RequiresPgvectorAttribute : FactAttribute
    {
        public RequiresPgvectorAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GENIE_TEST_PGVECTOR_CONNECTION")))
                Skip = "Set GENIE_TEST_PGVECTOR_CONNECTION to run against PostgreSQL with pgvector.";
        }
    }

    private static RetrievedPost Evidence() =>
        new(Guid.NewGuid(), "Course", "Title", "Source text", "PrivateNickname", DateTime.Now, 1);

    private static GenieModelOptions Settings() => new()
    {
        BaseUrl = "https://genie.test/openai/v1/",
        ApiKey = "local-test-key",
        ChatDeployment = "chat-test",
        EmbeddingDeployment = "embed-test"
    };

    private static GenieModelOptions DashScopeSettings() => new()
    {
        Provider = "DashScope",
        BaseUrl = "https://genie.test/compatible-mode/v1",
        AuthMode = "Bearer",
        ApiKey = "local-test-key",
        ChatDeployment = "qwen3.8-flash",
        EmbeddingDeployment = "text-embedding-v4"
    };

    private sealed class DeterministicEmbedding : IGenieEmbeddingClient
    {
        public string[] LastBatch { get; private set; } = [];

        public Task<float[][]> EmbedAsync(string[] input, CancellationToken cancellationToken)
        {
            LastBatch = input;
            return Task.FromResult(input.Select(value => value.StartsWith("Unrelated", StringComparison.Ordinal)
                ? new float[] { 0, 1 } : new float[] { 1, 0 }).ToArray());
        }
    }

    private sealed class ModelHandler(Func<HttpRequestMessage, Task<string>> respond)
        : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => new(HttpStatusCode.OK) { Content = new StringContent(await respond(request), Encoding.UTF8, "application/json") };
    }
}
