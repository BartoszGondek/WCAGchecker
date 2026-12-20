namespace AccessAudit.AuditAndCompliance.Domain.Exceptions;

public sealed class InvalidWebsiteUrlException()
    : DomainException("project.invalid_website_url", "Website URL must be an absolute HTTP or HTTPS address with a host.");
