using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Genie.Api.PostgresMigrations
{
    /// <inheritdoc />
    public partial class TeamFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Posts_BoardId",
                table: "Posts");

            migrationBuilder.RenameColumn(
                name: "AIDisabled",
                table: "Users",
                newName: "AiReplyDefaultEnabled");

            migrationBuilder.AddColumn<string>(
                name: "AiApiKeyCipher",
                table: "Users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiBaseUrl",
                table: "Users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "AiDailyQuotaDate",
                table: "Users",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AiDailyQuotaUsed",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AiModel",
                table: "Users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AiProvider",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsMuted",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "AiReplyDelayMinutes",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<string>(
                name: "MuteReason",
                table: "Users",
                type: "text",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "BoardId",
                table: "Posts",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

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

            migrationBuilder.AddColumn<string>(
                name: "Teacher",
                table: "OfficialSlot",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Teacher",
                table: "CourseSchedules",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiModelName",
                table: "Comments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AuthorType",
                table: "Comments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "AdminActions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Target = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminActions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CourseFollows",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseOfferingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseFollows", x => new { x.UserId, x.CourseOfferingId });
                    table.ForeignKey(
                        name: "FK_CourseFollows_CourseOfferings_CourseOfferingId",
                        column: x => x.CourseOfferingId,
                        principalTable: "CourseOfferings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CourseFollows_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DeepSeekBudgets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ReservedMicroYuan = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeepSeekBudgets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ForumActivities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    CommentId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ReadAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForumActivities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ForumActivities_Comments_CommentId",
                        column: x => x.CommentId,
                        principalTable: "Comments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ForumActivities_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ForumActivities_Users_ActorId",
                        column: x => x.ActorId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ForumReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReporterId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    CommentId = table.Column<Guid>(type: "uuid", nullable: true),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    PostTitle = table.Column<string>(type: "text", nullable: false),
                    Content = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ResolvedUtc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ResolvedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    Resolution = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ForumReports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PostCourseTag",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseOfferingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostCourseTag", x => new { x.PostId, x.CourseOfferingId });
                    table.ForeignKey(
                        name: "FK_PostCourseTag_CourseOfferings_CourseOfferingId",
                        column: x => x.CourseOfferingId,
                        principalTable: "CourseOfferings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PostCourseTag_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PostHighlights",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsPinned = table.Column<bool>(type: "boolean", nullable: false),
                    IsFeatured = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PostHighlights", x => x.PostId);
                    table.ForeignKey(
                        name: "FK_PostHighlights_Posts_PostId",
                        column: x => x.PostId,
                        principalTable: "Posts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "DeepSeekBudgets",
                columns: new[] { "Id", "ReservedMicroYuan" },
                values: new object[] { 1, 0L });

            migrationBuilder.CreateIndex(
                name: "IX_Posts_BoardId_CreatedAt_Id",
                table: "Posts",
                columns: new[] { "BoardId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CourseFollows_CourseOfferingId",
                table: "CourseFollows",
                column: "CourseOfferingId");

            migrationBuilder.CreateIndex(
                name: "IX_ForumActivities_ActorId",
                table: "ForumActivities",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_ForumActivities_CommentId",
                table: "ForumActivities",
                column: "CommentId");

            migrationBuilder.CreateIndex(
                name: "IX_ForumActivities_PostId_ReadAt_CreatedAt",
                table: "ForumActivities",
                columns: new[] { "PostId", "ReadAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ForumReports_ReporterId_CommentId",
                table: "ForumReports",
                columns: new[] { "ReporterId", "CommentId" },
                unique: true,
                filter: "\"CommentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ForumReports_ReporterId_PostId",
                table: "ForumReports",
                columns: new[] { "ReporterId", "PostId" },
                unique: true,
                filter: "\"CommentId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ForumReports_State_CreatedUtc",
                table: "ForumReports",
                columns: new[] { "State", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_PostCourseTag_CourseOfferingId_PostId",
                table: "PostCourseTag",
                columns: new[] { "CourseOfferingId", "PostId" });
            migrationBuilder.Sql("""
                UPDATE "Users" SET "AiReplyDefaultEnabled" = NOT "AiReplyDefaultEnabled";
                INSERT INTO "PostCourseTag" ("PostId", "CourseOfferingId", "CreatedAt")
                    SELECT p."Id", b."CourseOfferingId", p."CreatedAt"
                    FROM "Posts" p JOIN "CourseBoards" b ON b."Id" = p."BoardId";
                UPDATE "Comments" SET "AuthorType" = CASE WHEN "IsGenieGuidance" THEN 2
                    WHEN "IsAIAnswer" THEN 1 WHEN "AuthorId" IS NULL THEN 3 ELSE 0 END;
                UPDATE "Posts" p SET "AiReplyState" = CASE
                    WHEN EXISTS (SELECT 1 FROM "Comments" c WHERE c."PostId" = p."Id" AND c."AuthorType" IN (1,2)) THEN 1
                    WHEN "Zone" <> 0 OR "HasHumanReply" OR EXISTS (SELECT 1 FROM "Users" u
                        WHERE u."Id" = p."AuthorId" AND NOT u."AiReplyDefaultEnabled") THEN 2 ELSE 0 END;
                UPDATE "Posts" SET "AiReplyDueAt" = "CreatedAt" + interval '30 minutes' WHERE "AiReplyState" = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE \"Users\" SET \"AiReplyDefaultEnabled\" = NOT \"AiReplyDefaultEnabled\"");
            migrationBuilder.DropTable(
                name: "AdminActions");

            migrationBuilder.DropTable(
                name: "CourseFollows");

            migrationBuilder.DropTable(
                name: "DeepSeekBudgets");

            migrationBuilder.DropTable(
                name: "ForumActivities");

            migrationBuilder.DropTable(
                name: "ForumReports");

            migrationBuilder.DropTable(
                name: "PostCourseTag");

            migrationBuilder.DropTable(
                name: "PostHighlights");

            migrationBuilder.DropIndex(
                name: "IX_Posts_BoardId_CreatedAt_Id",
                table: "Posts");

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
                name: "IsMuted",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AiReplyDelayMinutes",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "MuteReason",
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
                name: "Teacher",
                table: "OfficialSlot");

            migrationBuilder.DropColumn(
                name: "Teacher",
                table: "CourseSchedules");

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

            migrationBuilder.AlterColumn<Guid>(
                name: "BoardId",
                table: "Posts",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Posts_BoardId",
                table: "Posts",
                column: "BoardId");
        }
    }
}
