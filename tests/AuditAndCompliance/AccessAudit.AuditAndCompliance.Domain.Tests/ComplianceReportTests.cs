using AccessAudit.AuditAndCompliance.Domain.Aggregates;
using AccessAudit.AuditAndCompliance.Domain.Exceptions;
using AccessAudit.AuditAndCompliance.Domain.Policies;
using AccessAudit.AuditAndCompliance.Domain.States;
using AccessAudit.AuditAndCompliance.Domain.ValueObjects;

namespace AccessAudit.AuditAndCompliance.Domain.Tests;

public class ComplianceReportTests
{
    private static readonly IWcagScoringPolicy[] Policies =
        [new Wcag20ScoringPolicy(), new Wcag21ScoringPolicy(), new Wcag22ScoringPolicy()];

    // Violations: one in WCAG 2.0 (img without alt), one added by 2.1 (email), one added by 2.2 (password).
    private const string Dom = """
        <html lang="pl"><head><title>Login</title></head><body><img src="logo.png">
        <label>E-mail <input type="email"></label>
        <input id="pwd" type="password" autocomplete="off"><label for="pwd">Password</label></body></html>
        """;

    [Theory]
    [InlineData("2.0", 1, 96)]
    [InlineData("2.1", 2, 92)]
    [InlineData("2.2", 3, 88)]
    public void Constructor_WhenVersionIsNewer_AppliesStricterPolicy(string version, int violations, int score)
    {
        var report = Evaluate(Dom, version);

        Assert.Equal(ComplianceEvaluationStatus.Completed, report.Status);
        Assert.Equal(violations, report.ViolationCount);
        Assert.Equal(score, report.Score.Score);
    }

    [Fact]
    public void Reevaluate_WhenTargetVersionIsNewer_ReplacesScoreAndKeepsIdentity()
    {
        var report = Evaluate(Dom, "2.0");
        var id = report.Identity;
        var later = DateTimeOffset.UnixEpoch.AddDays(1);

        report.Reevaluate(WcagVersion.V22, "New policy", Policies, later);

        Assert.Equal((id, 88, WcagVersion.V22, later), (report.Identity, report.Score.Score, report.Version, report.UpdatedAtUtc));
    }

    [Fact]
    public void Constructor_WhenDomIsBlank_ThrowsEmptyDom()
        => Assert.Equal("audit.empty_dom", Assert.Throws<EmptyDomException>(() => Evaluate("  ", "2.2")).Code);

    [Fact]
    public void Constructor_WhenVersionIsUnsupported_Throws()
        => Assert.Throws<UnsupportedWcagVersionException>(() => Evaluate(Dom, "3.0"));

    [Fact]
    public void CalculateScore_WhenThereAreManyViolations_NeverDropsBelowZero()
        => Assert.Equal(0, Evaluate(string.Concat(Enumerable.Repeat("<img>", 1000)), "2.0").Score.Score);

    [Theory]
    [InlineData("""<img alt="">""", 0)] // An empty alt is the correct markup of a decorative image.
    [InlineData("""<img alt='a > b'><IMG SRC=x>""", 1)] // '>' inside a quoted attribute does not end the tag.
    [InlineData("""<!-- <img> --><script>var a = "<img>";</script>""", 0)]
    [InlineData("""<input type="image"><img""", 1)] // The unterminated tag is ignored.
    public void ParsedDom_CountsOnlyRealImagesWithoutAlternative(string html, int expected)
        => Assert.Equal(expected, new ParsedDom(html).ImagesWithoutAlternative);

    [Theory]
    [InlineData("""<input id="a"><label for="a">Name</label>""", 0)]
    [InlineData("""<label>Name <input></label><textarea></textarea>""", 1)]
    [InlineData("""<select aria-label="Country"></select><input type="hidden"><input type="submit">""", 0)]
    public void ParsedDom_CountsFormControlsWithoutAccessibleName(string html, int expected)
        => Assert.Equal(expected, new ParsedDom(html).UnlabelledFormControls);

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void AuditScore_WhenOutsideRange_Throws(int score)
        => Assert.Equal("compliance.invalid_audit_score", Assert.Throws<InvalidAuditScoreException>(() => new AuditScore(score)).Code);

    private static ComplianceReport Evaluate(string dom, string version) => new(new ProjectId(Guid.NewGuid()),
        new AuditScopeId(Guid.NewGuid()), new WebsiteUrl("https://example.com/"), new WcagVersion(version), dom, [],
        Policies, DateTimeOffset.UnixEpoch);
}
