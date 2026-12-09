using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddReminderQuietHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "QuietHoursEnabled",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "QuietHoursEndMinute",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 360);

            migrationBuilder.AddColumn<int>(
                name: "QuietHoursStartMinute",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1320);

            migrationBuilder.AddColumn<int>(
                name: "TimezoneOffsetMinutes",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 480);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuietHoursEnabled",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "QuietHoursEndMinute",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "QuietHoursStartMinute",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "TimezoneOffsetMinutes",
                table: "Users");
        }
    }
}
