using AccessAudit.AuditAndCompliance.Domain.Exceptions;

namespace AccessAudit.AuditAndCompliance.Domain.ValueObjects;

public sealed record WebsiteUrl
{
    public string Value { get; }

    public WebsiteUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
            throw new InvalidWebsiteUrlException();
        Value = value;
    }
}
