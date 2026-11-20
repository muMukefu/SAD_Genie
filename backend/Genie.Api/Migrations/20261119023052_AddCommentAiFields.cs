using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCommentAiFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 旧库数据已清空，直接删旧列 IsAI(bool) 再加新列，
            // 避免 EF 脚手架把 IsAI 误重命名为类型不同的 ReviewStatus(int)。
            migrationBuilder.DropColumn(
                name: "IsAI",
                table: "Comments");

            migrationBuilder.AddColumn<double>(
                name: "Confidence",
                table: "Comments",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAIAnswer",
                table: "Comments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ReviewStatus",
                table: "Comments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReviewStatus",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "Confidence",
                table: "Comments");

            migrationBuilder.DropColumn(
                name: "IsAIAnswer",
                table: "Comments");

            migrationBuilder.AddColumn<bool>(
                name: "IsAI",
                table: "Comments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }
    }
}
