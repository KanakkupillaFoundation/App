namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Optional user-authored spending lens. It is presentation metadata, not a score,
/// recommendation, budget rule, or accounting identity.
/// </summary>
public enum SpendingNature
{
    Unspecified = 0,
    Must = 1,
    Need = 2,
    Want = 3,
}
