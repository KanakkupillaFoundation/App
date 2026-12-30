using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Android.Services;
using EntryKind = Kanakkupilla.Platform.Android.Services.AndroidProtectedEntryFormat.EntryKind;

namespace Kanakkupilla.Application.Tests.Services;

// The original portable production source is linked. Real managed AES-GCM is used here;
// these cases do not emulate Java Cipher, Android Keystore, native admission or preference durability.
public sealed class AndroidProtectedEntryFormatTests
{
    private static readonly byte[] VectorKey = Convert.FromHexString(
        "000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F");
    private static readonly byte[] VectorNonce = Convert.FromHexString("202122232425262728292A2B");
    private const string LogicalKey = "db_encryption_key";

    [Theory]
    [InlineData("")]
    [InlineData("private-value")]
    [InlineData("₹ 123.45")]
    [InlineData("kpsd1")]
    [InlineData("\uFFFD")]
    [InlineData("\U0001F4B0")]
    [InlineData("\u00E9")]
    [InlineData("e\u0301")]
    public void Existing_kpse1_literal_AAD_values_remain_values_including_empty(string value)
    {
        AndroidProtectedEntryFormat.ValidateWriteValue(value);
        var ciphertext = Encrypt(AndroidProtectedEntryFormat.EncodeValue(value),
            Encoding.UTF8.GetBytes("Kanakkupilla|secure-storage|kpse1|db_encryption_key"));
        var encoded = AndroidProtectedEntryFormat.Encode(EntryKind.Value, VectorNonce, ciphertext);
        using var parsed = AndroidProtectedEntryFormat.Parse(encoded);
        var entry = Authenticate(parsed, LogicalKey);
        var discovered = AndroidProtectedEntryFormat.ResolveExisting(entry, legacyMayContainKey: true);

        Assert.StartsWith("kpse1.", encoded, StringComparison.Ordinal);
        Assert.Equal(EntryKind.Value, parsed.Kind);
        Assert.Equal(value == "" ? 16 : Encoding.UTF8.GetByteCount(value) + 16, ciphertext.Length);
        Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Existing, discovered.State);
        Assert.Equal(value, entry.GetValue());
        Assert.Equal(value, discovered.GetExistingValue());
    }

    [Fact]
    public void Deletion_has_its_own_authenticated_domain_and_never_revives_legacy()
    {
        var ciphertext = Encrypt(Array.Empty<byte>(),
            Encoding.UTF8.GetBytes("Kanakkupilla|secure-storage|kpsd1|db_encryption_key"));
        var encoded = AndroidProtectedEntryFormat.Encode(EntryKind.Deleted, VectorNonce, ciphertext);
        using var parsed = AndroidProtectedEntryFormat.Parse(encoded);
        var entry = Authenticate(parsed, LogicalKey);
        var discovered = AndroidProtectedEntryFormat.ResolveExisting(entry, legacyMayContainKey: true);

        Assert.StartsWith("kpsd1.", encoded, StringComparison.Ordinal);
        Assert.Equal(16, ciphertext.Length);
        Assert.Equal(EntryKind.Deleted, entry.Kind);
        Assert.Throws<InvalidOperationException>(() => entry.GetValue());
        Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Absent, discovered.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Changing_only_the_prefix_cannot_turn_empty_into_deletion_or_deletion_into_value(bool deleted)
    {
        var kind = deleted ? EntryKind.Deleted : EntryKind.Value;
        var envelope = AndroidProtectedEntryFormat.Encode(kind, VectorNonce,
            Encrypt(Array.Empty<byte>(), AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, kind)));
        var changed = (deleted ? "kpse1" : "kpsd1") + envelope[5..];
        using var parsed = AndroidProtectedEntryFormat.Parse(changed);

        Assert.ThrowsAny<CryptographicException>(() => Authenticate(parsed, LogicalKey));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Logical_key_and_kind_are_bound_to_the_real_GCM_authentication(bool deleted)
    {
        var kind = deleted ? EntryKind.Deleted : EntryKind.Value;
        using var parsed = AndroidProtectedEntryFormat.Parse(AndroidProtectedEntryFormat.Encode(kind, VectorNonce,
            Encrypt(Array.Empty<byte>(), AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, kind))));

        Assert.ThrowsAny<CryptographicException>(() => Authenticate(parsed, "exchange-rate-api-key"));
        var changedKey = VectorKey.ToArray();
        changedKey[0] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => Authenticate(parsed, LogicalKey, changedKey));
    }

    [Theory]
    [InlineData("nonce")]
    [InlineData("ciphertext")]
    [InlineData("tag")]
    public void Tampered_nonce_ciphertext_or_tag_is_not_an_authenticated_value(string change)
    {
        var nonce = VectorNonce.ToArray();
        var ciphertext = Encrypt(Encoding.UTF8.GetBytes("original"),
            AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, EntryKind.Value));
        if (change == "nonce") nonce[0] ^= 1;
        else if (change == "ciphertext") ciphertext[0] ^= 1;
        else ciphertext[^1] ^= 1;
        using var parsed = AndroidProtectedEntryFormat.Parse(
            AndroidProtectedEntryFormat.Encode(EntryKind.Value, nonce, ciphertext));

        Assert.ThrowsAny<CryptographicException>(() => Authenticate(parsed, LogicalKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("kpse2.AAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAA==")]
    [InlineData("kpse1.AAAAAAAAAAAAAAAA")]
    [InlineData("kpse1.AAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAA==.extra")]
    [InlineData("kpse1.!.AAAAAAAAAAAAAAAAAAAAAA==")]
    [InlineData("kpse1.AAAAAAAAAAAAAAAA.!")]
    [InlineData("kpse1.AAAAAAAAAAAAAAA=.AAAAAAAAAAAAAAAAAAAAAA==")]
    [InlineData("kpse1.AAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAA")]
    [InlineData("kpsd1.AAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Unsupported_malformed_or_truncated_envelopes_refuse_before_authentication(string envelope)
        => Assert.Throws<CryptographicException>(() => AndroidProtectedEntryFormat.Parse(envelope));

    [Fact]
    public void A_well_shaped_but_forged_tag_only_value_is_not_accepted_as_empty()
    {
        using var parsed = AndroidProtectedEntryFormat.Parse("kpse1.AAAAAAAAAAAAAAAA.AAAAAAAAAAAAAAAAAAAAAA==");

        Assert.ThrowsAny<CryptographicException>(() => Authenticate(parsed, LogicalKey));
    }

    [Fact]
    public void Authenticated_nonempty_deletion_payload_is_rejected_even_after_real_GCM()
    {
        var associatedData = AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, EntryKind.Deleted);
        var encrypted = Encrypt(new byte[] { 1 }, associatedData);
        var plaintext = new byte[1];
        using var cipher = new AesGcm(VectorKey, 16);
        cipher.Decrypt(VectorNonce, encrypted.AsSpan(0, 1), encrypted.AsSpan(1), plaintext, associatedData);

        Assert.Throws<CryptographicException>(() => AndroidProtectedEntryFormat.DecodeAuthenticated(
            EntryKind.Deleted, plaintext, strictEncoding: true));
        Assert.Throws<CryptographicException>(() => AndroidProtectedEntryFormat.Encode(
            EntryKind.Deleted, VectorNonce, encrypted));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Existing_UTF8_compatibility_and_strict_discovery_remain_distinct(bool strict)
    {
        var encoded = AndroidProtectedEntryFormat.Encode(EntryKind.Value, VectorNonce,
            Encrypt(new byte[] { 0xff }, AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, EntryKind.Value)));
        using var parsed = AndroidProtectedEntryFormat.Parse(encoded);
        if (strict)
            Assert.Throws<DecoderFallbackException>(() => Authenticate(parsed, LogicalKey, strictEncoding: true));
        else
            Assert.Equal("\uFFFD", Authenticate(parsed, LogicalKey, strictEncoding: false).GetValue());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void Historical_true_marker_refuses_missing_current_instead_of_resolving_legacy_or_absence(bool? marker)
    {
        var markerXml = marker.HasValue
            ? $"<boolean name=\"legacy_androidx_migration_complete_v1\" value=\"{marker.Value.ToString().ToLowerInvariant()}\" />" : "";
        WithSnapshot("<map>" + markerXml + "</map>", snapshot =>
        {
            _ = snapshot.GetBoolean("legacy_androidx_migration_complete_v1");
            Assert.Null(snapshot.GetString("selected-hash"));
            if (marker == true)
            {
                Assert.Throws<ProtectedStorageUnavailableException>(() => AndroidProtectedEntryFormat.ResolveExisting(
                    null, legacyMayContainKey: true, historicalMigrationCompleted: true));
                Assert.Throws<ProtectedStorageUnavailableException>(() => AndroidProtectedEntryFormat.ResolveExisting(
                    null, legacyMayContainKey: false, historicalMigrationCompleted: true));
            }
            else
            {
                Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.LegacyUpgradeRequired,
                    AndroidProtectedEntryFormat.ResolveExisting(null, legacyMayContainKey: true).State);
                Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Absent,
                    AndroidProtectedEntryFormat.ResolveExisting(null, legacyMayContainKey: false).State);
            }
        });
    }

    [Fact]
    public void Historical_marker_with_wrong_type_is_refused_without_rewriting_it()
        => WithSnapshot("<map><string name=\"legacy_androidx_migration_complete_v1\">true</string></map>", snapshot =>
            Assert.Throws<InvalidDataException>(() => snapshot.GetBoolean("legacy_androidx_migration_complete_v1")));

    [Theory]
    [InlineData("db_encryption_key", "64625F656E6372797074696F6E5F6B6579")]
    [InlineData("\uFFFD", "EFBFBD")]
    [InlineData("\U0001F4B0", "F09F92B0")]
    [InlineData("\u00E9", "C3A9")]
    [InlineData("e\u0301", "65CC81")]
    public void Valid_logical_keys_keep_literal_UTF8_storage_and_AAD_identity(string key, string expectedHex)
    {
        AndroidProtectedEntryFormat.ValidateKey(key);
        var expectedKeyBytes = Convert.FromHexString(expectedHex);
        var expectedAssociatedData = Encoding.UTF8.GetBytes("Kanakkupilla|secure-storage|kpse1|")
            .Concat(expectedKeyBytes).ToArray();
        var associatedData = AndroidProtectedEntryFormat.CreateAssociatedData(key, EntryKind.Value);
        try
        {
            Assert.Equal(Convert.ToHexString(SHA256.HashData(expectedKeyBytes)).ToLowerInvariant(),
                AndroidProtectedEntryFormat.CreateStorageKey(key));
            Assert.Equal(expectedAssociatedData, associatedData);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expectedKeyBytes);
            CryptographicOperations.ZeroMemory(expectedAssociatedData);
            CryptographicOperations.ZeroMemory(associatedData);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Malformed_logical_keys_refuse_validation_identity_and_AAD_encoding(int kind)
    {
        Assert.Throws<EncoderFallbackException>(() =>
            AndroidProtectedEntryFormat.ValidateKey(CreateMalformedUtf16(kind)));
        Assert.Throws<EncoderFallbackException>(() =>
            AndroidProtectedEntryFormat.CreateStorageKey(CreateMalformedUtf16(kind)));
        Assert.Throws<EncoderFallbackException>(() =>
            AndroidProtectedEntryFormat.CreateAssociatedData(CreateMalformedUtf16(kind), EntryKind.Value));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Malformed_new_values_refuse_write_validation_and_encoding(int kind)
    {
        Assert.Throws<EncoderFallbackException>(() =>
            AndroidProtectedEntryFormat.ValidateWriteValue(CreateMalformedUtf16(kind)));
        Assert.Throws<EncoderFallbackException>(() =>
            AndroidProtectedEntryFormat.EncodeValue(CreateMalformedUtf16(kind)));
    }

    [Theory]
    [InlineData("0000000000000000")] // Empty STRING remains a present legacy entry.
    [InlineData("000000000000000161")] // ASCII a.
    [InlineData("0000000000000003E282B9")] // U+20B9 has three UTF8 bytes.
    [InlineData("00000000000000085F5F4E554C4C5F5F")] // __NULL__ does not grant absence or recovery.
    public void Canonical_authenticated_legacy_STRING_payload_shapes_are_supported(string literalHex)
    {
        var plaintext = Convert.FromHexString(literalHex);
        try { AndroidProtectedEntryFormat.ValidateAuthenticatedLegacyStringPayload(plaintext); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Theory]
    [InlineData("00000000000000")] // Truncated header.
    [InlineData("0000000100000000")] // Unsupported non-STRING type.
    [InlineData("00000000FFFFFFFF")] // Negative declared length.
    [InlineData("0000000000000001")] // Missing declared payload byte.
    [InlineData("000000000000000061")] // Undeclared trailing byte.
    public void Unsupported_authenticated_legacy_STRING_shapes_refuse_without_decoding(string literalHex)
    {
        var plaintext = Convert.FromHexString(literalHex);
        try
        {
            Assert.Throws<InvalidDataException>(() =>
                AndroidProtectedEntryFormat.ValidateAuthenticatedLegacyStringPayload(plaintext));
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Fact]
    public void Malformed_UTF8_in_an_exact_legacy_STRING_shape_retains_decoder_refusal()
    {
        var plaintext = Convert.FromHexString("0000000000000001FF");
        try
        {
            Assert.Throws<DecoderFallbackException>(() =>
                AndroidProtectedEntryFormat.ValidateAuthenticatedLegacyStringPayload(plaintext));
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Authenticated_current_intent_outweighs_a_true_historical_marker(bool deleted)
    {
        var kind = deleted ? EntryKind.Deleted : EntryKind.Value;
        var envelope = AndroidProtectedEntryFormat.Encode(kind, VectorNonce,
            Encrypt(Array.Empty<byte>(), AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, kind)));
        using var parsed = AndroidProtectedEntryFormat.Parse(envelope);
        var authenticated = Authenticate(parsed, LogicalKey);

        var result = AndroidProtectedEntryFormat.ResolveExisting(authenticated,
            legacyMayContainKey: true, historicalMigrationCompleted: true);

        Assert.Equal(deleted ? SecureStorageDiscoveryResult.DiscoveryState.Absent
            : SecureStorageDiscoveryResult.DiscoveryState.Existing, result.State);
        if (!deleted) Assert.Equal(string.Empty, result.GetExistingValue());
    }

    [Fact]
    public void Negative_read_recheck_refuses_a_new_true_marker_with_the_same_missing_key()
    {
        WithSnapshot("<map><boolean name=\"legacy_androidx_migration_complete_v1\" value=\"false\" /></map>", first =>
        {
            Assert.Null(first.GetString("selected-hash"));
            AndroidProtectedEntryFormat.RequireUnambiguousLegacyRead(
                first.GetBoolean("legacy_androidx_migration_complete_v1"));
            WithSnapshot("<map><boolean name=\"legacy_androidx_migration_complete_v1\" value=\"true\" /></map>", later =>
            {
                Assert.Null(later.GetString("selected-hash"));
                Assert.Throws<ProtectedStorageUnavailableException>(() =>
                    AndroidProtectedEntryFormat.RequireUnambiguousLegacyRead(
                        later.GetBoolean("legacy_androidx_migration_complete_v1")));
            });
        });
    }

    [Theory]
    [InlineData(0, false, false, false, false)]
    [InlineData(0, false, true, true, false)]
    [InlineData(0, true, false, true, true)]
    [InlineData(0, true, true, true, true)]
    [InlineData(1, false, false, true, true)]
    [InlineData(1, false, true, true, true)]
    [InlineData(1, true, false, true, true)]
    [InlineData(1, true, true, true, true)]
    [InlineData(2, false, false, false, false)]
    [InlineData(2, false, true, false, false)]
    [InlineData(2, true, false, true, true)]
    [InlineData(2, true, true, true, true)]
    public void Remove_decision_requires_exact_authenticated_intent_without_inventing_prior_presence(
        int currentKind, bool legacyContainsKey, bool marker, bool requiresIntent, bool priorPresence)
    {
        AndroidProtectedEntryFormat.Entry? authenticated = null;
        if (currentKind != 0)
        {
            var kind = currentKind == 1 ? EntryKind.Value : EntryKind.Deleted;
            using var parsed = AndroidProtectedEntryFormat.Parse(AndroidProtectedEntryFormat.Encode(kind,
                VectorNonce, Encrypt(Array.Empty<byte>(), AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, kind))));
            authenticated = Authenticate(parsed, LogicalKey);
        }

        var decision = AndroidProtectedEntryFormat.ResolveRemoval(authenticated, legacyContainsKey, marker);

        Assert.Equal(requiresIntent, decision.RequiresAuthenticatedDeletion);
        Assert.Equal(priorPresence, decision.PriorPresenceKnown);
    }

    [Fact]
    public void Ambiguous_remove_intent_changes_only_its_selected_entry_and_preserves_unrelated_authority()
    {
        const string otherKey = "exchange-rate-api-key";
        var otherStorageKey = AndroidProtectedEntryFormat.CreateStorageKey(otherKey);
        var selectedStorageKey = AndroidProtectedEntryFormat.CreateStorageKey(LogicalKey);
        Assert.NotEqual(selectedStorageKey, otherStorageKey);
        var otherEnvelope = AndroidProtectedEntryFormat.Encode(EntryKind.Value, VectorNonce,
            Encrypt(Encoding.UTF8.GetBytes("unrelated-original"),
                AndroidProtectedEntryFormat.CreateAssociatedData(otherKey, EntryKind.Value)));
        var deletionEnvelope = AndroidProtectedEntryFormat.Encode(EntryKind.Deleted, VectorNonce,
            Encrypt(Array.Empty<byte>(), AndroidProtectedEntryFormat.CreateAssociatedData(LogicalKey, EntryKind.Deleted)));
        var beforeXml = $"<map><boolean name=\"legacy_androidx_migration_complete_v1\" value=\"true\" /><string name=\"{otherStorageKey}\">{otherEnvelope}</string></map>";
        WithSnapshot(beforeXml, before =>
        {
            var decision = AndroidProtectedEntryFormat.ResolveRemoval(null, legacyContainsKey: false,
                before.GetBoolean("legacy_androidx_migration_complete_v1"));
            Assert.True(decision.RequiresAuthenticatedDeletion);
            Assert.False(decision.PriorPresenceKnown);
            var afterXml = beforeXml.Replace("</map>", $"<string name=\"{selectedStorageKey}\">{deletionEnvelope}</string></map>", StringComparison.Ordinal);
            WithSnapshot(afterXml, after =>
            {
                Assert.True(before.HasSameEntries(after, replacedStringKey: selectedStorageKey,
                    replacedStringValue: deletionEnvelope));
                Assert.Equal(otherEnvelope, after.GetString(otherStorageKey));
                Assert.True(after.GetBoolean("legacy_androidx_migration_complete_v1"));
                using var selected = AndroidProtectedEntryFormat.Parse(after.GetString(selectedStorageKey)!);
                Assert.Equal(SecureStorageDiscoveryResult.DiscoveryState.Absent,
                    AndroidProtectedEntryFormat.ResolveExisting(Authenticate(selected, LogicalKey),
                        legacyMayContainKey: true, historicalMigrationCompleted: true).State);
                using var other = AndroidProtectedEntryFormat.Parse(after.GetString(otherStorageKey)!);
                Assert.Equal("unrelated-original", Authenticate(other, otherKey).GetValue());
                WithSnapshot(afterXml.Replace(otherEnvelope, "changed-unrelated-entry", StringComparison.Ordinal), changed =>
                    Assert.False(before.HasSameEntries(changed, replacedStringKey: selectedStorageKey,
                        replacedStringValue: deletionEnvelope)));
            });
        });
    }

    [Theory]
    [InlineData("0000000000000000", "")] // G064.02.08.06.10: empty legacy STRING decodes as empty string, never absent.
    [InlineData("000000000000000161", "a")]
    [InlineData("0000000000000003E282B9", "\u20B9")]
    [InlineData("0000000000000004F09F92B0", "\U0001F4B0")]
    [InlineData("000000000000000365CC81", "e\u0301")]
    public void DecodeAuthenticatedLegacyStringPayload_decodes_empty_ascii_and_unicode(string literalHex, string expected)
    {
        var plaintext = Convert.FromHexString(literalHex);
        try
        {
            Assert.Equal(expected, AndroidProtectedEntryFormat.DecodeAuthenticatedLegacyStringPayload(plaintext));
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Fact]
    public void DecodeAuthenticatedLegacyStringPayload_refuses_null_sentinel_while_discovery_validation_retains_it()
    {
        Assert.Equal("__NULL__", AndroidProtectedEntryFormat.AndroidXNullSentinel);
        var plaintext = Convert.FromHexString("00000000000000085F5F4E554C4C5F5F");
        try
        {
            AndroidProtectedEntryFormat.ValidateAuthenticatedLegacyStringPayload(plaintext);
            Assert.Throws<InvalidDataException>(() =>
                AndroidProtectedEntryFormat.DecodeAuthenticatedLegacyStringPayload(plaintext));
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Theory]
    [InlineData("00000000000000")]
    [InlineData("0000000100000000")]
    [InlineData("00000000FFFFFFFF")]
    [InlineData("0000000000000001")]
    [InlineData("000000000000000061")]
    public void DecodeAuthenticatedLegacyStringPayload_refuses_invalid_type_or_length(string literalHex)
    {
        var plaintext = Convert.FromHexString(literalHex);
        try
        {
            Assert.Throws<InvalidDataException>(() =>
                AndroidProtectedEntryFormat.DecodeAuthenticatedLegacyStringPayload(plaintext));
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Fact]
    public void DecodeAuthenticatedLegacyStringPayload_refuses_malformed_UTF8()
    {
        var plaintext = Convert.FromHexString("0000000000000001FF");
        try
        {
            Assert.Throws<DecoderFallbackException>(() =>
                AndroidProtectedEntryFormat.DecodeAuthenticatedLegacyStringPayload(plaintext));
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    [Fact]
    public void Coordinator_rejects_invalid_and_malformed_keys_before_touching_storage()
    {
        var readCalls = 0;
        var writeCalls = 0;
        var deleteCalls = 0;
        foreach (var badKey in new string?[] { null, "", " " })
        {
            Assert.ThrowsAny<ArgumentException>(() => AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                badKey!,
                null,
                false,
                () => { readCalls++; return "val"; },
                _ => writeCalls++,
                () => AndroidProtectedEntryFormat.Entry.ForValue("val"),
                () => { deleteCalls++; return true; }));
        }
        for (var kind = 0; kind < 4; kind++)
        {
            var malformed = CreateMalformedUtf16(kind);
            Assert.Throws<EncoderFallbackException>(() => AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                malformed,
                null,
                false,
                () => { readCalls++; return "val"; },
                _ => writeCalls++,
                () => AndroidProtectedEntryFormat.Entry.ForValue("val"),
                () => { deleteCalls++; return true; }));
        }
        Assert.Equal(0, readCalls);
        Assert.Equal(0, writeCalls);
        Assert.Equal(0, deleteCalls);
    }

    [Fact]
    public void Coordinator_isolates_selected_key_and_preserves_unrelated_missing_and_new_set()
    {
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["db_encryption_key"] = "db-secret-value",
            ["exchange_rate_api_key"] = "fx-secret-value",
        };
        var current = new Dictionary<string, AndroidProtectedEntryFormat.Entry>(StringComparer.Ordinal)
        {
            ["existing_other"] = AndroidProtectedEntryFormat.Entry.ForValue("unchanged-current"),
        };

        var missingResult = RunCoordinator("missing_key", current, legacy, historicalMigrationCompleted: false);
        Assert.False(missingResult);
        Assert.Equal(2, legacy.Count);
        Assert.Single(current);

        var migrated = RunCoordinator("db_encryption_key", current, legacy, historicalMigrationCompleted: false);
        Assert.True(migrated);
        Assert.Equal("db-secret-value", current["db_encryption_key"].GetValue());
        Assert.Equal("unchanged-current", current["existing_other"].GetValue());
        Assert.False(legacy.ContainsKey("db_encryption_key"));
        Assert.Equal("fx-secret-value", legacy["exchange_rate_api_key"]);

        // An unrelated new Set after missing-key migration remains unaffected.
        current["new_key"] = AndroidProtectedEntryFormat.Entry.ForValue("fresh-value");
        Assert.Equal("fresh-value", current["new_key"].GetValue());
        Assert.Equal("fx-secret-value", legacy["exchange_rate_api_key"]);
    }

    [Fact]
    public void Coordinator_empty_value_copies_verifies_authenticated_readback_then_deletes()
    {
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal) { [LogicalKey] = string.Empty };
        var current = new Dictionary<string, AndroidProtectedEntryFormat.Entry>(StringComparer.Ordinal);
        var sequence = new List<string>();

        var migrated = AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
            LogicalKey,
            currentEntry: null,
            historicalMigrationCompleted: false,
            readLegacyValue: () =>
            {
                sequence.Add("readLegacy");
                return legacy.TryGetValue(LogicalKey, out var val) ? val : null;
            },
            writeCurrent: entry =>
            {
                sequence.Add($"write:{entry.Kind}");
                current[LogicalKey] = entry;
            },
            readAuthenticatedCurrent: () =>
            {
                var readback = current[LogicalKey];
                sequence.Add($"readback:{readback.Kind}:{readback.GetValue()}");
                return readback;
            },
            deleteLegacy: () =>
            {
                sequence.Add("deleteLegacy");
                return legacy.Remove(LogicalKey);
            });

        Assert.True(migrated);
        Assert.Equal(new[] { "readLegacy", "write:Value", "readback:Value:", "deleteLegacy", "readback:Value:" }, sequence);
        Assert.False(legacy.ContainsKey(LogicalKey));
        Assert.Equal(EntryKind.Value, current[LogicalKey].Kind);
        Assert.Equal(string.Empty, current[LogicalKey].GetValue());
    }

    [Fact]
    public void Coordinator_refuses_null_sentinel_without_writing_or_deleting()
    {
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [LogicalKey] = AndroidProtectedEntryFormat.AndroidXNullSentinel,
        };
        var writeCalls = 0;
        var deleteCalls = 0;

        var failure = Assert.Throws<ProtectedStorageUnavailableException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: false,
                readLegacyValue: () => legacy[LogicalKey],
                writeCurrent: _ => writeCalls++,
                readAuthenticatedCurrent: () => throw new InvalidOperationException("Unexpected readback"),
                deleteLegacy: () => { deleteCalls++; return true; }));

        Assert.IsType<InvalidDataException>(failure.InnerException);
        Assert.Equal(0, writeCalls);
        Assert.Equal(0, deleteCalls);
        Assert.Equal(AndroidProtectedEntryFormat.AndroidXNullSentinel, legacy[LogicalKey]);
    }

    [Fact]
    public void Coordinator_refuses_ambiguous_historical_marker_before_reading_or_deleting_legacy()
    {
        var legacyReadCalls = 0;
        var writeCalls = 0;
        var deleteCalls = 0;
        var cleanupCalls = 0;

        Assert.Throws<ProtectedStorageUnavailableException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: true,
                readLegacyValue: () => { legacyReadCalls++; return "legacy-secret"; },
                writeCurrent: _ => writeCalls++,
                readAuthenticatedCurrent: () => throw new InvalidOperationException("Unexpected readback"),
                deleteLegacy: () => { deleteCalls++; return true; },
                () => cleanupCalls++));

        Assert.Equal(0, legacyReadCalls);
        Assert.Equal(0, writeCalls);
        Assert.Equal(0, deleteCalls);
        Assert.Equal(1, cleanupCalls);
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, false)]
    [InlineData(false, "stale-old", false)]
    [InlineData(false, "", false)]
    [InlineData(false, "__NULL__", false)]
    [InlineData(true, "stale-old", true)]
    [InlineData(true, "__NULL__", true)]
    public void Coordinator_preserves_existing_authenticated_intent_without_overwriting_and_cleans_only_stale_legacy(
        bool currentIsDeleted, string? staleLegacyValue, bool historicalMarker)
    {
        var currentEntry = currentIsDeleted
            ? AndroidProtectedEntryFormat.Entry.Deleted()
            : AndroidProtectedEntryFormat.Entry.ForValue("preserved-current-value");
        var current = new Dictionary<string, AndroidProtectedEntryFormat.Entry>(StringComparer.Ordinal)
        {
            [LogicalKey] = currentEntry,
        };
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal);
        if (staleLegacyValue is not null)
            legacy[LogicalKey] = staleLegacyValue;

        var writeCalls = 0;
        var deleteCalls = 0;
        var migrated = AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
            LogicalKey,
            currentEntry,
            historicalMarker,
            readLegacyValue: () => legacy.TryGetValue(LogicalKey, out var value) ? value : null,
            writeCurrent: _ => writeCalls++,
            readAuthenticatedCurrent: () => current[LogicalKey],
            deleteLegacy: () => { deleteCalls++; return legacy.Remove(LogicalKey); });

        Assert.Equal(0, writeCalls);
        Assert.Equal(staleLegacyValue is not null, migrated);
        Assert.Equal(staleLegacyValue is not null ? 1 : 0, deleteCalls);
        Assert.False(legacy.ContainsKey(LogicalKey));
        Assert.Same(currentEntry, current[LogicalKey]);
        if (currentIsDeleted)
            Assert.Equal(EntryKind.Deleted, current[LogicalKey].Kind);
        else
            Assert.Equal("preserved-current-value", current[LogicalKey].GetValue());
    }

    [Fact]
    public void Coordinator_failed_write_retains_legacy_and_preserves_primary_plus_ordered_cleanups()
    {
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal) { [LogicalKey] = "legacy-secret" };
        var writeFailure = new InvalidOperationException("Disk write failed.");
        var cleanup1Failure = new IOException("Cleanup 1 failed.");
        var cleanup2Failure = new ObjectDisposedException("Cleanup 2 failed.");
        var readbackCalls = 0;
        var deleteCalls = 0;

        var aggregate = Assert.Throws<AggregateException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: false,
                readLegacyValue: () => legacy[LogicalKey],
                writeCurrent: _ => throw writeFailure,
                readAuthenticatedCurrent: () => { readbackCalls++; return AndroidProtectedEntryFormat.Entry.ForValue("legacy-secret"); },
                deleteLegacy: () => { deleteCalls++; return legacy.Remove(LogicalKey); },
                () => throw cleanup1Failure,
                () => throw cleanup2Failure));

        Assert.Equal(0, readbackCalls);
        Assert.Equal(0, deleteCalls);
        Assert.Equal("legacy-secret", legacy[LogicalKey]);
        Assert.Equal(new Exception[] { writeFailure, cleanup1Failure, cleanup2Failure }, aggregate.InnerExceptions);
    }

    [Fact]
    public void Coordinator_failed_readback_retains_legacy_and_preserves_primary_failure()
    {
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal) { [LogicalKey] = "legacy-secret" };
        var decryptFailure = new CryptographicException("Keystore readback failed.");
        var deleteCalls = 0;

        var thrown = Assert.Throws<CryptographicException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: false,
                readLegacyValue: () => legacy[LogicalKey],
                writeCurrent: _ => { },
                readAuthenticatedCurrent: () => throw decryptFailure,
                deleteLegacy: () => { deleteCalls++; return legacy.Remove(LogicalKey); }));

        Assert.Same(decryptFailure, thrown);
        Assert.Equal(0, deleteCalls);
        Assert.Equal("legacy-secret", legacy[LogicalKey]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Coordinator_readback_mismatch_or_deleted_retains_legacy_and_preserves_error_ordering(bool deletedReadback)
    {
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal) { [LogicalKey] = "legacy-secret" };
        var cleanupFailure = new IOException("Cleanup failure.");
        var deleteCalls = 0;
        var mismatchedEntry = deletedReadback
            ? AndroidProtectedEntryFormat.Entry.Deleted()
            : AndroidProtectedEntryFormat.Entry.ForValue("wrong-value");

        var aggregate = Assert.Throws<AggregateException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: false,
                readLegacyValue: () => legacy[LogicalKey],
                writeCurrent: _ => { },
                readAuthenticatedCurrent: () => mismatchedEntry,
                deleteLegacy: () => { deleteCalls++; return legacy.Remove(LogicalKey); },
                () => throw cleanupFailure));

        Assert.Equal(0, deleteCalls);
        Assert.Equal("legacy-secret", legacy[LogicalKey]);
        Assert.Equal(2, aggregate.InnerExceptions.Count);
        Assert.IsType<CryptographicException>(aggregate.InnerExceptions[0]);
        Assert.Same(cleanupFailure, aggregate.InnerExceptions[1]);
    }

    [Fact]
    public void Coordinator_failed_delete_and_cleanup_preserve_first_primary_plus_ordered_cleanups()
    {
        var deleteFailure = new IOException("Commit failed.");
        var cleanupFailure = new ObjectDisposedException("Close failed.");

        var aggregate = Assert.Throws<AggregateException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: false,
                readLegacyValue: () => "legacy-secret",
                writeCurrent: _ => { },
                readAuthenticatedCurrent: () => AndroidProtectedEntryFormat.Entry.ForValue("legacy-secret"),
                deleteLegacy: () => throw deleteFailure,
                () => throw cleanupFailure));

        Assert.Equal(new Exception[] { deleteFailure, cleanupFailure }, aggregate.InnerExceptions);
    }

    [Fact]
    public void Coordinator_primary_success_with_cleanup_failures_preserves_ordered_cleanup_errors()
    {
        var cleanup1Failure = new IOException("Cleanup 1 failed.");
        var cleanup2Failure = new InvalidOperationException("Cleanup 2 failed.");

        var single = Assert.Throws<IOException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: false,
                readLegacyValue: () => "legacy-secret",
                writeCurrent: _ => { },
                readAuthenticatedCurrent: () => AndroidProtectedEntryFormat.Entry.ForValue("legacy-secret"),
                deleteLegacy: () => true,
                () => throw cleanup1Failure));
        Assert.Same(cleanup1Failure, single);

        var multiple = Assert.Throws<AggregateException>(() =>
            AndroidPerKeyLegacyMigrationCoordinator.MigrateKey(
                LogicalKey,
                currentEntry: null,
                historicalMigrationCompleted: false,
                readLegacyValue: () => "legacy-secret",
                writeCurrent: _ => { },
                readAuthenticatedCurrent: () => AndroidProtectedEntryFormat.Entry.ForValue("legacy-secret"),
                deleteLegacy: () => true,
                () => throw cleanup1Failure,
                () => throw cleanup2Failure));
        Assert.Equal(new Exception[] { cleanup1Failure, cleanup2Failure }, multiple.InnerExceptions);
    }

    private static bool RunCoordinator(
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

    private static string CreateMalformedUtf16(int kind)
    {
        // Only the integer crosses attribute metadata. Assert the exact runtime code units
        // before each consumed guard/encoder; no malformed attribute string can be repaired.
        var units = kind switch
        {
            0 => new[] { (char)0xD800 },
            1 => new[] { (char)0xDC00 },
            2 => new[] { 'x', (char)0xD800, 'y' },
            3 => new[] { (char)0xDC00, (char)0xD800 },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var value = new string(units);
        Assert.Equal(units, value.ToCharArray());
        return value;
    }

    private static byte[] Encrypt(byte[] plaintext, byte[] associatedData)
    {
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var cipher = new AesGcm(VectorKey, 16);
        cipher.Encrypt(VectorNonce, plaintext, ciphertext, tag, associatedData);
        return ciphertext.Concat(tag).ToArray(); // Java DoFinal's ciphertext-plus-tag representation.
    }

    private static AndroidProtectedEntryFormat.Entry Authenticate(AndroidProtectedEntryFormat.Envelope envelope,
        string logicalKey, byte[]? key = null, bool strictEncoding = true)
    {
        var plaintext = new byte[envelope.Ciphertext.Length - 16];
        var associatedData = AndroidProtectedEntryFormat.CreateAssociatedData(logicalKey, envelope.Kind);
        try
        {
            using var cipher = new AesGcm(key ?? VectorKey, 16);
            cipher.Decrypt(envelope.Nonce, envelope.Ciphertext.AsSpan(0, plaintext.Length),
                envelope.Ciphertext.AsSpan(plaintext.Length), plaintext, associatedData);
            return AndroidProtectedEntryFormat.DecodeAuthenticated(envelope.Kind, plaintext, strictEncoding);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(associatedData);
        }
    }

    private static void WithSnapshot(string original, Action<AndroidReadOnlyPreferenceSnapshot> inspect)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"kp-entry-format-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "shared_prefs", "current.xml");
        Exception? primary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, original);
            inspect(AndroidReadOnlyPreferenceSnapshot.Read(directory, "current"));
            Assert.Equal(original, File.ReadAllText(path));
            Assert.False(File.Exists(path + ".bak"));
        }
        catch (Exception failure) { primary = failure; throw; }
        finally
        {
            try { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
            catch (Exception cleanup) when (primary is not null)
            { throw new AggregateException("Format observation and original fixture cleanup failed.", primary, cleanup); }
        }
    }
}
