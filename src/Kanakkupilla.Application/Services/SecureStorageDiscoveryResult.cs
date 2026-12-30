namespace Kanakkupilla.Application.Services;

/// <summary>An ephemeral discovery result; an absent value never grants key-creation authority.</summary>
/// <remarks>Do not serialize existing values into snapshots, logs or key-reference receipts.</remarks>
public sealed class SecureStorageDiscoveryResult
{
    public enum DiscoveryState { Existing, Absent, LegacyUpgradeRequired }

    private readonly string? _existingValue;

    private SecureStorageDiscoveryResult(DiscoveryState state, string? existingValue)
    {
        State = state;
        _existingValue = existingValue;
    }

    public DiscoveryState State { get; }

    public static SecureStorageDiscoveryResult Existing(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(DiscoveryState.Existing, value);
    }

    public static SecureStorageDiscoveryResult Absent() => new(DiscoveryState.Absent, null);
    public static SecureStorageDiscoveryResult LegacyUpgradeRequired()
        => new(DiscoveryState.LegacyUpgradeRequired, null);

    // A method keeps the value out of ordinary public-property serialization.
    public string GetExistingValue()
        => State == DiscoveryState.Existing
            ? _existingValue!
            : throw new InvalidOperationException("Discovery did not yield an existing protected value.");

    public override string ToString() => $"Secure storage discovery: {State}";
}
