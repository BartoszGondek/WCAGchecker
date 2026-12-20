namespace AccessAudit.AuditAndCompliance.Domain.ValueObjects;

public readonly record struct ComplianceReportId(Guid Value);

// Identifiers owned by ProjectManagement; here they are only references.
public readonly record struct ProjectId(Guid Value);
public readonly record struct AuditScopeId(Guid Value);
