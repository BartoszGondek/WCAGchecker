using AccessAudit.AuditAndCompliance.Domain.States;

namespace AccessAudit.AuditAndCompliance.Application.DTOs;

// Property names, order and nullability follow components.schemas in openapi-audit-and-compliance.yaml.

public sealed record ComplianceEvaluationResult(Guid ComplianceReportId, Guid ProjectId, Guid AuditScopeId,
    string WcagVersion, ComplianceEvaluationStatus Status, int? AuditScore, string? AiRemediationSummary,
    string? FailureReason, DateTimeOffset EvaluatedAtUtc);

public sealed record ComplianceReportDto(Guid ComplianceReportId, Guid ProjectId, Guid AuditScopeId, string WebsiteUrl,
    string WcagVersion, ComplianceEvaluationStatus Status, int? AuditScore, int ViolationCount,
    string? AiRemediationSummary, string? FailureReason, DateTimeOffset UpdatedAtUtc);
