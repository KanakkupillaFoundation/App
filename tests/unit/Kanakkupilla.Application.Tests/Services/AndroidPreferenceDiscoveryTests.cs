using System.Text.Json;
using System.Xml.Linq;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Platform.Android.Services;

namespace Kanakkupilla.Application.Tests.Services;

// Links the original portable reader source; this does not emulate native Keystore admission.
public sealed class AndroidPreferenceDiscoveryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"kp-discovery-{Guid.NewGuid():N}");
    private string PreferencesDirectory => Path.Combine(_directory, "shared_prefs");
    private string CurrentPath => Path.Combine(PreferencesDirectory, "current.xml");

    public AndroidPreferenceDiscoveryTests() => Directory.CreateDirectory(_directory);
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(" ", true)]
    [InlineData("broken JSON", true)]
    [InlineData("null", true)]
    [InlineData("{}", true)]
    [InlineData("[null]", true)]
    [InlineData("[{}]", true)]
    [InlineData("[]", false)]
    public void SharedScheduleDecoder_RefusesUncertainOrChangedExistingValues(string? json, bool present)
    {
        var failure = Assert.Throws<ProtectedStorageUnavailableException>(
            () => AndroidReadOnlyPreferenceSnapshot.ParseExistingNotificationSchedule(json, present));

        Assert.NotNull(failure.InnerException);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    [InlineData("wrong-date")]
    [InlineData("empty-alert")]
    public void SharedScheduleDecoder_RejectsUnsupportedRequestRepresentation(string change)
    {
        var request = new LocalNotificationRequest("alert-due:original", new DateTime(2026, 10, 14, 9, 0, 0),
            new DateTimeOffset(2026, 10, 14, 9, 0, 0, TimeSpan.Zero), "Private title", "Private body", "alerts", Guid.NewGuid(), null);
        var original = JsonSerializer.Serialize(request);
        using var document = JsonDocument.Parse(original);
        var properties = document.RootElement.EnumerateObject().ToDictionary(
            property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal);
        string changed;
        if (change == "duplicate")
            changed = original[..^1] + ",\"Title\":\"Conflicting private title\"}";
        else
        {
            if (change == "unknown") properties["FutureField"] = JsonSerializer.SerializeToElement(true);
            else if (change == "missing") properties.Remove("Title");
            else if (change == "wrong-date") properties["LocalDeliveryTime"] = JsonSerializer.SerializeToElement("not a date");
            else properties["AlertId"] = JsonSerializer.SerializeToElement(Guid.Empty);
            changed = JsonSerializer.Serialize(properties);
        }

        Assert.Throws<ProtectedStorageUnavailableException>(
            () => AndroidReadOnlyPreferenceSnapshot.ParseExistingNotificationSchedule("[" + changed + "]", true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedScheduleDecoder_DistinguishesTrueAbsenceAndExplicitEmptySchedule(bool present)
    {
        Assert.Empty(AndroidReadOnlyPreferenceSnapshot.ParseExistingNotificationSchedule(present ? "[]" : null, present));
    }

    [Fact]
    public void SharedScheduleDecoder_AndColdReaderRetainExactValidRequestsAndOriginalXml()
    {
        Directory.CreateDirectory(PreferencesDirectory);
        var first = new LocalNotificationRequest("alert-due:first", new DateTime(2026, 10, 14, 9, 0, 0),
            new DateTimeOffset(2026, 10, 14, 9, 0, 0, TimeSpan.Zero), "First title", "First body", "alerts", Guid.NewGuid(), null);
        var second = first with { Identifier = "alert-due:second", Title = "Second title", Body = "Second body", AlertId = Guid.NewGuid() };
        var requests = new[] { first, second };
        var json = JsonSerializer.Serialize(requests);
        var xml = NotificationXml(json, authorization: false);
        File.WriteAllText(CurrentPath, xml);
        var before = File.GetLastWriteTimeUtc(CurrentPath);

        var normal = AndroidReadOnlyPreferenceSnapshot.ParseExistingNotificationSchedule(json, true);
        var cold = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
            .ReadColdNotificationState("scheduled_requests", "authorization_requested");

        Assert.Equal(requests, normal);
        Assert.Equal(requests, cold.ScheduledRequests);
        Assert.False(cold.AuthorizationRequested);
        Assert.Equal(xml, File.ReadAllText(CurrentPath));
        Assert.Equal(before, File.GetLastWriteTimeUtc(CurrentPath));
        Assert.False(File.Exists(CurrentPath + ".bak"));
    }

    [Fact]
    public void Absent_preferences_do_not_create_the_preference_directory()
    {
        var result = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current");

        Assert.Equal(0, result.EntryCount);
        Assert.False(Directory.Exists(PreferencesDirectory));
    }

    [Fact]
    public void ColdNotificationInspection_DistinguishesAbsentFileEmptyFileAndAbsentValues()
    {
        var absent = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
            .ReadColdNotificationState("scheduled_requests", "authorization_requested");
        Assert.False(absent.FilePresent);
        Assert.False(absent.ScheduledValuePresent);
        Assert.False(absent.AuthorizationValuePresent);
        Assert.False(Directory.Exists(PreferencesDirectory));

        Directory.CreateDirectory(PreferencesDirectory);
        File.WriteAllText(CurrentPath, "<map />");
        var empty = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
            .ReadColdNotificationState("scheduled_requests", "authorization_requested");
        Assert.True(empty.FilePresent);
        Assert.False(empty.ScheduledValuePresent);
        Assert.False(empty.AuthorizationValuePresent);
        Assert.Empty(empty.ScheduledRequests);
        Assert.Equal("<map />", File.ReadAllText(CurrentPath));
    }

    [Fact]
    public void ColdNotificationInspection_PreservesValidScheduleAndFalseAuthorizationPresence()
    {
        Directory.CreateDirectory(PreferencesDirectory);
        var request = new LocalNotificationRequest("alert-due:original", new DateTime(2026, 10, 13, 9, 0, 0),
            new DateTimeOffset(2026, 10, 13, 9, 0, 0, TimeSpan.Zero), "Private title", "Private body", "alerts", Guid.NewGuid(), null);
        var original = NotificationXml(JsonSerializer.Serialize(new[] { request }), authorization: false);
        File.WriteAllText(CurrentPath, original);
        var before = File.GetLastWriteTimeUtc(CurrentPath);

        var observation = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
            .ReadColdNotificationState("scheduled_requests", "authorization_requested");

        Assert.True(observation.FilePresent);
        Assert.True(observation.ScheduledValuePresent);
        Assert.True(observation.AuthorizationValuePresent);
        Assert.False(observation.AuthorizationRequested);
        Assert.Equal(request, Assert.Single(observation.ScheduledRequests));
        Assert.DoesNotContain(request.Title, observation.ToString());
        Assert.DoesNotContain(request.Body, observation.ToString());
        Assert.Equal(original, File.ReadAllText(CurrentPath));
        Assert.Equal(before, File.GetLastWriteTimeUtc(CurrentPath));
        Assert.False(File.Exists(CurrentPath + ".bak"));
    }

    [Theory]
    [InlineData("broken JSON")]
    [InlineData(" ")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    public void ColdNotificationInspection_RefusesUncertainScheduleWithoutRemovingOriginal(string json)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        var original = NotificationXml(json, authorization: true);
        File.WriteAllText(CurrentPath, original);

        Assert.Throws<ProtectedStorageUnavailableException>(() => AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
            .ReadColdNotificationState("scheduled_requests", "authorization_requested"));

        Assert.Equal(original, File.ReadAllText(CurrentPath));
        Assert.False(File.Exists(CurrentPath + ".bak"));
    }

    [Theory]
    [InlineData("<map><boolean name=\"scheduled_requests\" value=\"false\" /></map>")]
    [InlineData("<map><string name=\"authorization_requested\">true</string></map>")]
    [InlineData("<map><string name=\"future_state\">unknown</string></map>")]
    public void ColdNotificationInspection_RefusesWrongTypesOrUnknownStateWithoutMutation(string original)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        File.WriteAllText(CurrentPath, original);

        Assert.Throws<ProtectedStorageUnavailableException>(() => AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
            .ReadColdNotificationState("scheduled_requests", "authorization_requested"));

        Assert.Equal(original, File.ReadAllText(CurrentPath));
    }

    [Fact]
    public void ColdNotificationInspection_RefusesPendingBackupFileWithoutPromotingOrModifyingOriginals()
    {
        Directory.CreateDirectory(PreferencesDirectory);
        var request = new LocalNotificationRequest("alert-due:backup", new DateTime(2026, 10, 15, 9, 0, 0),
            new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero), "Title", "Body", "alerts", Guid.NewGuid(), null);
        var currentXml = NotificationXml(JsonSerializer.Serialize(new[] { request }), authorization: true);
        const string backupXml = "<map />";
        File.WriteAllText(CurrentPath, currentXml);
        File.WriteAllText(CurrentPath + ".bak", backupXml);
        var currentBefore = File.GetLastWriteTimeUtc(CurrentPath);
        var backupBefore = File.GetLastWriteTimeUtc(CurrentPath + ".bak");

        var failure = Assert.Throws<ProtectedStorageUnavailableException>(() =>
            AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
                .ReadColdNotificationState("scheduled_requests", "authorization_requested"));

        Assert.IsType<InvalidDataException>(failure.InnerException);
        Assert.Equal(currentXml, File.ReadAllText(CurrentPath));
        Assert.Equal(backupXml, File.ReadAllText(CurrentPath + ".bak"));
        Assert.Equal(currentBefore, File.GetLastWriteTimeUtc(CurrentPath));
        Assert.Equal(backupBefore, File.GetLastWriteTimeUtc(CurrentPath + ".bak"));
    }

    [Theory]
    [InlineData("<map><string name=\"scheduled_requests\">[{\"Identifier\":\"incomplete\"</string></map>")]
    [InlineData("<map><string name=\"scheduled_requests\">[]</string")]
    public void ColdNotificationInspection_RefusesTruncatedJsonOrXmlWithoutMutation(string original)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        File.WriteAllText(CurrentPath, original);
        var before = File.GetLastWriteTimeUtc(CurrentPath);

        Assert.Throws<ProtectedStorageUnavailableException>(() =>
            AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current")
                .ReadColdNotificationState("scheduled_requests", "authorization_requested"));

        Assert.Equal(original, File.ReadAllText(CurrentPath));
        Assert.Equal(before, File.GetLastWriteTimeUtc(CurrentPath));
        Assert.False(File.Exists(CurrentPath + ".bak"));
    }

    [Fact]
    public void PendingResultGuard_ExecutesAndFinishesExactlyOnceEvenAfterRepeatedDisposeOrFinishOnce()
    {
        var finishCalls = 0;
        var executed = false;
        var guard = new AndroidBroadcastPendingResultGuard(() => finishCalls++);

        Assert.False(guard.RunEntered);
        Assert.False(guard.RunCompleted);
        Assert.False(guard.FinishInvoked);
        Assert.False(guard.FinishCompleted);
        Assert.False(guard.IsDisposed);

        guard.Run(() =>
        {
            Assert.True(guard.RunEntered);
            Assert.False(guard.RunCompleted);
            Assert.False(guard.FinishInvoked);
            executed = true;
        });

        Assert.True(executed);
        Assert.True(guard.RunCompleted);
        Assert.True(guard.FinishInvoked);
        Assert.True(guard.FinishCompleted);
        Assert.Equal(1, finishCalls);

        guard.FinishOnce();
        guard.Dispose();
        guard.Dispose();

        Assert.True(guard.IsDisposed);
        Assert.Equal(1, finishCalls);
    }

    [Fact]
    public void PendingResultGuard_DisposeWithoutRunFinishesOnceIdempotentlyAndRejectsSubsequentRun()
    {
        var finishCalls = 0;
        var guard = new AndroidBroadcastPendingResultGuard(() => finishCalls++);

        guard.Dispose();
        guard.FinishOnce();
        guard.Dispose();

        Assert.Equal(1, finishCalls);
        Assert.False(guard.RunEntered);
        Assert.False(guard.RunCompleted);
        Assert.True(guard.FinishInvoked);
        Assert.True(guard.FinishCompleted);
        Assert.True(guard.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => guard.Run(() => { }));
        Assert.Equal(1, finishCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PendingResultGuard_PreservesPrimaryOrCancellationExceptionAndFinishesOnce(bool canceled)
    {
        var finishCalls = 0;
        Exception primary = canceled
            ? new OperationCanceledException("Broadcast canceled.")
            : new InvalidDataException("Primary broadcast failure.");
        using var guard = new AndroidBroadcastPendingResultGuard(() => finishCalls++);

        Exception thrown = canceled
            ? Assert.Throws<OperationCanceledException>(() => guard.Run(() => throw primary))
            : Assert.Throws<InvalidDataException>(() => guard.Run(() => throw primary));

        Assert.Same(primary, thrown);
        Assert.True(guard.RunEntered);
        Assert.False(guard.RunCompleted);
        Assert.True(guard.FinishInvoked);
        Assert.True(guard.FinishCompleted);
        Assert.Equal(1, finishCalls);

        guard.FinishOnce();
        guard.Dispose();
        Assert.Equal(1, finishCalls);
    }

    [Fact]
    public void PendingResultGuard_PreservesPrimaryFirstWhenFinishAlsoThrows()
    {
        var finishCalls = 0;
        var primary = new InvalidOperationException("Primary reschedule failure.");
        var finishFailure = new ObjectDisposedException("PendingResult already closed.");
        using var guard = new AndroidBroadcastPendingResultGuard(() =>
        {
            finishCalls++;
            throw finishFailure;
        });

        var aggregate = Assert.Throws<AggregateException>(() => guard.Run(() => throw primary));

        Assert.Equal(1, finishCalls);
        Assert.False(guard.RunCompleted);
        Assert.True(guard.FinishInvoked);
        Assert.False(guard.FinishCompleted);
        Assert.Equal(new Exception[] { primary, finishFailure }, aggregate.InnerExceptions);

        guard.FinishOnce();
        guard.Dispose();
        Assert.Equal(1, finishCalls);
    }

    [Fact]
    public void PendingResultGuard_BodySucceedsAndFinishThrows_PropagatesFinishFailureOnce()
    {
        var finishCalls = 0;
        var finishFailure = new InvalidOperationException("PendingResult.Finish failed.");
        using var guard = new AndroidBroadcastPendingResultGuard(() =>
        {
            finishCalls++;
            throw finishFailure;
        });

        var thrown = Assert.Throws<InvalidOperationException>(() => guard.Run(() => { }));

        Assert.Same(finishFailure, thrown);
        Assert.True(guard.RunCompleted);
        Assert.True(guard.FinishInvoked);
        Assert.False(guard.FinishCompleted);
        Assert.Equal(1, finishCalls);

        guard.Dispose();
        Assert.Equal(1, finishCalls);
    }

    [Fact]
    public void PendingResultGuard_RejectsReEntrantOrSecondRunWithoutDoubleFinish()
    {
        var finishCalls = 0;
        using var guard = new AndroidBroadcastPendingResultGuard(() => finishCalls++);

        var reentrantThrown = Assert.Throws<InvalidOperationException>(() =>
            guard.Run(() => guard.Run(() => { })));

        Assert.Contains("only enter once", reentrantThrown.Message, StringComparison.Ordinal);
        Assert.Equal(1, finishCalls);
        Assert.Throws<InvalidOperationException>(() => guard.Run(() => { }));
        Assert.Equal(1, finishCalls);
    }

    private static string NotificationXml(string json, bool authorization)
        => new XElement("map", new XElement("string", new XAttribute("name", "scheduled_requests"), json),
            new XElement("boolean", new XAttribute("name", "authorization_requested"),
                new XAttribute("value", authorization ? "true" : "false"))).ToString(SaveOptions.DisableFormatting);

    [Fact]
    public void Existing_XML_is_read_without_rewriting_it_or_promoting_a_backup()
    {
        Directory.CreateDirectory(PreferencesDirectory);
        const string original = "<map><string name=\"key\">ciphertext</string><boolean name=\"marker\" value=\"true\" /></map>";
        File.WriteAllText(CurrentPath, original);
        var before = File.GetLastWriteTimeUtc(CurrentPath);

        var result = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current");

        Assert.Equal("ciphertext", result.GetString("key"));
        Assert.Equal(2, result.EntryCount);
        Assert.Equal(original, File.ReadAllText(CurrentPath));
        Assert.Equal(before, File.GetLastWriteTimeUtc(CurrentPath));
        Assert.False(File.Exists(CurrentPath + ".bak"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pending_backup_refuses_without_promoting_or_removing_either_original(bool currentPresent)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        if (currentPresent) File.WriteAllText(CurrentPath, "current-original");
        File.WriteAllText(CurrentPath + ".bak", "backup-original");

        Assert.Throws<ProtectedStorageUnavailableException>(
            () => AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current"));

        Assert.Equal("backup-original", File.ReadAllText(CurrentPath + ".bak"));
        Assert.Equal(currentPresent, File.Exists(CurrentPath));
        if (currentPresent) Assert.Equal("current-original", File.ReadAllText(CurrentPath));
    }

    [Theory]
    [InlineData("not XML")]
    [InlineData("<map><string name=\"key\">a</string><string name=\"key\">b</string></map>")]
    [InlineData("<map><int name=\"key\" value=\"1\" /></map>")]
    [InlineData("<!DOCTYPE map [<!ENTITY key 'value'>]><map><string name=\"key\">&key;</string></map>")]
    public void Corrupt_duplicate_unsupported_or_DTD_input_is_not_treated_as_absent(string original)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        File.WriteAllText(CurrentPath, original);

        Assert.Throws<ProtectedStorageUnavailableException>(
            () => AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current"));
        Assert.Equal(original, File.ReadAllText(CurrentPath));
    }

    [Fact]
    public void A_wrong_type_for_the_requested_key_is_not_treated_as_absent()
    {
        Directory.CreateDirectory(PreferencesDirectory);
        File.WriteAllText(CurrentPath, "<map><boolean name=\"key\" value=\"false\" /></map>");
        var result = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current");

        Assert.Throws<InvalidDataException>(() => result.GetString("key"));
    }

    [Fact]
    public void A_string_migration_marker_is_not_treated_as_a_boolean_absence_authority()
    {
        Directory.CreateDirectory(PreferencesDirectory);
        File.WriteAllText(CurrentPath, "<map><string name=\"marker\">true</string></map>");
        var result = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "current");

        Assert.Throws<InvalidDataException>(() => result.GetBoolean("marker"));
    }

    [Theory]
    [InlineData("reordered", true)]
    [InlineData("unrelated-value", false)]
    [InlineData("false-marker-changed", false)]
    [InlineData("false-marker-missing", false)]
    [InlineData("extra-string", false)]
    [InlineData("missing-string", false)]
    [InlineData("extra-boolean", false)]
    [InlineData("string-became-boolean", false)]
    public void Complete_map_comparison_preserves_unrelated_values_types_and_false_marker_presence(
        string change, bool expectedMatch)
    {
        var strings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["target"] = "original envelope",
            ["unrelated"] = "unchanged opaque value",
        };
        var booleans = new Dictionary<string, bool>(StringComparer.Ordinal) { ["legacy_marker"] = false };
        var original = ReadComparisonSnapshot("before", strings, booleans);
        var changedStrings = new Dictionary<string, string>(strings, StringComparer.Ordinal);
        var changedBooleans = new Dictionary<string, bool>(booleans, StringComparer.Ordinal);
        switch (change)
        {
            case "reordered": break;
            case "unrelated-value": changedStrings["unrelated"] = "tampered"; break;
            case "false-marker-changed": changedBooleans["legacy_marker"] = true; break;
            case "false-marker-missing": changedBooleans.Remove("legacy_marker"); break;
            case "extra-string": changedStrings["unexpected"] = "extra"; break;
            case "missing-string": changedStrings.Remove("unrelated"); break;
            case "extra-boolean": changedBooleans["unexpected"] = false; break;
            case "string-became-boolean":
                changedStrings.Remove("unrelated");
                changedBooleans["unrelated"] = false;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(change));
        }
        var current = ReadComparisonSnapshot("after", changedStrings.Reverse(), changedBooleans.Reverse());

        Assert.Equal(expectedMatch, original.HasSameEntries(current));
        Assert.Equal(expectedMatch, original.HasSameValues(changedStrings, changedBooleans));
        AssertComparisonOriginalsUnchanged();
    }

    [Theory]
    [InlineData(true, "replacement envelope")]
    [InlineData(false, "replacement envelope")]
    [InlineData(true, "")]
    [InlineData(false, "")]
    public void One_string_replacement_or_addition_requires_its_exact_value_and_the_whole_other_map(
        bool targetExisted, string replacement)
    {
        var strings = new Dictionary<string, string>(StringComparer.Ordinal) { ["unrelated"] = "preserved" };
        if (targetExisted) strings["target"] = "original envelope";
        var booleans = new Dictionary<string, bool>(StringComparer.Ordinal) { ["legacy_marker"] = false };
        var original = ReadComparisonSnapshot("before", strings, booleans);
        var written = new Dictionary<string, string>(strings, StringComparer.Ordinal) { ["target"] = replacement };
        var current = ReadComparisonSnapshot("written", written, booleans);

        Assert.True(original.HasSameEntries(current, replacedStringKey: "target", replacedStringValue: replacement));
        Assert.True(original.HasSameValues(written, booleans, replacedStringKey: "target", replacedStringValue: replacement));
        Assert.False(original.HasSameEntries(current, replacedStringKey: "target", replacedStringValue: null));
        Assert.False(original.HasSameValues(written, booleans, replacedStringKey: "target", replacedStringValue: replacement + "different"));

        var extra = new Dictionary<string, string>(written, StringComparer.Ordinal) { ["unexpected"] = "extra" };
        var extraSnapshot = ReadComparisonSnapshot("extra", extra, booleans);
        Assert.False(original.HasSameEntries(extraSnapshot, replacedStringKey: "target", replacedStringValue: replacement));
        Assert.False(original.HasSameValues(extra, booleans, replacedStringKey: "target", replacedStringValue: replacement));
        var changed = new Dictionary<string, string>(written, StringComparer.Ordinal) { ["unrelated"] = "tampered" };
        var changedSnapshot = ReadComparisonSnapshot("changed", changed, booleans);
        Assert.False(original.HasSameEntries(changedSnapshot, replacedStringKey: "target", replacedStringValue: replacement));
        Assert.False(original.HasSameValues(changed, booleans, replacedStringKey: "target", replacedStringValue: replacement));
        var changedBooleans = new Dictionary<string, bool>(booleans, StringComparer.Ordinal) { ["legacy_marker"] = true };
        var changedMarker = ReadComparisonSnapshot("changed-marker", written, changedBooleans);
        Assert.False(original.HasSameEntries(changedMarker, replacedStringKey: "target", replacedStringValue: replacement));
        Assert.False(original.HasSameValues(written, changedBooleans, replacedStringKey: "target", replacedStringValue: replacement));
        AssertComparisonOriginalsUnchanged();
    }

    [Fact]
    public void Exact_selected_legacy_name_removal_preserves_both_keysets_and_every_other_string()
    {
        const string selected = "opaque-encrypted-name";
        const string keyKeyset = "__androidx_security_crypto_encrypted_prefs_key_keyset__";
        const string valueKeyset = "__androidx_security_crypto_encrypted_prefs_value_keyset__";
        // These are opaque map operands, not authenticated Tink keysets or native evidence.
        var strings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [selected] = "opaque encrypted value",
            [keyKeyset] = "opaque key keyset",
            [valueKeyset] = "opaque value keyset",
            ["unrelated"] = "preserved",
        };
        var booleans = new Dictionary<string, bool>(StringComparer.Ordinal);
        var original = ReadComparisonSnapshot("before", strings, booleans);
        var removed = new Dictionary<string, string>(strings, StringComparer.Ordinal);
        removed.Remove(selected);
        var current = ReadComparisonSnapshot("removed", removed, booleans);

        Assert.True(original.HasSameEntries(current, removedStringKey: selected));
        Assert.True(original.HasSameValues(removed, booleans, removedStringKey: selected));
        Assert.False(original.HasSameEntries(current));
        Assert.False(original.HasSameEntries(current, removedStringKey: "unrelated"));
        Assert.False(original.HasSameValues(removed, booleans, removedStringKey: "unrelated"));
        var changedKeyset = new Dictionary<string, string>(removed, StringComparer.Ordinal) { [valueKeyset] = "tampered" };
        var changed = ReadComparisonSnapshot("changed-keyset", changedKeyset, booleans);
        Assert.False(original.HasSameEntries(changed, removedStringKey: selected));
        Assert.False(original.HasSameValues(changedKeyset, booleans, removedStringKey: selected));
        AssertComparisonOriginalsUnchanged();
    }

    [Fact]
    public void File_creation_permission_is_directional_and_preserves_empty_string_presence()
    {
        var absent = AndroidReadOnlyPreferenceSnapshot.Read(_directory, "missing");
        Assert.False(absent.FilePresent);
        Assert.False(Directory.Exists(PreferencesDirectory));
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        var booleans = new Dictionary<string, bool>(StringComparer.Ordinal);
        var empty = ReadComparisonSnapshot("empty", strings, booleans);

        Assert.False(absent.HasSameEntries(empty));
        Assert.True(absent.HasSameEntries(empty, allowCreatedFile: true));
        Assert.False(empty.HasSameEntries(absent, allowCreatedFile: true));
        Assert.True(absent.HasSameValues(strings, booleans)); // Cache maps alone do not prove file presence.
        strings["target"] = "";
        var created = ReadComparisonSnapshot("created", strings, booleans);
        Assert.Equal("", created.GetString("target"));
        Assert.Null(created.GetString("missing"));
        Assert.False(absent.HasSameEntries(created, replacedStringKey: "target", replacedStringValue: ""));
        Assert.True(absent.HasSameEntries(created, replacedStringKey: "target", replacedStringValue: "", allowCreatedFile: true));
        Assert.True(absent.HasSameValues(strings, booleans, replacedStringKey: "target", replacedStringValue: ""));
        Assert.False(absent.HasSameEntries(created, replacedStringKey: "target", replacedStringValue: null, allowCreatedFile: true));
        strings["unexpected"] = "extra";
        var extra = ReadComparisonSnapshot("extra", strings, booleans);
        Assert.False(absent.HasSameEntries(extra, replacedStringKey: "target", replacedStringValue: "", allowCreatedFile: true));
        Assert.False(absent.HasSameValues(strings, booleans, replacedStringKey: "target", replacedStringValue: ""));
        AssertComparisonOriginalsUnchanged();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_string_view_rejects_a_boolean_even_when_its_value_is_false(bool marker)
    {
        var snapshot = ReadComparisonSnapshot("legacy", new Dictionary<string, string>(),
            new Dictionary<string, bool> { ["legacy_marker"] = marker });

        Assert.Throws<InvalidDataException>(() => snapshot.RequireStringEntries());
        AssertComparisonOriginalsUnchanged();
    }

    [Fact]
    public void Legacy_string_view_retains_empty_and_null_sentinel_entries_as_present_strings()
    {
        var snapshot = ReadComparisonSnapshot("legacy", new Dictionary<string, string>
        {
            ["empty"] = "",
            ["null-sentinel"] = "__NULL__",
        }, new Dictionary<string, bool>());

        var entries = snapshot.RequireStringEntries();
        Assert.Equal(2, entries.Count);
        Assert.True(entries.ContainsKey("empty"));
        Assert.Equal("", entries["empty"]);
        Assert.Equal("__NULL__", entries["null-sentinel"]);
        Assert.Null(snapshot.GetString("absent"));
        AssertComparisonOriginalsUnchanged();
    }

    private readonly List<(string Path, byte[] Bytes, DateTime Modified)> _comparisonOriginals = [];

    private AndroidReadOnlyPreferenceSnapshot ReadComparisonSnapshot(string name,
        IEnumerable<KeyValuePair<string, string>> strings, IEnumerable<KeyValuePair<string, bool>> booleans)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        var path = Path.Combine(PreferencesDirectory, name + ".xml");
        var xml = new XElement("map",
            strings.Select(entry => new XElement("string", new XAttribute("name", entry.Key), entry.Value)),
            booleans.Select(entry => new XElement("boolean", new XAttribute("name", entry.Key),
                new XAttribute("value", entry.Value ? "true" : "false")))).ToString(SaveOptions.DisableFormatting);
        File.WriteAllText(path, xml);
        var originalBytes = File.ReadAllBytes(path);
        _comparisonOriginals.Add((path, originalBytes, File.GetLastWriteTimeUtc(path)));
        return AndroidReadOnlyPreferenceSnapshot.Read(_directory, name);
    }

    private void AssertComparisonOriginalsUnchanged()
    {
        foreach (var original in _comparisonOriginals)
        {
            Assert.Equal(original.Bytes, File.ReadAllBytes(original.Path));
            Assert.Equal(original.Modified, File.GetLastWriteTimeUtc(original.Path));
            Assert.False(File.Exists(original.Path + ".bak"));
        }
    }
}
