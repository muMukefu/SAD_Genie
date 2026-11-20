using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class RenameCampusEventToTodo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EventSubscriptions_CampusEvents_EventId",
                table: "EventSubscriptions");

            migrationBuilder.DropForeignKey(
                name: "FK_ReminderDeliveries_CampusEvents_EventId",
                table: "ReminderDeliveries");

            migrationBuilder.DropTable(
                name: "CampusEvents");

            migrationBuilder.RenameColumn(
                name: "EventType",
                table: "ReminderRules",
                newName: "Type");

            migrationBuilder.RenameIndex(
                name: "IX_ReminderRules_UserId_EventType_OffsetMinutes_Channel",
                table: "ReminderRules",
                newName: "IX_ReminderRules_UserId_Type_OffsetMinutes_Channel");

            migrationBuilder.CreateTable(
                name: "Todos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Type = table.Column<int>(type: "INTEGER", nullable: false),
                    Scope = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    StartTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    EndTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    DueTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Location = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceType = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    LastVerifiedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    CourseOfferingId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Todos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Todos_CourseOfferings_CourseOfferingId",
                        column: x => x.CourseOfferingId,
                        principalTable: "CourseOfferings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Todos_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Todos_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Todos_CourseOfferingId",
                table: "Todos",
                column: "CourseOfferingId");

            migrationBuilder.CreateIndex(
                name: "IX_Todos_CreatedByUserId",
                table: "Todos",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Todos_OwnerUserId",
                table: "Todos",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Todos_Type_StartTime_DueTime",
                table: "Todos",
                columns: new[] { "Type", "StartTime", "DueTime" });

            migrationBuilder.AddForeignKey(
                name: "FK_EventSubscriptions_Todos_EventId",
                table: "EventSubscriptions",
                column: "EventId",
                principalTable: "Todos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ReminderDeliveries_Todos_EventId",
                table: "ReminderDeliveries",
                column: "EventId",
                principalTable: "Todos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EventSubscriptions_Todos_EventId",
                table: "EventSubscriptions");

            migrationBuilder.DropForeignKey(
                name: "FK_ReminderDeliveries_Todos_EventId",
                table: "ReminderDeliveries");

            migrationBuilder.DropTable(
                name: "Todos");

            migrationBuilder.RenameColumn(
                name: "Type",
                table: "ReminderRules",
                newName: "EventType");

            migrationBuilder.RenameIndex(
                name: "IX_ReminderRules_UserId_Type_OffsetMinutes_Channel",
                table: "ReminderRules",
                newName: "IX_ReminderRules_UserId_EventType_OffsetMinutes_Channel");

            migrationBuilder.CreateTable(
                name: "CampusEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CourseOfferingId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    DueTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    EndTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    EventType = table.Column<int>(type: "INTEGER", nullable: false),
                    LastVerifiedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Location = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false),
                    Scope = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceType = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    StartTime = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampusEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampusEvents_CourseOfferings_CourseOfferingId",
                        column: x => x.CourseOfferingId,
                        principalTable: "CourseOfferings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CampusEvents_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CampusEvents_Users_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CampusEvents_CourseOfferingId",
                table: "CampusEvents",
                column: "CourseOfferingId");

            migrationBuilder.CreateIndex(
                name: "IX_CampusEvents_CreatedByUserId",
                table: "CampusEvents",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CampusEvents_EventType_StartTime_DueTime",
                table: "CampusEvents",
                columns: new[] { "EventType", "StartTime", "DueTime" });

            migrationBuilder.CreateIndex(
                name: "IX_CampusEvents_OwnerUserId",
                table: "CampusEvents",
                column: "OwnerUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_EventSubscriptions_CampusEvents_EventId",
                table: "EventSubscriptions",
                column: "EventId",
                principalTable: "CampusEvents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ReminderDeliveries_CampusEvents_EventId",
                table: "ReminderDeliveries",
                column: "EventId",
                principalTable: "CampusEvents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
