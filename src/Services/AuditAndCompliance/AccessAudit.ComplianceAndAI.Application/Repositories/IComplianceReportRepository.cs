using AccessAudit.AuditAndCompliance.Domain.Aggregates;

namespace AccessAudit.AuditAndCompliance.Application.Repositories;

/// <summary>
/// Changes are committed by <see cref="Idempotency.IIdempotencyStore.CompleteAsync"/>, so that the report
/// and its idempotency record are saved in one SQL transaction.
/// </summary>
public interface IComplianceReportRepository
{
    Task<ComplianceReport?> GetByIdAsync(Guid reportId, CancellationToken cancellationToken = default);
    Task<ComplianceReport?> GetByIdReadOnlyAsync(Guid reportId, CancellationToken cancellationToken = default);
    void Add(ComplianceReport report);
}
