using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddGenieGuidance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsGenieGuidance",
                table: "Comments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Comments_PostId_Genie",
                table: "Comments",
                column: "PostId",
                unique: true,
                filter: "\"IsAIAnswer\" OR \"IsGenieGuidance\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Comments_PostId_Genie",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "IsGenieGuidance",
                table: "Comments");

        }
    }
}
