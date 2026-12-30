using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Innvt.Framework.Abstractions.Recovery;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.UI.Recovery;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false, RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(FormRecoveryPayload<AccountFormRawInput>))]
[JsonSerializable(typeof(FormRecoveryPayload<BudgetFormRawInput>))]
[JsonSerializable(typeof(FormRecoveryPayload<GoalFormRawInput>))]
[JsonSerializable(typeof(FormRecoveryPayload<TransactionFormRawInput>))]
[JsonSerializable(typeof(FormRecoveryPayload<FinanceFormRawInput>))]
[JsonSerializable(typeof(FormRecoveryPayload<FxFormRawInput>))]
[JsonSerializable(typeof(FormRecoveryPayload<GatewayFormRawInput>))]
internal partial class FormRecoveryJsonContext : JsonSerializerContext { }

/// <summary>Only the seven nonsecret product raw-input types are registered; no reflection fallback.</summary>
internal static class FormRecoveryCodecs
{
    public static readonly FormRecoveryJsonCodec<AccountFormRawInput> Account = new(FormRecoveryKind.Account);
    public static readonly FormRecoveryJsonCodec<BudgetFormRawInput> Budget = new(FormRecoveryKind.Budget);
    public static readonly FormRecoveryJsonCodec<GoalFormRawInput> Goal = new(FormRecoveryKind.Goal);
    public static readonly FormRecoveryJsonCodec<TransactionFormRawInput> Transaction = new(FormRecoveryKind.Transaction);
    public static FormRecoveryJsonCodec<FinanceFormRawInput> Finance(string context) => new(FormRecoveryKind.Finance, context);
    public static readonly FormRecoveryJsonCodec<FxFormRawInput> Fx = new(FormRecoveryKind.Fx);
    public static readonly FormRecoveryJsonCodec<GatewayFormRawInput> Gateway = new(FormRecoveryKind.Gateway);
}

internal sealed class FormRecoveryJsonCodec<TInput> : IFormRecoveryPayloadCodec<TInput> where TInput : class
{
    public const int MaximumBytes = FormRecoveryLimits.MaximumEnvelopeBytes;
    private readonly JsonTypeInfo<FormRecoveryPayload<TInput>> _typeInfo;

    public FormRecoveryJsonCodec(FormRecoveryKind kind, string context = "")
    {
        Kind = kind;
        Context = context;
        _typeInfo = (JsonTypeInfo<FormRecoveryPayload<TInput>>)(FormRecoveryJsonContext.Default
            .GetTypeInfo(typeof(FormRecoveryPayload<TInput>))
            ?? throw new InvalidOperationException("The product recovery codec is not registered."));
    }

    public FormRecoveryKind Kind { get; }
    public string Context { get; }
    public int FormatVersion => 1;

    public byte[] Encode(FormRecoveryPayload<TInput> payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ValidateContext(payload);
        var buffer = new BoundedWriter(MaximumBytes);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            JsonSerializer.Serialize(writer, payload, _typeInfo);
            writer.Flush();
        }
        return buffer.ToArray();
    }

    public FormRecoveryPayload<TInput> Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > MaximumBytes) throw new JsonException("The kept draft exceeds the supported bound.");
        var payload = JsonSerializer.Deserialize(bytes, _typeInfo) ?? throw new JsonException("A kept draft payload is missing.");
        ValidateContext(payload);
        // Format 1 is exclusively written by this exact codec. Do not normalize ambiguous,
        // missing, reordered or noncanonical data into an accepted expected observation.
        if (!Encode(payload).AsSpan().SequenceEqual(bytes)) throw new JsonException("The kept draft format is unsupported.");
        return payload;
    }

    public byte[] EncodeRaw(TInput raw)
        => Encode(new FormRecoveryPayload<TInput>(raw, 1, 0, Array.Empty<FormSubmittedInput<TInput>>()));

    private void ValidateContext(FormRecoveryPayload<TInput> payload)
    {
        if (Kind != FormRecoveryKind.Finance) return;
        if (payload.ImmutableRawInput is not FinanceFormRawInput raw || raw.Main.FeatureId != Context ||
            payload.Submissions.Any(submission => submission.ImmutableInput is not FinanceFormRawInput prior || prior.Main.FeatureId != Context))
            throw new JsonException("The financial draft belongs to a different form.");
    }

    private sealed class BoundedWriter(int maximum) : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[Math.Min(4096, maximum)];
        private int _written;
        public void Advance(int count)
        {
            if (count < 0 || count > _buffer.Length - _written) throw new JsonException("Invalid recovery codec advance.");
            _written += count;
        }
        public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsMemory(_written); }
        public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsSpan(_written); }
        private void Ensure(int sizeHint)
        {
            if (sizeHint < 0) throw new ArgumentOutOfRangeException(nameof(sizeHint));
            sizeHint = Math.Max(sizeHint, 1);
            if (sizeHint > maximum - _written) throw new JsonException("The kept draft exceeds the supported bound.");
            var needed = _written + sizeHint;
            if (needed > _buffer.Length)
                Array.Resize(ref _buffer, Math.Min(maximum, Math.Max(needed, _buffer.Length * 2)));
        }
        public byte[] ToArray() => _buffer.AsSpan(0, _written).ToArray();
    }
}
