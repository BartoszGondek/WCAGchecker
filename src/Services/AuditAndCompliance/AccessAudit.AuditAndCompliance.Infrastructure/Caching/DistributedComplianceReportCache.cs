using System.Text.Json;
using AccessAudit.AuditAndCompliance.Application.DTOs;
using AccessAudit.AuditAndCompliance.Application.Ports;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace AccessAudit.AuditAndCompliance.Infrastructure.Caching;

internal sealed class DistributedComplianceReportCache(IDistributedCache cache,
    ILogger<DistributedComplianceReportCache> logger) : IComplianceReportCache
{
    // Upper bound for stale data if an invalidation is lost.
    private static readonly DistributedCacheEntryOptions Options = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5)
    };

    public async Task<ComplianceReportDto?> GetAsync(Guid reportId, CancellationToken cancellationToken = default)
    {
        ComplianceReportDto? report = null;
        await IgnoreFailuresAsync(async () =>
        {
            if (await cache.GetStringAsync(Key(reportId), cancellationToken) is { } json)
                report = JsonSerializer.Deserialize<ComplianceReportDto>(json);
        });
        return report;
    }

    public Task SetAsync(ComplianceReportDto report, CancellationToken cancellationToken = default)
        => IgnoreFailuresAsync(() => cache.SetStringAsync(Key(report.ComplianceReportId),
            JsonSerializer.Serialize(report), Options, cancellationToken));

    public Task RemoveAsync(Guid reportId, CancellationToken cancellationToken = default)
        => IgnoreFailuresAsync(() => cache.RemoveAsync(Key(reportId), cancellationToken));

    private static string Key(Guid reportId) => $"report:{reportId:D}";

    private async Task IgnoreFailuresAsync(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The distributed cache is unavailable; continuing with SQL Server only.");
        }
    }
}
