namespace AccessAudit.AuditAndCompliance.Domain.Exceptions;

public sealed class EmptyDomException()
    : DomainException("audit.empty_dom", "A screen capture must contain a non-empty DOM.");
