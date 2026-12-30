namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Durable result of reconciling one statement row against the local ledger.
/// </summary>
public enum StatementImportRowResolution
{
    Imported = 0,
    MatchedExisting = 1,
    SkippedDuplicate = 2,
}
