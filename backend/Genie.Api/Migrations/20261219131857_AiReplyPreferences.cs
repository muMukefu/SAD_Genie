using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class AiReplyPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "AIDisabled",
                table: "Users",
                newName: "AiReplyDefaultEnabled");

            migrationBuilder.AddColumn<string>(
                name: "AiApiKeyCipher",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiBaseUrl",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "AiDailyQuotaDate",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AiDailyQuotaUsed",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AiModel",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AiProvider",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "AiReplyDelayMinutes",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<string>("AiJobId", "Posts", nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AiPlanId",
                table: "Posts",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<int>(
                name: "AiReplyDelayMinutes",
                table: "Posts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AiReplyDueAt",
                table: "Posts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AiReplyEnabled",
                table: "Posts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiReplySkipReason",
                table: "Posts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AiReplyState",
                table: "Posts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AiModelName",
                table: "Comments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AuthorType",
                table: "Comments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                UPDATE Users SET AiReplyDefaultEnabled = NOT AiReplyDefaultEnabled;
                UPDATE Comments SET AuthorType = CASE WHEN IsGenieGuidance THEN 2
                    WHEN IsAIAnswer THEN 1 WHEN AuthorId IS NULL THEN 3 ELSE 0 END;
                UPDATE Posts SET AiReplyState = CASE
                    WHEN EXISTS (SELECT 1 FROM Comments c WHERE c.PostId = Posts.Id AND c.AuthorType IN (1,2)) THEN 1
                    WHEN Zone <> 0 OR HasHumanReply OR EXISTS (SELECT 1 FROM Users u
                        WHERE u.Id = Posts.AuthorId AND NOT u.AiReplyDefaultEnabled) THEN 2 ELSE 0 END;
                UPDATE Posts SET AiReplyDueAt = datetime(CreatedAt, '+30 minutes') WHERE AiReplyState = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE Users SET AiReplyDefaultEnabled = NOT AiReplyDefaultEnabled");
            migrationBuilder.DropColumn("AiJobId", "Posts");
            migrationBuilder.DropColumn(
                name: "AiApiKeyCipher",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiBaseUrl",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiDailyQuotaDate",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiDailyQuotaUsed",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiModel",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiProvider",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiReplyDelayMinutes",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiPlanId",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "AiReplyDelayMinutes",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "AiReplyDueAt",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "AiReplyEnabled",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "AiReplySkipReason",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "AiReplyState",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "AiModelName",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "AuthorType",
                table: "Comments");

            migrationBuilder.RenameColumn(
                name: "AiReplyDefaultEnabled",
                table: "Users",
                newName: "AIDisabled");
        }
    }
}
