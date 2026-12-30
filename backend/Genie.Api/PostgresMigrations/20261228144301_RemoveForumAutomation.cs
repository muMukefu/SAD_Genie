using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.PostgresMigrations
{
    /// <inheritdoc />
    public partial class RemoveForumAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(global::Genie.Api.Migrations.ForumAutomationCleanup.Sql);

            migrationBuilder.DropTable(
                name: "GenieAgentRuns");

            migrationBuilder.DropTable(
                name: "GenieCommentFeedbacks");

            migrationBuilder.DropIndex(
                name: "IX_Comments_PostId_Genie",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "AiReplyDefaultEnabled",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiReplyDelayMinutes",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IsExamWeek",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiJobId",
                table: "Posts");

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
                name: "HasHumanReply",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "AILevel",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "AISources",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "AiModelName",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "Confidence",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "IsAIAnswer",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "IsGenieGuidance",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "NegativeCount",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "ReviewStatus",
                table: "Comments");
        }

        /// <inheritdoc />
        // 回滚只还原结构。已删除的正文及元数据只能从迁移前的备份恢复。
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AiReplyDefaultEnabled",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "AiReplyDelayMinutes",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsExamWeek",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AiJobId",
                table: "Posts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AiPlanId",
                table: "Posts",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<int>(
                name: "AiReplyDelayMinutes",
                table: "Posts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AiReplyDueAt",
                table: "Posts",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AiReplyEnabled",
                table: "Posts",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiReplySkipReason",
                table: "Posts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AiReplyState",
                table: "Posts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "HasHumanReply",
                table: "Posts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "AILevel",
                table: "Comments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AISources",
                table: "Comments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiModelName",
                table: "Comments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Confidence",
                table: "Comments",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAIAnswer",
                table: "Comments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsGenieGuidance",
                table: "Comments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "NegativeCount",
                table: "Comments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ReviewStatus",
                table: "Comments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "GenieAgentRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EvidenceCount = table.Column<int>(type: "integer", nullable: true),
                    GenerationTimeMs = table.Column<int>(type: "integer", nullable: true),
                    ModelAttempted = table.Column<bool>(type: "boolean", nullable: false),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GenieAgentRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GenieCommentFeedbacks",
                columns: table => new
                {
                    CommentId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GenieCommentFeedbacks", x => new { x.CommentId, x.UserId });
                    table.ForeignKey(
                        name: "FK_GenieCommentFeedbacks_Comments_CommentId",
                        column: x => x.CommentId,
                        principalTable: "Comments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GenieCommentFeedbacks_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Comments_PostId_Genie",
                table: "Comments",
                columns: new[] { "PostId", "IsGenieGuidance" },
                unique: true,
                filter: "\"IsAIAnswer\" OR \"IsGenieGuidance\"");

            migrationBuilder.CreateIndex(
                name: "IX_GenieAgentRuns_StartedAtUtc",
                table: "GenieAgentRuns",
                column: "StartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_GenieCommentFeedbacks_UserId",
                table: "GenieCommentFeedbacks",
                column: "UserId");
        }
    }
}
