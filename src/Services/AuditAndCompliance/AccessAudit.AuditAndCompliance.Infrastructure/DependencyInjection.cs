using AccessAudit.AuditAndCompliance.Application.Idempotency;
using AccessAudit.AuditAndCompliance.Application.Ports;
using AccessAudit.AuditAndCompliance.Application.Repositories;
using AccessAudit.AuditAndCompliance.Infrastructure.Caching;
using AccessAudit.AuditAndCompliance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace AccessAudit.AuditAndCompliance.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ComplianceDbContext>(options => options.UseSqlServer(
            configuration.GetConnectionString("ComplianceDb")
                ?? throw new InvalidOperationException("Missing connection string 'ComplianceDb'."),
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "auditandcompliance")));
        services.AddScoped<IComplianceReportRepository, SqlComplianceReportRepository>();
        services.AddScoped<IIdempotencyStore, SqlIdempotencyStore>();

        if (configuration.GetConnectionString("Redis") is { Length: > 0 } redis)
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.ConfigurationOptions = ConfigurationOptions.Parse(redis);
                // The cache is optional: when Redis is down, requests must fall back to SQL Server quickly.
                options.ConfigurationOptions.AbortOnConnectFail = false;
                options.ConfigurationOptions.ConnectTimeout = 1000;
                options.ConfigurationOptions.AsyncTimeout = 500;
                options.ConfigurationOptions.BacklogPolicy = BacklogPolicy.FailFast;
                options.InstanceName = "accessaudit:compliance:";
            });
        }
        else
        {
            services.AddDistributedMemoryCache(); // Running from Visual Studio without Docker.
        }
        services.AddSingleton<IComplianceReportCache, DistributedComplianceReportCache>();
        return services;
    }

    public static async Task ApplyComplianceMigrationsAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ComplianceDbContext>().Database.MigrateAsync();
    }
}
