namespace Genie.Api.Migrations;

// 两种数据库使用同一份历史数据清理规则。必须在删除旧字段之前执行。
internal static class ForumAutomationCleanup
{
    internal const string Sql = """
        CREATE TEMP TABLE "RemovedForumComments" AS
        SELECT "Id" FROM "Comments"
        WHERE "IsAIAnswer" OR "IsGenieGuidance" OR "AuthorType" IN (1, 2);

        DELETE FROM "ForumReports" WHERE "CommentId" IN (SELECT "Id" FROM "RemovedForumComments");
        DELETE FROM "ForumActivities" WHERE "CommentId" IN (SELECT "Id" FROM "RemovedForumComments");

        UPDATE "Comments" SET "ParentId" = NULL
        WHERE "ParentId" IN (SELECT "Id" FROM "RemovedForumComments");
        UPDATE "Comments" SET "ReplyToCommentId" = NULL
        WHERE "ReplyToCommentId" IN (SELECT "Id" FROM "RemovedForumComments");
        DELETE FROM "Comments" WHERE "Id" IN (SELECT "Id" FROM "RemovedForumComments");
        DROP TABLE "RemovedForumComments";

        -- 原先达到隐藏门槛的人工评论不能因删除计数字段而重新出现。
        UPDATE "Comments" SET "IsHidden" = TRUE WHERE "NegativeCount" >= 2;
        UPDATE "Posts" SET "ReplyCount" = (
            SELECT COUNT(*) FROM "Comments" c WHERE c."PostId" = "Posts"."Id" AND NOT c."IsHidden"
        );
        """;
}
