using AccessAudit.AuditAndCompliance.Application.DTOs;
using AccessAudit.AuditAndCompliance.Domain.Aggregates;

namespace AccessAudit.AuditAndCompliance.Application.Features.Compliance;

internal static class ComplianceMappings
{
    // No AI provider is integrated yet; the contract defines null as "remediation summary unavailable".
    private static string? AiRemediationSummary => null;

    public static ComplianceEvaluationResult ToEvaluationResult(this ComplianceReport report)
        => new(report.Identity.Value, report.ProjectIdentity.Value, report.AuditScopeIdentity.Value,
            report.Version.Version, report.Status, report.Score.Score, AiRemediationSummary, null, report.UpdatedAtUtc);

    public static ComplianceReportDto ToDto(this ComplianceReport report)
        => new(report.Identity.Value, report.ProjectIdentity.Value, report.AuditScopeIdentity.Value, report.Url.Value,
            report.Version.Version, report.Status, report.Score.Score, report.ViolationCount, AiRemediationSummary, null,
            report.UpdatedAtUtc);
}
