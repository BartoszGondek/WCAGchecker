using AccessAudit.AuditAndCompliance.Application.Abstractions;
using AccessAudit.AuditAndCompliance.Application.DTOs;
using AccessAudit.AuditAndCompliance.Application.Repositories;
using AccessAudit.AuditAndCompliance.Domain.Aggregates;
using AccessAudit.AuditAndCompliance.Domain.Policies;
using AccessAudit.AuditAndCompliance.Domain.ValueObjects;

namespace AccessAudit.AuditAndCompliance.Application.Features.Compliance;

public sealed record EvaluateAuditScopeCommand(Guid ProjectId, Guid AuditScopeId, string WebsiteUrl, string WcagVersion,
    string DomSnapshot, IReadOnlyCollection<string> ScreenshotReferences) : ICommand<ComplianceEvaluationResult>;

internal sealed class EvaluateAuditScopeCommandHandler(IComplianceReportRepository reports,
    IEnumerable<IWcagScoringPolicy> policies, TimeProvider clock)
    : ICommandHandler<EvaluateAuditScopeCommand, ComplianceEvaluationResult>
{
    public Task<ComplianceEvaluationResult> HandleAsync(EvaluateAuditScopeCommand command,
        CancellationToken cancellationToken = default)
    {
        var report = new ComplianceReport(new ProjectId(command.ProjectId), new AuditScopeId(command.AuditScopeId),
            new WebsiteUrl(command.WebsiteUrl), new WcagVersion(command.WcagVersion), command.DomSnapshot,
            command.ScreenshotReferences, policies, clock.GetUtcNow());
        reports.Add(report);
        return Task.FromResult(report.ToEvaluationResult());
    }
}
