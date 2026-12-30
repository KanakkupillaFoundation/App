using System.Text.Json;
using System.Xml;
using Kanakkupilla.Application.Interfaces.Platform;
using System.Xml.Linq;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>Reads the app's existing preference XML without invoking Android's mutating loader.</summary>
/// <remarks>
/// Context.GetSharedPreferences can create its directory and promote a .bak during a read.
/// The original Framework entry/ancestry and instance-ownership admission must precede this reader.
/// A backup is an unsettled original, never a recovery instruction for this discovery path.
/// </remarks>
internal sealed class AndroidReadOnlyPreferenceSnapshot
{
    private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _booleans = new(StringComparer.Ordinal);
    public int EntryCount => _strings.Count + _booleans.Count;
    public bool FilePresent { get; }

    private AndroidReadOnlyPreferenceSnapshot(bool filePresent = false) => FilePresent = filePresent;

    internal AndroidColdNotificationPreferences ReadColdNotificationState(string scheduledKey, string authorizationKey)
    {
        try
        {
            if (_strings.Keys.Concat(_booleans.Keys).Any(key => key != scheduledKey && key != authorizationKey))
                throw new InvalidDataException("Existing notification preferences contain an unsupported entry.");
            var scheduledPresent = _strings.ContainsKey(scheduledKey) || _booleans.ContainsKey(scheduledKey);
            var authorizationPresent = _strings.ContainsKey(authorizationKey) || _booleans.ContainsKey(authorizationKey);
            var json = GetString(scheduledKey);
            var authorizationRequested = GetBoolean(authorizationKey);
            var requests = ParseExistingNotificationSchedule(json, scheduledPresent);
            return new AndroidColdNotificationPreferences(FilePresent, scheduledPresent, authorizationPresent,
                authorizationRequested, requests.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw new ProtectedStorageUnavailableException(
                "Existing notification preferences could not be safely inspected. Keep their original files.", ex);
        }
    }

    // The same existing-value decoder serves normal and cold readers. It grants no native admission.
    internal static LocalNotificationRequest[] ParseExistingNotificationSchedule(string? json, bool scheduledPresent)
    {
        try
        {
            if (!scheduledPresent && json is not null)
                throw new InvalidDataException("The notification schedule changed during its existing-value read.");
            var requests = new List<LocalNotificationRequest>();
            if (scheduledPresent)
            {
                if (string.IsNullOrWhiteSpace(json))
                    throw new InvalidDataException("The existing notification schedule is empty or incomplete.");
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("The existing notification schedule is not an array.");
                var fields = new HashSet<string>(StringComparer.Ordinal)
                {
                    "Identifier", "LocalDeliveryTime", "DeliverAt", "Title", "Body", "Route", "AlertId", "RelatedEntityId",
                };
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("An existing notification request is incomplete.");
                    var names = item.EnumerateObject().Select(property => property.Name).ToArray();
                    if (names.Length != fields.Count || !fields.SetEquals(names))
                        throw new InvalidDataException("An existing notification request has unsupported or incomplete fields.");
                    var request = item.Deserialize<LocalNotificationRequest>();
                    if (request is null || string.IsNullOrWhiteSpace(request.Identifier)
                        || string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Body)
                        || string.IsNullOrWhiteSpace(request.Route) || request.AlertId == Guid.Empty
                        || request.LocalDeliveryTime == default || request.DeliverAt == default)
                        throw new InvalidDataException("An existing notification request is invalid.");
                    requests.Add(request);
                }
            }
            return requests.ToArray();
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw new ProtectedStorageUnavailableException(
                "Existing notification preferences could not be safely inspected. Keep their original files.", ex);
        }
    }

    public string? GetString(string key)
    {
        if (_booleans.ContainsKey(key))
            throw new InvalidDataException("An existing preference has an unexpected type.");
        return _strings.GetValueOrDefault(key);
    }

    public bool GetBoolean(string key)
    {
        if (_strings.ContainsKey(key))
            throw new InvalidDataException("An existing preference has an unexpected type.");
        return _booleans.GetValueOrDefault(key);
    }

    // Memory-only correspondence; this supplies no native file-kind, owner or writer admission.
    internal IReadOnlyDictionary<string, string> RequireStringEntries()
    {
        if (_booleans.Count != 0)
            throw new InvalidDataException("Existing encrypted legacy preferences contain a non-string entry.");
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(_strings);
    }

    internal bool HasSameEntries(AndroidReadOnlyPreferenceSnapshot other, string? removedStringKey = null,
        string? replacedStringKey = null, string? replacedStringValue = null, bool allowCreatedFile = false)
        => (FilePresent == other.FilePresent || (allowCreatedFile && !FilePresent && other.FilePresent))
            && HasSameValues(other._strings, other._booleans,
                removedStringKey, replacedStringKey, replacedStringValue);

    internal bool HasSameValues(IReadOnlyDictionary<string, string> strings, IReadOnlyDictionary<string, bool> booleans,
        string? removedStringKey = null, string? replacedStringKey = null, string? replacedStringValue = null)
    {
        var removed = removedStringKey is not null && _strings.ContainsKey(removedStringKey);
        var added = replacedStringKey is not null && !_strings.ContainsKey(replacedStringKey);
        return _strings.Count - (removed ? 1 : 0) + (added ? 1 : 0) == strings.Count
            && _booleans.Count == booleans.Count
            && (replacedStringKey is null || (strings.TryGetValue(replacedStringKey, out var replacement)
                && replacement == replacedStringValue))
            && _strings.All(entry => entry.Key == removedStringKey
                ? !strings.ContainsKey(entry.Key)
                : entry.Key == replacedStringKey || (strings.TryGetValue(entry.Key, out var value) && value == entry.Value))
            && _booleans.All(entry => booleans.TryGetValue(entry.Key, out var value) && value == entry.Value);
    }

    public static AndroidReadOnlyPreferenceSnapshot Read(string dataDirectory, string preferenceName)
    {
        var path = Path.Combine(dataDirectory, "shared_prefs", preferenceName + ".xml");
        try
        {
            RequireNoBackup(path + ".bak");
            var result = ReadCurrent(path);
            RequireNoBackup(path + ".bak");
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidDataException)
        {
            throw new ProtectedStorageUnavailableException(
                "Existing Android protected storage could not be safely inspected. Keep its original files.", ex);
        }
    }

    private static AndroidReadOnlyPreferenceSnapshot ReadCurrent(string path)
    {
        FileStream stream;
        try { stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new();
        }

        using (stream)
        {
            if (stream.Length > 1024 * 1024)
                throw new InvalidDataException("Protected preferences exceed the discovery bound.");
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 1024 * 1024,
            });
            var document = XDocument.Load(reader);
            var root = document.Root;
            if (root is null || root.Name != "map" || root.HasAttributes
                || root.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                throw new InvalidDataException("Protected preferences have an invalid document root.");

            var result = new AndroidReadOnlyPreferenceSnapshot(filePresent: true);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in root.Elements())
            {
                var name = (string?)entry.Attribute("name");
                if (string.IsNullOrWhiteSpace(name) || !names.Add(name) || entry.HasElements)
                    throw new InvalidDataException("Protected preferences contain an invalid or duplicate entry.");
                if (entry.Name == "string" && entry.Attributes().Count() == 1)
                    result._strings.Add(name, entry.Value);
                else if (entry.Name == "boolean" && entry.Attributes().Count() == 2
                    && entry.Attribute("value") is { } value
                    && (value.Value == "true" || value.Value == "false")
                    && string.IsNullOrWhiteSpace(entry.Value))
                    result._booleans.Add(name, value.Value == "true");
                else
                    throw new InvalidDataException("Protected preferences contain an unsupported or corrupt entry.");
            }
            return result;
        }
    }

    /// <summary>Describes existing bytes only; it is not a native inventory, baseline, or admission.</summary>
    internal sealed class AndroidColdNotificationPreferences
    {
        internal bool FilePresent { get; }
        internal bool ScheduledValuePresent { get; }
        internal bool AuthorizationValuePresent { get; }
        internal bool AuthorizationRequested { get; }
        internal IReadOnlyList<LocalNotificationRequest> ScheduledRequests { get; }

        internal AndroidColdNotificationPreferences(bool filePresent, bool scheduledValuePresent,
            bool authorizationValuePresent, bool authorizationRequested, LocalNotificationRequest[] requests)
        {
            FilePresent = filePresent;
            ScheduledValuePresent = scheduledValuePresent;
            AuthorizationValuePresent = authorizationValuePresent;
            AuthorizationRequested = authorizationRequested;
            ScheduledRequests = Array.AsReadOnly((LocalNotificationRequest[])requests.Clone());
        }

        public override string ToString()
            => $"AndroidColdNotificationPreferences {{ FilePresent = {FilePresent}, RequestCount = {ScheduledRequests.Count} }}";
    }

    private static void RequireNoBackup(string path)
    {
        try
        {
            using var backup = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            throw new InvalidDataException("A protected preference backup requires separate recovery admission.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // True absence alone permits examination of the current original.
        }
    }
}

