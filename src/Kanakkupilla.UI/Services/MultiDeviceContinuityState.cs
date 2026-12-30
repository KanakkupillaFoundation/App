using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Innvt.Framework.Core.Layout;

namespace Kanakkupilla.UI.Services;

public sealed class MultiDeviceContinuityState
{
    private const int MaxSerializedJsonLength = 8192;
    private const string SchemaVersionProperty = "schemaVersion";
    private const string AppIdProperty = "appId";
    private const string RouteKeyProperty = "routeKey";
    private const string SelectionIdProperty = "selectionId";
    private const string CursorAnchorProperty = "cursorAnchor";
    private const string SourceFormFactorProperty = "sourceFormFactor";
    private const string CapturedAtUtcProperty = "capturedAtUtc";

    private readonly object _gate = new();
    private ViewportGeometry? _currentViewport;
    private DeviceContinuityEnvelope? _currentEnvelope;

    public static MultiDeviceContinuityState Shared { get; } = new();

    public event Action<ViewportGeometry>? ViewportChanged;

    public ViewportGeometry? CurrentViewport
    {
        get
        {
            lock (_gate)
                return _currentViewport;
        }
    }

    public DeviceContinuityEnvelope? CurrentEnvelope
    {
        get
        {
            lock (_gate)
                return _currentEnvelope;
        }
    }

    public bool TryUpdateViewport(ViewportGeometry viewport)
    {
        if (!viewport.IsValid)
            return false;

        lock (_gate)
        {
            _currentViewport = viewport;
        }

        ViewportChanged?.Invoke(viewport);
        return true;
    }

    public bool TryCaptureEnvelope(
        string routeKey,
        DateTimeOffset capturedAtUtc,
        [NotNullWhen(true)] out DeviceContinuityEnvelope? envelope,
        string? selectionId = null,
        string? cursorAnchor = null)
    {
        lock (_gate)
        {
            if (_currentViewport is not { } viewport || !viewport.IsValid)
            {
                envelope = null;
                return false;
            }

            var formFactor = AdaptiveLayoutPolicy.ClassifyFormFactor(viewport);
            var candidate = AdaptiveLayoutPolicy.CreateContinuityEnvelope(
                routeKey,
                formFactor,
                capturedAtUtc,
                selectionId,
                cursorAnchor);

            if (candidate.Validate() != DeviceContinuityValidationStatus.Valid)
            {
                envelope = null;
                return false;
            }

            _currentEnvelope = candidate;
            envelope = candidate;
            return true;
        }
    }

    public static string Serialize(DeviceContinuityEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var status = envelope.Validate();
        if (status != DeviceContinuityValidationStatus.Valid)
            throw new ArgumentException($"Continuity envelope is invalid: {status}.", nameof(envelope));

        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(SchemaVersionProperty, envelope.SchemaVersion);
            writer.WriteString(AppIdProperty, envelope.AppId);
            writer.WriteString(RouteKeyProperty, envelope.RouteKey);

            if (envelope.SelectionId is not null)
                writer.WriteString(SelectionIdProperty, envelope.SelectionId);
            else
                writer.WriteNull(SelectionIdProperty);

            if (envelope.CursorAnchor is not null)
                writer.WriteString(CursorAnchorProperty, envelope.CursorAnchor);
            else
                writer.WriteNull(CursorAnchorProperty);

            writer.WriteString(SourceFormFactorProperty, FormatFormFactor(envelope.SourceFormFactor));
            writer.WriteString(
                CapturedAtUtcProperty,
                envelope.CapturedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static bool TryDeserialize(string? json, [NotNullWhen(true)] out DeviceContinuityEnvelope? envelope)
    {
        envelope = null;
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxSerializedJsonLength)
            return false;

        try
        {
            using var document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                    MaxDepth = 4,
                });

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            var hasSchemaVersion = false;
            var hasAppId = false;
            var hasRouteKey = false;
            var hasSelectionId = false;
            var hasCursorAnchor = false;
            var hasFormFactor = false;
            var hasCapturedAtUtc = false;

            string? schemaVersion = null;
            string? appId = null;
            string? routeKey = null;
            string? selectionId = null;
            string? cursorAnchor = null;
            var formFactor = default(DeviceFormFactorClass);
            var capturedAtUtc = default(DateTimeOffset);

            foreach (var property in document.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case SchemaVersionProperty:
                        if (hasSchemaVersion || property.Value.ValueKind != JsonValueKind.String)
                            return false;
                        hasSchemaVersion = true;
                        schemaVersion = property.Value.GetString();
                        break;

                    case AppIdProperty:
                        if (hasAppId || property.Value.ValueKind != JsonValueKind.String)
                            return false;
                        hasAppId = true;
                        appId = property.Value.GetString();
                        break;

                    case RouteKeyProperty:
                        if (hasRouteKey || property.Value.ValueKind != JsonValueKind.String)
                            return false;
                        hasRouteKey = true;
                        routeKey = property.Value.GetString();
                        break;

                    case SelectionIdProperty:
                        if (hasSelectionId)
                            return false;
                        hasSelectionId = true;
                        if (property.Value.ValueKind == JsonValueKind.Null)
                            selectionId = null;
                        else if (property.Value.ValueKind == JsonValueKind.String)
                            selectionId = property.Value.GetString();
                        else
                            return false;
                        break;

                    case CursorAnchorProperty:
                        if (hasCursorAnchor)
                            return false;
                        hasCursorAnchor = true;
                        if (property.Value.ValueKind == JsonValueKind.Null)
                            cursorAnchor = null;
                        else if (property.Value.ValueKind == JsonValueKind.String)
                            cursorAnchor = property.Value.GetString();
                        else
                            return false;
                        break;

                    case SourceFormFactorProperty:
                        if (hasFormFactor || property.Value.ValueKind != JsonValueKind.String)
                            return false;
                        hasFormFactor = true;
                        if (!TryParseFormFactor(property.Value.GetString(), out formFactor))
                            return false;
                        break;

                    case CapturedAtUtcProperty:
                        if (hasCapturedAtUtc || property.Value.ValueKind != JsonValueKind.String)
                            return false;
                        hasCapturedAtUtc = true;
                        if (!TryParseUtcTimestamp(property.Value.GetString(), out capturedAtUtc))
                            return false;
                        break;

                    default:
                        return false;
                }
            }

