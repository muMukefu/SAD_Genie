using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClassRemindersAndChannels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ClassReminderChannel",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "ClassReminderOffsetMinutes",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<bool>(
                name: "ClassRemindersEnabled",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FirstWeekMonday",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "InAppRemindersEnabled",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "LocalNotificationsEnabled",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "ReminderAcademicYear",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReminderSemester",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClassReminderDeliveries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ScheduleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ClassStartTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    PlannedTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ScheduledTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ActualTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Channel = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassReminderDeliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClassReminderDeliveries_CourseSchedules_ScheduleId",
                        column: x => x.ScheduleId,
                        principalTable: "CourseSchedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClassReminderDeliveries_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassReminderDeliveries_ScheduleId_UserId_ClassStartTime_Channel",
                table: "ClassReminderDeliveries",
                columns: new[] { "ScheduleId", "UserId", "ClassStartTime", "Channel" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClassReminderDeliveries_UserId",
                table: "ClassReminderDeliveries",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClassReminderDeliveries");

            migrationBuilder.DropColumn(
                name: "ClassReminderChannel",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ClassReminderOffsetMinutes",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ClassRemindersEnabled",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "FirstWeekMonday",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "InAppRemindersEnabled",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LocalNotificationsEnabled",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ReminderAcademicYear",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ReminderSemester",
                table: "Users");
        }
    }
}