/// <summary>
/// Ensures a broadcast PendingResult finishes at most once in finally while preserving the
/// first primary failure and any ordered cleanup failure.
/// </summary>
internal sealed class AndroidBroadcastPendingResultGuard : IDisposable
{
    private readonly Action _finishOnce;
    private int _runEntered;
    private int _finishInvoked;
    private int _disposed;

    internal AndroidBroadcastPendingResultGuard(Action finishOnce)
    {
        ArgumentNullException.ThrowIfNull(finishOnce);
        _finishOnce = finishOnce;
    }

    internal bool RunEntered => Volatile.Read(ref _runEntered) != 0;
    internal bool RunCompleted { get; private set; }
    internal bool FinishInvoked => Volatile.Read(ref _finishInvoked) != 0;
    internal bool FinishCompleted { get; private set; }
    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    internal void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _runEntered, 1) != 0)
            throw new InvalidOperationException("Broadcast pending-result execution can only enter once.");
        if (Volatile.Read(ref _finishInvoked) != 0)
            throw new InvalidOperationException("Broadcast pending-result completion was already entered.");

        Exception? primary = null;
        try
        {
            action();
            RunCompleted = true;
        }
        catch (Exception failure)
        {
            primary = failure;
            throw;
        }
        finally
        {
            FinishCore(primary);
        }
    }

    internal void FinishOnce() => FinishCore(primary: null);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        FinishCore(primary: null);
    }

    private void FinishCore(Exception? primary)
    {
        if (Interlocked.Exchange(ref _finishInvoked, 1) != 0)
            return;

        try
        {
            _finishOnce();
            FinishCompleted = true;
        }
        catch (Exception finishFailure)
        {
            if (primary is not null)
            {
                if (finishFailure is AggregateException aggregate && aggregate.InnerExceptions.Count > 0)
                {
                    var ordered = new List<Exception>(1 + aggregate.InnerExceptions.Count) { primary };
                    ordered.AddRange(aggregate.InnerExceptions);
                    throw new AggregateException(
                        "Broadcast processing and pending-result completion failed.",
                        ordered);
                }

                throw new AggregateException(
                    "Broadcast processing and pending-result completion failed.",
                    primary,
                    finishFailure);
            }

            throw;
        }
    }
}
