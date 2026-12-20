using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Genie.Api.Data;

public sealed class PostgresContext(DbContextOptions<PostgresContext> options) : GenieDbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // SQLite stores wall-clock values without offsets. Preserve them across the move.
        builder.Properties<DateTime>().HaveConversion<WallClock>()
            .HaveColumnType("timestamp without time zone");
        builder.Properties<DateTimeOffset>().HaveConversion<UtcInstant>();
    }

    private sealed class WallClock() : ValueConverter<DateTime, DateTime>(
        value => DateTime.SpecifyKind(value, DateTimeKind.Unspecified), value => value);
    private sealed class UtcInstant() : ValueConverter<DateTimeOffset, DateTimeOffset>(
        value => value.ToUniversalTime(), value => value);
}

public sealed class PostgresFactory : IDesignTimeDbContextFactory<PostgresContext>
{
    public PostgresContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("GENIE_PG_MIGRATION")
                ?? "Host=127.0.0.1;Database=genie_shared;Username=postgres")
            .Options);
}

public sealed class SqliteFactory : IDesignTimeDbContextFactory<GenieDbContext>
{
    public GenieDbContext CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<GenieDbContext>()
            .UseSqlite(Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
                ?? "Data Source=genie.db").Options);
}
