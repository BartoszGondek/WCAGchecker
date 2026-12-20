using AccessAudit.AuditAndCompliance.Domain.Exceptions;

namespace AccessAudit.AuditAndCompliance.Domain.ValueObjects;

public sealed record WcagVersion
{
    public static readonly WcagVersion V20 = new("2.0");
    public static readonly WcagVersion V21 = new("2.1");
    public static readonly WcagVersion V22 = new("2.2");

    public string Version { get; }

    public WcagVersion(string? version)
    {
        if (version is not ("2.0" or "2.1" or "2.2")) throw new UnsupportedWcagVersionException(version);
        Version = version;
    }

    public WcagVersion UpgradeToLatest() => V22;
}
