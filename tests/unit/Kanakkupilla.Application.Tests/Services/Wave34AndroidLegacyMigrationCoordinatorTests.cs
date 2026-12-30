// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Android.Services;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class Wave34AndroidLegacyMigrationCoordinatorTests
{
    private const string DbKey = "db_encryption_key";
    private const string FxKey = "exchange_rate_api_configuration_v1";
    private const string GatewayKey = "optional_gateway_configuration_v1";

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, true)]
    public void ShouldAttemptKeyUpgrade_DistinguishesRequiredStartupAndAmbiguousOptionalKeys(
        bool hasCurrentEntry,
        bool historicalMigrationCompleted,
        bool isRequiredStartupKey,
        bool expected)
    {
        var actual = AndroidPerKeyLegacyMigrationCoordinator.ShouldAttemptKeyUpgrade(
            hasCurrentEntry,
            historicalMigrationCompleted,
            isRequiredStartupKey);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void MigrateKnownKeys_MigratesAllPresentRequiredOptionalAndEmptyLegacyEntries_AndLeavesUnrelatedIntact()
    {
        var current = new Dictionary<string, AndroidProtectedEntryFormat.Entry>(StringComparer.Ordinal);
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DbKey] = "db-secret-key",
            [FxKey] = string.Empty,
            [GatewayKey] = "{\"version\":1}",
            ["unrelated_key"] = "preserve-me",
        };

        var migrated = AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
            [DbKey],
            [FxKey, GatewayKey],
            isHistoricalMigrationMarkerPresent: static () => false,
            hasCurrentEntry: key => current.ContainsKey(key),
            migrateKey: key => MigrateInMemoryKey(key, current, legacy, historicalMigrationCompleted: false));

        Assert.Equal(3, migrated);
        Assert.Equal("db-secret-key", current[DbKey].GetValue());
        Assert.Equal(string.Empty, current[FxKey].GetValue());
        Assert.Equal("{\"version\":1}", current[GatewayKey].GetValue());
        Assert.False(legacy.ContainsKey(DbKey));
        Assert.False(legacy.ContainsKey(FxKey));
        Assert.False(legacy.ContainsKey(GatewayKey));
        Assert.Equal("preserve-me", legacy["unrelated_key"]);
    }

    [Fact]
    public void MigrateKnownKeys_WhenHistoricalMarkerPresentAndDbKeyPresent_CleansStaleDbKeyAndSkipsAbsentOptionalKeys()
    {
        var current = new Dictionary<string, AndroidProtectedEntryFormat.Entry>(StringComparer.Ordinal)
        {
            [DbKey] = AndroidProtectedEntryFormat.Entry.ForValue("current-db-key"),
        };
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DbKey] = "stale-legacy-db-key",
            [FxKey] = "unmigrated-fx-under-global-flag",
        };
        var visited = new List<string>();

        var migrated = AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
            [DbKey],
            [FxKey, GatewayKey],
            isHistoricalMigrationMarkerPresent: static () => true,
            hasCurrentEntry: key => current.ContainsKey(key),
            migrateKey: key =>
            {
                visited.Add(key);
                return MigrateInMemoryKey(key, current, legacy, historicalMigrationCompleted: true);
            });

        Assert.Equal(1, migrated);
        Assert.Equal([DbKey], visited);
        Assert.Equal("current-db-key", current[DbKey].GetValue());
        Assert.False(legacy.ContainsKey(DbKey));
        Assert.Equal("unmigrated-fx-under-global-flag", legacy[FxKey]);
    }

    [Fact]
    public void MigrateKnownKeys_WhenHistoricalMarkerPresentAndDbKeyMissing_ThrowsFailClosed()
    {
        var current = new Dictionary<string, AndroidProtectedEntryFormat.Entry>(StringComparer.Ordinal);
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DbKey] = "ambiguous-legacy-db-key",
        };

        Assert.Throws<ProtectedStorageUnavailableException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
                [DbKey],
                [FxKey, GatewayKey],
                isHistoricalMigrationMarkerPresent: static () => true,
                hasCurrentEntry: key => current.ContainsKey(key),
                migrateKey: key => MigrateInMemoryKey(key, current, legacy, historicalMigrationCompleted: true)));

        Assert.Empty(current);
        Assert.Equal("ambiguous-legacy-db-key", legacy[DbKey]);
    }

    [Fact]
    public void MigrateKnownKeys_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
            null!, [], static () => false, static _ => false, static _ => false));
        Assert.Throws<ArgumentNullException>(() => AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
            [], null!, static () => false, static _ => false, static _ => false));
        Assert.Throws<ArgumentNullException>(() => AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
            [], [], null!, static _ => false, static _ => false));
        Assert.Throws<ArgumentNullException>(() => AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
            [], [], static () => false, null!, static _ => false));
        Assert.Throws<ArgumentNullException>(() => AndroidPerKeyLegacyMigrationCoordinator.MigrateKnownKeys(
            [], [], static () => false, static _ => false, null!));
    }

    private static bool MigrateInMemoryKey(
        string key,
        Dictionary<string, AndroidProtectedEntryFormat.Entry> current,
        Dictionary<string, string> legacy,
        bool historicalMigrationCompleted)
    {
        current.TryGetValue(key, out var existing);
        return AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
            key,
            existing,
            historicalMigrationCompleted,
            readLegacyValue: () => legacy.TryGetValue(key, out var value) ? value : null,
            writeCurrent: entry => current[key] = entry,
            readAuthenticatedCurrent: () => current[key],
            deleteLegacy: () => legacy.Remove(key));
    }
}