            if (!hasSchemaVersion || !hasAppId || !hasRouteKey || !hasFormFactor || !hasCapturedAtUtc
                || schemaVersion is null || appId is null || routeKey is null)
            {
                return false;
            }

            var candidate = new DeviceContinuityEnvelope(
                schemaVersion,
                appId,
                routeKey,
                selectionId,
                cursorAnchor,
                formFactor,
                capturedAtUtc);

            if (candidate.Validate() != DeviceContinuityValidationStatus.Valid)
                return false;

            envelope = candidate;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public bool TryRestoreEnvelopeJson(string? json, [NotNullWhen(true)] out DeviceContinuityEnvelope? envelope)
    {
        if (!TryDeserialize(json, out var restored))
        {
            envelope = null;
            return false;
        }

        lock (_gate)
        {
            _currentEnvelope = restored;
        }

        envelope = restored;
        return true;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _currentViewport = null;
            _currentEnvelope = null;
        }
    }

    private static string FormatFormFactor(DeviceFormFactorClass formFactor) => formFactor switch
    {
        DeviceFormFactorClass.Watch => nameof(DeviceFormFactorClass.Watch),
        DeviceFormFactorClass.PhoneCompact => nameof(DeviceFormFactorClass.PhoneCompact),
        DeviceFormFactorClass.TabletMedium => nameof(DeviceFormFactorClass.TabletMedium),
        DeviceFormFactorClass.DesktopExpanded => nameof(DeviceFormFactorClass.DesktopExpanded),
        DeviceFormFactorClass.FoldableDualPane => nameof(DeviceFormFactorClass.FoldableDualPane),
        DeviceFormFactorClass.SpatialWindow => nameof(DeviceFormFactorClass.SpatialWindow),
        _ => throw new ArgumentOutOfRangeException(nameof(formFactor), formFactor, "Unsupported form factor."),
    };

    private static bool TryParseFormFactor(string? value, out DeviceFormFactorClass formFactor)
    {
        switch (value)
        {
            case nameof(DeviceFormFactorClass.Watch):
                formFactor = DeviceFormFactorClass.Watch;
                return true;
            case nameof(DeviceFormFactorClass.PhoneCompact):
                formFactor = DeviceFormFactorClass.PhoneCompact;
                return true;
            case nameof(DeviceFormFactorClass.TabletMedium):
                formFactor = DeviceFormFactorClass.TabletMedium;
                return true;
            case nameof(DeviceFormFactorClass.DesktopExpanded):
                formFactor = DeviceFormFactorClass.DesktopExpanded;
                return true;
            case nameof(DeviceFormFactorClass.FoldableDualPane):
                formFactor = DeviceFormFactorClass.FoldableDualPane;
                return true;
            case nameof(DeviceFormFactorClass.SpatialWindow):
                formFactor = DeviceFormFactorClass.SpatialWindow;
                return true;
            default:
                formFactor = default;
                return false;
        }
    }

    private static bool TryParseUtcTimestamp(string? rawTimestamp, out DateTimeOffset capturedAtUtc)
    {
        capturedAtUtc = default;
        if (string.IsNullOrWhiteSpace(rawTimestamp) || rawTimestamp.Length > 64)
            return false;

        foreach (var ch in rawTimestamp)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
                return false;
        }

        var hasExplicitUtcSuffix = rawTimestamp.EndsWith("Z", StringComparison.Ordinal)
            || rawTimestamp.EndsWith("+00:00", StringComparison.Ordinal)
            || rawTimestamp.EndsWith("-00:00", StringComparison.Ordinal);
        if (!hasExplicitUtcSuffix)
            return false;

        if (!DateTimeOffset.TryParse(
                rawTimestamp,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out capturedAtUtc))
        {
            return false;
        }

        return capturedAtUtc.Offset == TimeSpan.Zero;
    }
}
