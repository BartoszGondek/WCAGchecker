namespace AccessAudit.AuditAndCompliance.Domain.Exceptions;

public sealed class InvalidAuditScoreException()
    : DomainException("compliance.invalid_audit_score", "AuditScore must be within the inclusive range 0 to 100.");
