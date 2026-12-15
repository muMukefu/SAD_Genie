using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Genie.Api.Migrations
{
    /// <inheritdoc />
    public partial class PersonalSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Never interpret a shared course id as an enrollment id. A populated
            // database must first supply verified mappings and resolve missing codes.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS VerifiedScheduleOwners (
                    ScheduleId TEXT PRIMARY KEY, EnrollmentId TEXT NOT NULL
                );
                CREATE TEMP TABLE OwnershipCheck (
                    Valid INTEGER NOT NULL CONSTRAINT ResolveCourseCodesAndScheduleOwnersFirst CHECK (Valid = 1)
                );
                INSERT INTO OwnershipCheck SELECT NOT EXISTS (
                    SELECT 1 FROM CourseOfferings WHERE Code IS NULL OR trim(Code) = ''
                    UNION ALL SELECT 1 FROM CourseOfferings GROUP BY trim(Code) HAVING count(*) > 1
                    UNION ALL SELECT 1 FROM CourseSchedules s
                    LEFT JOIN VerifiedScheduleOwners m ON m.ScheduleId = s.Id
                    LEFT JOIN Enrollments e ON e.Id = m.EnrollmentId AND e.CourseOfferingId = s.CourseOfferingId
                    WHERE e.Id IS NULL OR EXISTS (
                        SELECT 1 FROM ClassReminderDeliveries d WHERE d.ScheduleId = s.Id AND d.UserId <> e.UserId
                    )
                );
                DROP TABLE OwnershipCheck;
                UPDATE CourseOfferings SET Code = trim(Code);
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ClassReminderDeliveries_CourseSchedules_ScheduleId",
                table: "ClassReminderDeliveries");

            migrationBuilder.DropForeignKey(
                name: "FK_CourseSchedules_CourseOfferings_CourseOfferingId",
                table: "CourseSchedules");

            migrationBuilder.DropIndex(
                name: "IX_CourseSchedules_CourseOfferingId",
                table: "CourseSchedules");

            migrationBuilder.DropIndex(
                name: "IX_CourseOfferings_Code_AcademicYear_Semester",
                table: "CourseOfferings");

            migrationBuilder.AddColumn<Guid>(
                name: "EnrollmentId", table: "CourseSchedules", type: "TEXT",
                nullable: false, defaultValue: Guid.Empty);
            migrationBuilder.Sql("""
                UPDATE CourseSchedules SET EnrollmentId =
                    (SELECT EnrollmentId FROM VerifiedScheduleOwners WHERE ScheduleId = CourseSchedules.Id);
                """);
            migrationBuilder.DropColumn(name: "CourseOfferingId", table: "CourseSchedules");

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "Todos",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "LinkedEnrollmentId",
                table: "Todos",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ScheduleRevision",
                table: "TermCalendars",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "DisplayName",
                table: "Enrollments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsConfirmed",
                table: "Enrollments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "Enrollments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "TeacherNote",
                table: "Enrollments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "CourseSchedules",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "Code",
                table: "CourseOfferings",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "ImportSnapshot",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", nullable: false),
                    SourceKey = table.Column<string>(type: "TEXT", nullable: false),
                    ConfirmedSlots = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportSnapshot", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ImportSnapshot_Enrollments_EnrollmentId",
                        column: x => x.EnrollmentId,
                        principalTable: "Enrollments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OfficialSlot",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CourseOfferingId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Week = table.Column<int>(type: "INTEGER", nullable: false),
                    DayOfWeek = table.Column<int>(type: "INTEGER", nullable: false),
                    StartPeriod = table.Column<int>(type: "INTEGER", nullable: false),
                    EndPeriod = table.Column<int>(type: "INTEGER", nullable: false),
                    Classroom = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfficialSlot", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfficialSlot_CourseOfferings_CourseOfferingId",
                        column: x => x.CourseOfferingId,
                        principalTable: "CourseOfferings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Todos_LinkedEnrollmentId",
                table: "Todos",
                column: "LinkedEnrollmentId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseSchedules_EnrollmentId_DayOfWeek_StartPeriod",
                table: "CourseSchedules",
                columns: new[] { "EnrollmentId", "DayOfWeek", "StartPeriod" });

            migrationBuilder.CreateIndex(
                name: "IX_CourseOfferings_Code",
                table: "CourseOfferings",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportSnapshot_EnrollmentId",
                table: "ImportSnapshot",
                column: "EnrollmentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OfficialSlot_CourseOfferingId_Week_DayOfWeek_StartPeriod_EndPeriod",
                table: "OfficialSlot",
                columns: new[] { "CourseOfferingId", "Week", "DayOfWeek", "StartPeriod", "EndPeriod" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ClassReminderDeliveries_CourseSchedules_ScheduleId",
                table: "ClassReminderDeliveries",
                column: "ScheduleId",
                principalTable: "CourseSchedules",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CourseSchedules_Enrollments_EnrollmentId",
                table: "CourseSchedules",
                column: "EnrollmentId",
                principalTable: "Enrollments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Todos_Enrollments_LinkedEnrollmentId",
                table: "Todos",
                column: "LinkedEnrollmentId",
                principalTable: "Enrollments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql("""
                UPDATE Enrollments SET IsConfirmed = 1
                WHERE Status = 1 AND CourseOfferingId IN (SELECT Id FROM CourseOfferings WHERE Status = 1);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("个人课表不能无损合并回共享课表，请按迁移回滚方案恢复经核验的备份。");
    }
}
