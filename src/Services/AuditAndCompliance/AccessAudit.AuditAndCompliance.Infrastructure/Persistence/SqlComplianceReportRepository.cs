using AccessAudit.AuditAndCompliance.Application.Repositories;
using AccessAudit.AuditAndCompliance.Domain.Aggregates;
using AccessAudit.AuditAndCompliance.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace AccessAudit.AuditAndCompliance.Infrastructure.Persistence;

internal sealed class SqlComplianceReportRepository(ComplianceDbContext db) : IComplianceReportRepository
{
    public Task<ComplianceReport?> GetByIdAsync(Guid reportId, CancellationToken cancellationToken = default)
    {
        var id = new ComplianceReportId(reportId);
        return db.Reports.FirstOrDefaultAsync(r => r.Identity == id, cancellationToken);
    }

    public Task<ComplianceReport?> GetByIdReadOnlyAsync(Guid reportId, CancellationToken cancellationToken = default)
    {
        var id = new ComplianceReportId(reportId);
        return db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.Identity == id, cancellationToken);
    }

    public void Add(ComplianceReport report) => db.Reports.Add(report);
}
