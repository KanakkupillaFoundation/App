using System.Text.Json;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Application.Services;

/// <summary>Copies legacy values only into missing protected entries under exclusive profile ownership.</summary>
public static class LegacySecureStorageMigration
{
    /// <summary>Reads legacy presence without migrating or deleting the original document.</summary>
    /// <remarks>The caller must supply an original admitted ordinary entry and parent.</remarks>
    public static bool HasExistingValues(string? path)
    {
        if (path is null)
            return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 1024 * 1024)
                throw new InvalidDataException("Legacy protected storage exceeds its discovery bound.");
            using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
            return ReadValues(reader.ReadToEnd()).Count > 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or System.Text.DecoderFallbackException)
        {
            throw new ProtectedStorageUnavailableException(
                "Existing legacy storage could not be inspected. Keep the local files and restore access.", ex);
        }
    }

    /// <summary>Upgrades an existing legacy document only after every copied value is verified.</summary>
    /// <remarks>The caller owns the admitted ordinary parent, full protected baseline and continuing writer boundary.
    /// Metadata flags only refuse known conflicts; they do not supply native admission or file-kind proof.</remarks>
    public static void UpgradeExistingFile(ISecureStorageService destination, string legacyPath)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyPath);

        FileAttributes attributes;
        try { attributes = File.GetAttributes(legacyPath); }
        catch (FileNotFoundException)
        {
            return; // A missing leaf is absent; ambiguous parent errors and later reads must refuse.
        }
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new IOException("Legacy secure storage has an unexpected file type. Existing data was retained.");

        var originalDocument = File.ReadAllText(legacyPath);
        var values = ReadValues(originalDocument);
        MigrateAsync(destination, values).GetAwaiter().GetResult();

        if (!string.Equals(File.ReadAllText(legacyPath), originalDocument, StringComparison.Ordinal))
            throw new InvalidDataException("Legacy secure storage changed during migration and was retained.");

        File.Delete(legacyPath);
    }

    public static IReadOnlyDictionary<string, string> ReadValues(string document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var parsed = JsonDocument.Parse(document);
        if (parsed.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Legacy secure storage must contain a key-value object.");

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in parsed.RootElement.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name)
                || property.Value.ValueKind != JsonValueKind.String
                || !values.TryAdd(property.Name, property.Value.GetString()!))
            {
                throw new InvalidDataException("Legacy secure storage contains invalid or duplicate entries.");
            }
        }

        return values;
    }

    public static async Task MigrateAsync(
        ISecureStorageService destination,
        IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(values);
        var entries = values.ToArray();
        if (entries.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null))
            throw new InvalidDataException("Legacy secure storage contains an invalid entry.");

        // A conflict anywhere must be discovered before any protected write.
        var missing = new List<KeyValuePair<string, string>>();
        foreach (var pair in entries)
        {
            var current = await destination.GetAsync(pair.Key).ConfigureAwait(false);
            if (current is null)
                missing.Add(pair);
            else
                RequireEqual(current, pair.Value);
        }

        foreach (var pair in missing)
        {
            // Recheck under the caller's profile lease; never replace a newly present value.
            var current = await destination.GetAsync(pair.Key).ConfigureAwait(false);
            if (current is null)
                await destination.SetAsync(pair.Key, pair.Value).ConfigureAwait(false);
            else
                RequireEqual(current, pair.Value);
        }

        // Keep the legacy file until every protected entry is demonstrably saved.
        foreach (var pair in entries)
        {
            var saved = await destination.GetAsync(pair.Key).ConfigureAwait(false);
            if (!string.Equals(saved, pair.Value, StringComparison.Ordinal))
                throw new InvalidDataException("Legacy secure storage could not be verified in protected storage.");
        }
    }

    private static void RequireEqual(string current, string expected)
    {
        if (!string.Equals(current, expected, StringComparison.Ordinal))
            throw new InvalidDataException(
                "Legacy secure storage conflicts with existing protected storage. "
                + "The legacy file was retained and existing protected values were not replaced.");
    }
}
