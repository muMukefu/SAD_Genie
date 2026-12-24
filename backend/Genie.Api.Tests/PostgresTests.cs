using Genie.Api.Data;
using Xunit;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Tests;

[Collection("PostgreSQL")]
public class PostgresTests
{
    internal sealed class RequiresPostgresAttribute : FactAttribute
    {
        public RequiresPostgresAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GENIE_TEST_POSTGRES")))
                Skip = "Set GENIE_TEST_POSTGRES to a disposable database.";
        }
    }

    [RequiresPostgres]
    public async Task Migration_and_course_round_trip()
    {
        await using var db = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("GENIE_TEST_POSTGRES")).Options);
        await db.Database.MigrateAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = await TestDb.CreateUserAsync(db, $"{Guid.NewGuid():N}@example.invalid");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库");
        db.ChangeTracker.Clear();
        Assert.Equal("数据库", await db.CourseOfferings.Where(c => c.Id == course.Id)
            .Select(c => c.Name).SingleAsync());
        Assert.True(await db.Enrollments.AnyAsync(e => e.UserId == user.Id));
        await tx.RollbackAsync();
        Assert.False(await db.Users.AnyAsync(u => u.Id == user.Id));
    }
}
