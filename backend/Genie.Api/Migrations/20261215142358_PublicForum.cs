using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class PublicForum : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Posts_BoardId",
                table: "Posts");

            migrationBuilder.AlterColumn<Guid>(
                name: "BoardId",
                table: "Posts",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.CreateTable(
                name: "PostCourseTag",
                columns: table => new
                {
                    PostId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CourseOfferingId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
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

            migrationBuilder.CreateIndex(
                name: "IX_Posts_BoardId_CreatedAt_Id",
                table: "Posts",
                columns: new[] { "BoardId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PostCourseTag_CourseOfferingId_PostId",
                table: "PostCourseTag",
                columns: new[] { "CourseOfferingId", "PostId" });

            // Keep the original BoardId as the audience boundary for pre-migration posts.
            migrationBuilder.Sql("""
                INSERT INTO PostCourseTag (PostId, CourseOfferingId, CreatedAt)
                SELECT p.Id, b.CourseOfferingId, p.CreatedAt
                FROM Posts p JOIN CourseBoards b ON b.Id = p.BoardId;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("公开帖无法无损转换成旧课程板块，请恢复已核验的迁移前快照。");
    }
}
