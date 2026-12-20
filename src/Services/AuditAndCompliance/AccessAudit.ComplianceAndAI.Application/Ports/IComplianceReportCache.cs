using AccessAudit.AuditAndCompliance.Application.DTOs;

namespace AccessAudit.AuditAndCompliance.Application.Ports;

/// <summary>Cache-aside copy of report DTOs. An unavailable cache behaves like a miss and never fails a request.</summary>
public interface IComplianceReportCache
{
    Task<ComplianceReportDto?> GetAsync(Guid reportId, CancellationToken cancellationToken = default);
    Task SetAsync(ComplianceReportDto report, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid reportId, CancellationToken cancellationToken = default);
}
