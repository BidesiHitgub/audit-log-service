using AuditLog.Api.Data;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using Xunit;

namespace AuditLog.Tests.Helper;

/// <summary>
/// 
/// </summary>
public class PostgresFixture: IAsyncLifetime
{
    private readonly PostgreSqlContainer _container =
        new PostgreSqlBuilder("postgres:16").Build();

    public AuditDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AuditDbContext>()
            .UseNpgsql(_container.GetConnectionString())
            .Options);

    public async Task ResetAsync()
    {
        await using var db = NewDb();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE audit_events, chain_head, sensitive_values");
    }

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = NewDb();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync().AsTask();
}
