using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Genie.Api.Services.Genie;

internal sealed class GenieModelOptions
{
    public string Provider { get; init; } = "AzureOpenAI";
    public string BaseUrl { get; init; } = "";
    public string ApiKey { get; init; } = "";
    public string AuthMode { get; init; } = "ApiKey";
    public string ChatDeployment { get; init; } = "";
    public string EmbeddingDeployment { get; init; } = "";

    public bool IsDashScope => Provider == "DashScope";

    public void Validate()
    {
        if (Provider is not ("AzureOpenAI" or "DashScope"))
            throw new InvalidOperationException("Genie:Model:Provider must be AzureOpenAI or DashScope.");

        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || string.IsNullOrWhiteSpace(ApiKey) || AuthMode is not ("ApiKey" or "Bearer"))
            throw new InvalidOperationException("Genie 模型接入需要 HTTPS BaseUrl、ApiKey 和有效的 AuthMode。");
    }
}

internal interface IGenieEmbeddingClient
{
    Task<float[][]> EmbedAsync(string[] input, CancellationToken cancellationToken);
}

/// <summary>学校模型的对话入口，Genie 问答与论坛回复共用同一份接入配置。</summary>
public interface IGenieChatCompletion
{
    Task<string> ChatAsync(string instructions, string input, CancellationToken cancellationToken);
}

internal sealed class GenieModelClient(IHttpClientFactory httpClients, GenieModelOptions options)
    : IGenieEmbeddingClient, IGenieChatCompletion
{
    public const string ClientName = "GenieModel";
    private const int DashScopeEmbeddingBatchSize = 10;
    private const int AnswerTokenLimit = 800;

    public async Task<string> ChatAsync(string instructions, string input, CancellationToken cancellationToken)
    {
        var messages = new[] { new { role = "system", content = instructions }, new { role = "user", content = input } };
        object body = options.IsDashScope
            ? new
            {
                model = options.ChatDeployment,
                messages,
                max_tokens = AnswerTokenLimit,
                enable_thinking = false,
                response_format = new { type = "json_object" }
            }
            : new { model = options.ChatDeployment, messages, max_completion_tokens = AnswerTokenLimit, store = false };

        using var response = await SendAsync("chat/completions", body, cancellationToken);
        if (response.RootElement.ValueKind == JsonValueKind.Object
            && response.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array
            && choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object
            && choices[0].TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String
            && finish.GetString() == "stop" && choices[0].TryGetProperty("message", out var message)
            && message.ValueKind == JsonValueKind.Object
            && message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
            return content.GetString()!;

        return "";
    }

    public async Task<float[][]> EmbedAsync(string[] input, CancellationToken cancellationToken)
    {
        if (!options.IsDashScope || input.Length <= DashScopeEmbeddingBatchSize)
            return await EmbedBatchAsync(input, cancellationToken);

        var vectors = new List<float[]>(input.Length);
        foreach (var batch in input.Chunk(DashScopeEmbeddingBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            vectors.AddRange(await EmbedBatchAsync(batch, cancellationToken));
        }

        if (vectors.Any(vector => vector.Length != vectors[0].Length))
            throw new HttpRequestException("Genie embedding batches returned inconsistent dimensions.");

        return vectors.ToArray();
    }

    private async Task<float[][]> EmbedBatchAsync(string[] input, CancellationToken cancellationToken)
    {
        using var response = await SendAsync("embeddings", new
        {
            model = options.EmbeddingDeployment,
            input,
            encoding_format = "float"
        }, cancellationToken);
        try
        {
            var vectors = new float[input.Length][];
            foreach (var item in response.RootElement.GetProperty("data").EnumerateArray())
            {
                var index = item.GetProperty("index").GetInt32();
                if (index < 0 || index >= vectors.Length || vectors[index] is not null)
                    throw new HttpRequestException("Genie embedding 响应包含无效的索引。");
                var vector = item.GetProperty("embedding").EnumerateArray().Select(value => value.GetSingle()).ToArray();
                if (vector.Length == 0 || vector.Any(value => !float.IsFinite(value)) || vector.All(value => value == 0))
                    throw new HttpRequestException("Genie embedding 响应包含无效向量。");
                vectors[index] = vector;
            }

            if (vectors.Any(vector => vector is null || vector.Length != vectors[0].Length))
                throw new HttpRequestException("Genie embedding 响应缺少向量或维度不一致。");
            return vectors;
        }
        catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new HttpRequestException("Genie embedding 响应格式错误。");
        }
    }

    private async Task<JsonDocument> SendAsync(string route, object body, CancellationToken cancellationToken)
    {
        using var client = httpClients.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.BaseUrl.TrimEnd('/')}/{route}")
        {
            Content = JsonContent.Create(body)
        };
        if (options.AuthMode == "Bearer")
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        else
            request.Headers.Add("api-key", options.ApiKey);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            throw new HttpRequestException("Genie 模型响应不是有效 JSON。");
        }
    }
}
