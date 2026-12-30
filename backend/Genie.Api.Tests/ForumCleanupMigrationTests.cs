using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Genie.Api.Tests;

[Collection("PostgreSQL")]
public sealed class ForumCleanupMigrationTests
{
    [Fact]
    public async Task SqlitePreservesHumanReplies()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        await using var db = new GenieDbContext(new DbContextOptionsBuilder<GenieDbContext>()
            .UseSqlite(connection).Options);
        await VerifyAsync(db);
        await using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA foreign_key_check";
        Assert.Null(await check.ExecuteScalarAsync());
    }

    [PostgresTests.RequiresPostgres]
    public async Task PostgresPreservesHumanReplies()
    {
        // 单独的 schema 保证回滚测试不接触其他测试表。
        var schema = "cleanup_" + Guid.NewGuid().ToString("N");
        var options = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("GENIE_TEST_POSTGRES"))
            { SearchPath = schema, Pooling = false };
        await using var connection = new NpgsqlConnection(options.ConnectionString);
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", connection);
        await create.ExecuteNonQueryAsync();
        try
        {
            await using var db = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
                .UseNpgsql(connection, opts => opts.MigrationsHistoryTable("__EFMigrationsHistory", schema)).Options);
            await VerifyAsync(db);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task VerifyAsync(GenieDbContext db)
    {
        var migrator = db.GetService<IMigrator>();
        const string migration = "RemoveForumAutomation";
        const string previous = "ForumActivityRecipient";
        await migrator.MigrateAsync(migration);
        var user = await TestDb.CreateUserAsync(db, "cleanup@example.invalid");
        user.AiModel = "keep-model";
        user.AiDailyQuotaUsed = 7;
        var post = new Post { Author = user, Title = "学习讨论", Content = "问题", ReplyCount = 9 };
        var human = new Comment { Post = post, Author = user, Content = "人工回复" };
        var hidden = new Comment { Post = post, Author = user, Content = "保留隐藏" };
        var system = new Comment { Post = post, AuthorType = AuthorType.System, Content = "普通系统消息" };
        db.Comments.AddRange(human, hidden, system);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(previous);
        var answer = Guid.NewGuid();
        var guide = Guid.NewGuid();
        var legacy = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Comments" ("Id","PostId","Content","CreatedAt","AuthorType","IsAIAnswer",
                "IsGenieGuidance","IsHidden","IsDeleted","NegativeCount","ReviewStatus")
            VALUES ({answer},{post.Id},'old answer','2026-01-01',0,TRUE,FALSE,TRUE,FALSE,0,0),
                   ({guide},{post.Id},'guidance','2026-01-01',0,FALSE,TRUE,FALSE,TRUE,0,0),
                   ({legacy},{post.Id},'legacy','2026-01-01',1,FALSE,FALSE,FALSE,FALSE,0,0);
            UPDATE "Comments" SET "ParentId"={answer},"ReplyToCommentId"={guide} WHERE "Id"={human.Id};
            UPDATE "Comments" SET "NegativeCount"=2 WHERE "Id"={hidden.Id};
            INSERT INTO "ForumActivities" ("Id","ActorId","PostId","CommentId","CreatedAt")
            VALUES ({Guid.NewGuid()},{user.Id},{post.Id},{answer},'2026-01-01');
            INSERT INTO "ForumReports" ("Id","ReporterId","AuthorId","PostId","CommentId","PostTitle",
                "Content","Reason","State","CreatedUtc")
            VALUES ({Guid.NewGuid()},{user.Id},{user.Id},{post.Id},{answer},'title','old answer','test',0,'2026-01-01');
            """);
        await migrator.MigrateAsync(migration);
        Assert.Equal(3, await db.Comments.CountAsync());
        var kept = await db.Comments.SingleAsync(c => c.Id == human.Id);
        Assert.Equal("人工回复", kept.Content);
        Assert.Null(kept.ParentId);
        Assert.Null(kept.ReplyToCommentId);
        Assert.True(await db.Comments.AnyAsync(c => c.Id == hidden.Id && c.IsHidden));
        Assert.True(await db.Comments.AnyAsync(c => c.Id == system.Id));
        Assert.Equal(2, (await db.Posts.SingleAsync()).ReplyCount);
        Assert.False(await db.ForumReports.AnyAsync());
        Assert.False(await db.ForumActivities.AnyAsync());
        var owner = await db.Users.SingleAsync();
        Assert.Equal("keep-model", owner.AiModel);
        Assert.Equal(7, owner.AiDailyQuotaUsed);
    }
}
