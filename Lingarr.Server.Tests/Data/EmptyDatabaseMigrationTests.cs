using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Server.Extensions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using Xunit;

namespace Lingarr.Server.Tests.Data;

/// <summary>
/// Guards the first thing a new user does: start Lingarr against an empty database.
/// These run the real migrations, unlike the tests that use InMemory or EnsureCreated.
/// </summary>
public sealed class EmptyDatabaseMigrationTests : IAsyncLifetime
{
    private const string BeforeEmbeddedSubtitlesMigration = "20260209235749_AddRetryTrackingFields";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task PostgreSql_AppliesEveryMigrationToAnEmptyDatabase()
    {
        await using var context = CreatePostgreSqlContext();

        await context.Database.MigrateAsync();

        await AssertEveryMappedColumnExists(context);
        Assert.False(context.Database.HasPendingModelChanges());
        await AssertEmbeddedSubtitlesAreDeletedWithTheirMedia(context);
    }

    [Fact]
    public async Task PostgreSql_UpgradesADatabaseThatAlreadyHasTheEmbeddedSubtitlesTable()
    {
        await using var context = CreatePostgreSqlContext();
        await context.GetService<IMigrator>().MigrateAsync(BeforeEmbeddedSubtitlesMigration);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO embedded_subtitles
                (stream_index, codec_name, is_text_based, is_default, is_forced, is_extracted, created_at, updated_at)
            VALUES (3, 'subrip', TRUE, FALSE, FALSE, FALSE, now(), now())
            """);

        await context.Database.MigrateAsync();

        await AssertEveryMappedColumnExists(context);
        await AssertEmbeddedSubtitlesAreDeletedWithTheirMedia(context);
        var kept = await context.EmbeddedSubtitles.AsNoTracking().SingleAsync();
        Assert.Equal(3, kept.StreamIndex);
    }

    [Fact]
    public async Task PostgreSql_UpgradesADatabaseThatIsMissingTheEmbeddedSubtitlesTable()
    {
        await using var context = CreatePostgreSqlContext();
        await context.GetService<IMigrator>().MigrateAsync(BeforeEmbeddedSubtitlesMigration);
        await context.Database.ExecuteSqlRawAsync("DROP TABLE embedded_subtitles");

        await context.Database.MigrateAsync();

        await AssertEveryMappedColumnExists(context);
    }

    [Fact]
    public async Task Sqlite_AppliesEveryMigrationToAnEmptyDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lingarr-migrations-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<LingarrDbContext>();
            DatabaseConfiguration.ConfigureSqlite(options, $"Data Source={path};Foreign Keys=True");
            await using var context = new LingarrDbContext(options.Options);

            await context.Database.MigrateAsync();

            await AssertEveryMappedColumnExists(context);
            Assert.False(context.Database.HasPendingModelChanges());

            // A crash during a migration leaves this lock, which every later start would wait for.
            await context.Database.ExecuteSqlRawAsync(
                "INSERT OR REPLACE INTO \"__EFMigrationsLock\" (\"Id\", \"Timestamp\") VALUES (1, '2026-01-01')");
            await ApplicationBuilderExtensions.ReleaseAbandonedMigrationLockAsync(context);
            await context.Database.MigrateAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private LingarrDbContext CreatePostgreSqlContext()
    {
        var options = new DbContextOptionsBuilder<LingarrDbContext>();
        DatabaseConfiguration.ConfigurePostgreSQL(options, _postgres.GetConnectionString());
        return new LingarrDbContext(options.Options);
    }

    /// <summary>
    /// Long-running installations have cascading keys here; new ones must behave the same.
    /// </summary>
    private static async Task AssertEmbeddedSubtitlesAreDeletedWithTheirMedia(LingarrDbContext context)
    {
        var deleteRules = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT delete_rule AS "Value"
                FROM information_schema.referential_constraints
                WHERE constraint_name LIKE 'fk_embedded_subtitles%'
                """)
            .ToListAsync();

        Assert.Equal(["CASCADE", "CASCADE"], deleteRules);
    }

    /// <summary>
    /// Selects every column the model maps. Columns are qualified because SQLite silently
    /// reads an unknown bare quoted name as a string literal.
    /// </summary>
    private static async Task AssertEveryMappedColumnExists(LingarrDbContext context)
    {
        foreach (var table in context.Model.GetRelationalModel().Tables)
        {
            var columns = string.Join(", ", table.Columns.Select(column => $"t.\"{column.Name}\""));
            var query = $"SELECT {columns} FROM \"{table.Name}\" AS t LIMIT 0";
            await context.Database.ExecuteSqlRawAsync(query);
        }
    }
}
