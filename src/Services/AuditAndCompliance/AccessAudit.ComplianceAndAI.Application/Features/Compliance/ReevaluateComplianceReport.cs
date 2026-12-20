using AccessAudit.AuditAndCompliance.Application.Abstractions;
using AccessAudit.AuditAndCompliance.Application.DTOs;
using AccessAudit.AuditAndCompliance.Application.Repositories;
using AccessAudit.AuditAndCompliance.Domain.Exceptions;
using AccessAudit.AuditAndCompliance.Domain.Policies;
using AccessAudit.AuditAndCompliance.Domain.ValueObjects;

namespace AccessAudit.AuditAndCompliance.Application.Features.Compliance;

public sealed record ReevaluateComplianceReportCommand(Guid ComplianceReportId, string TargetWcagVersion, string Reason)
    : ICommand<ComplianceReportDto>;

internal sealed class ReevaluateComplianceReportCommandHandler(IComplianceReportRepository reports,
    IEnumerable<IWcagScoringPolicy> policies, TimeProvider clock)
    : ICommandHandler<ReevaluateComplianceReportCommand, ComplianceReportDto>
{
    public async Task<ComplianceReportDto> HandleAsync(ReevaluateComplianceReportCommand command,
        CancellationToken cancellationToken = default)
    {
        var report = await reports.GetByIdAsync(command.ComplianceReportId, cancellationToken)
            ?? throw new ComplianceReportNotFoundException(command.ComplianceReportId);
        report.Reevaluate(new WcagVersion(command.TargetWcagVersion), command.Reason, policies, clock.GetUtcNow());
        return report.ToDto();
    }
}
