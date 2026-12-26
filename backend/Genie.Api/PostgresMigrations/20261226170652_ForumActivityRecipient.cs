using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.PostgresMigrations
{
    /// <inheritdoc />
    public partial class ForumActivityRecipient : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RecipientId",
                table: "ForumActivities",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ForumActivities_RecipientId_CreatedAt_Id",
                table: "ForumActivities",
                columns: new[] { "RecipientId", "CreatedAt", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 旧版把所有消息归给帖主，回滚前移除仅发给评论作者的副本。
            migrationBuilder.Sql("""
                DELETE FROM "ForumActivities"
                WHERE "RecipientId" IS NOT NULL AND "RecipientId" <> (
                    SELECT "AuthorId" FROM "Posts" WHERE "Id" = "ForumActivities"."PostId"
                )
                """);

            migrationBuilder.DropIndex(
                name: "IX_ForumActivities_RecipientId_CreatedAt_Id",
                table: "ForumActivities");

            migrationBuilder.DropColumn(
                name: "RecipientId",
                table: "ForumActivities");
        }
    }
}
