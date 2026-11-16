using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddGenieConceptFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "Confidence",
                table: "QueryLogs",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "UsedModel",
                table: "QueryLogs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Confidence",
                table: "QueryLogs");

            migrationBuilder.DropColumn(
                name: "UsedModel",
                table: "QueryLogs");
        }
    }
}
