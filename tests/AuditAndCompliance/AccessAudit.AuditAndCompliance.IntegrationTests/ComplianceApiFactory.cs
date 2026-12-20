using AccessAudit.AuditAndCompliance.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using StackExchange.Redis;
using Testcontainers.MsSql;
using Testcontainers.Redis;

namespace AccessAudit.AuditAndCompliance.IntegrationTests;

/// <summary>
/// Starts the real API against real SQL Server and Redis containers. Nothing is mocked or replaced in memory.
/// Container images are the same as in docker-compose.yml.
/// </summary>
public sealed class ComplianceApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine").Build();
    private ConnectionMultiplexer? _redisClient;

    // The migrations must create the database themselves, exactly as on a clean server.
    private string SqlConnectionString => _sql.GetConnectionString()
        .Replace("Database=master", "Database=AccessAuditCompliance", StringComparison.OrdinalIgnoreCase);

    public IDatabase Redis => _redisClient!.GetDatabase();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_sql.StartAsync(), _redis.StartAsync());
        _redisClient = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());
        await Services.ApplyComplianceMigrationsAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not "Development": the host must not fall back to the LocalDB settings of a developer's machine.
        builder.UseEnvironment("IntegrationTests");
        builder.UseSetting("ConnectionStrings:ComplianceDb", SqlConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", _redis.GetConnectionString());
    }

    /// <summary>Reads or changes the database behind the API's back, without EF Core.</summary>
    public async Task<object?> SqlAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(SqlConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return await command.ExecuteScalarAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        if (_redisClient is not null) await _redisClient.DisposeAsync();
        await Task.WhenAll(_sql.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask());
    }
}

[CollectionDefinition(Name)]
public sealed class ComplianceApiCollection : ICollectionFixture<ComplianceApiFactory>
{
    public const string Name = "Compliance API";
}
