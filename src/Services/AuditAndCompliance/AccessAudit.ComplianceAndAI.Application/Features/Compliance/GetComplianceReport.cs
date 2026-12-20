using AccessAudit.AuditAndCompliance.Application.Abstractions;
using AccessAudit.AuditAndCompliance.Application.DTOs;
using AccessAudit.AuditAndCompliance.Application.Ports;
using AccessAudit.AuditAndCompliance.Application.Repositories;
using AccessAudit.AuditAndCompliance.Domain.Exceptions;

namespace AccessAudit.AuditAndCompliance.Application.Features.Compliance;

public sealed record GetComplianceReportQuery(Guid ComplianceReportId) : IQuery<ComplianceReportDto>;

internal sealed class GetComplianceReportQueryHandler(IComplianceReportRepository reports, IComplianceReportCache cache)
    : IQueryHandler<GetComplianceReportQuery, ComplianceReportDto>
{
    public async Task<ComplianceReportDto> HandleAsync(GetComplianceReportQuery query,
        CancellationToken cancellationToken = default)
    {
        if (await cache.GetAsync(query.ComplianceReportId, cancellationToken) is { } cached) return cached;

        var report = await reports.GetByIdReadOnlyAsync(query.ComplianceReportId, cancellationToken)
            ?? throw new ComplianceReportNotFoundException(query.ComplianceReportId);
        var dto = report.ToDto();
        await cache.SetAsync(dto, cancellationToken);
        return dto;
    }
}
