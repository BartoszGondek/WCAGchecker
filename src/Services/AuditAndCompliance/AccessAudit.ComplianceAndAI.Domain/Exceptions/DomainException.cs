namespace AccessAudit.AuditAndCompliance.Domain.Exceptions;

// Service-local base class: services do not share domain assemblies (FF-05).
public abstract class DomainException : Exception
{
    public string Code { get; }

    protected DomainException(string code, string message) : base(message) => Code = code;
}
