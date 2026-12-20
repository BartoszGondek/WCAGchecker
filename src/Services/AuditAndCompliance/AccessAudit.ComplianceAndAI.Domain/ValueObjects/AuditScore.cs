using AccessAudit.AuditAndCompliance.Domain.Exceptions;

namespace AccessAudit.AuditAndCompliance.Domain.ValueObjects;

public sealed record AuditScore
{
    public static readonly AuditScore Perfect = new(100);

    public int Score { get; }

    public AuditScore(int score)
    {
        if (score is < 0 or > 100) throw new InvalidAuditScoreException();
        Score = score;
    }

    /// <summary>Returns a new score lowered by the penalty, never below zero.</summary>
    public AuditScore ApplyPenalty(int penalty)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(penalty);
        return new AuditScore(Math.Max(0, Score - penalty));
    }
}
