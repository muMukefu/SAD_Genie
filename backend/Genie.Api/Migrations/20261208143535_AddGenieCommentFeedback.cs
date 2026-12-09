using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddGenieCommentFeedback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Comments_PostId_Genie",
                table: "Comments");

            migrationBuilder.CreateTable(
                name: "GenieCommentFeedbacks",
                columns: table => new
                {
                    CommentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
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
                name: "IX_GenieCommentFeedbacks_UserId",
                table: "GenieCommentFeedbacks",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GenieCommentFeedbacks");

            migrationBuilder.DropIndex(
                name: "IX_Comments_PostId_Genie",
                table: "Comments");

            migrationBuilder.CreateIndex(
                name: "IX_Comments_PostId_Genie",
                table: "Comments",
                column: "PostId",
                unique: true,
                filter: "\"IsAIAnswer\" OR \"IsGenieGuidance\"");
        }
    }
}
