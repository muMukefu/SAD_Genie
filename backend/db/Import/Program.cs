using Genie.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;

// Run from backend/db. Only the upgraded snapshot is opened, always read-only.
using var source = new GenieDbContext(new DbContextOptionsBuilder<GenieDbContext>()
    .UseSqlite("Data Source=staging.db;Mode=ReadOnly").Options);
if (source.Database.GetPendingMigrations().Any()) throw new Exception("Upgrade staging.db first");
string Connection(string user, string secret) => new NpgsqlConnectionStringBuilder {
    Host = "127.0.0.1", Database = "genie_shared", Username = user,
    Password = File.ReadAllText(secret + ".local").Trim()
}.ConnectionString;
using var target = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
    .UseNpgsql(Connection("postgres", "admin")).Options);
using var app = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
    .UseNpgsql(Connection("genie_shared", "shared")).Options);
app.Database.OpenConnection();
target.Database.Migrate();
var sets = source.Model.GetEntityTypes().ToArray();
using var tx = target.Database.BeginTransaction();
var expected = new Dictionary<string, string[]>();
foreach (var entity in sets)
{
    var table = entity.GetTableName()!;
    if (Rows(target, entity).Any()) throw new Exception($"Target contains data: {table}");
    var rows = Rows(source, entity);
    expected.Add(table, Snapshot(entity, rows));
    target.AddRange(rows);
    // Table identifiers come exclusively from the compiled EF model.
    using var grant = target.Database.GetDbConnection().CreateCommand();
    grant.CommandText = $"GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE \"{table}\" TO genie_shared";
    grant.ExecuteNonQuery();
}
target.SaveChanges();
target.ChangeTracker.Clear();
Verify(target);
tx.Commit();
Verify(app);

void Verify(GenieDbContext db)
{
    foreach (var entity in sets)
    {
        var table = entity.GetTableName()!;
        var actual = Snapshot(entity, Rows(db, entity));
        if (!expected[table].SequenceEqual(actual)) throw new Exception($"Mismatch: {table}");
        Console.WriteLine($"{table}: {actual.Length} verified");
    }
}

static object[] Rows(GenieDbContext db, IEntityType entity) =>
    (object[])typeof(Reader).GetMethod(nameof(Reader.Read))!.MakeGenericMethod(entity.ClrType)
        .Invoke(null, [db])!;

static string[] Snapshot(IEntityType type, object[] rows) =>
    rows.Select(row => System.Text.Json.JsonSerializer.Serialize(type.GetProperties().Select(p =>
        p.PropertyInfo!.GetValue(row) switch {
            DateTimeOffset dt => (object)(dt.UtcTicks / 10), // PostgreSQL microseconds
            DateTime dt => dt.Ticks / 10,
            var value => value
        }))).Order(StringComparer.Ordinal).ToArray();

static class Reader
{
    public static object[] Read<T>(GenieDbContext db) where T : class =>
        db.Set<T>().IgnoreQueryFilters().AsNoTracking().ToArray();
}
