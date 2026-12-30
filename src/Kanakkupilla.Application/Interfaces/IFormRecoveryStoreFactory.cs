using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;

namespace Kanakkupilla.Application.Interfaces;

public enum FormRecoveryKind { Account, Budget, Goal, Transaction, Finance, Fx, Gateway }

/// <summary>A finite editor slot within the original selected local database.</summary>
public readonly record struct FormRecoverySlot(FormRecoveryKind Kind, string Context = "");

public static class FormRecoveryLimits
{
    public const int MaximumEnvelopeBytes = 8 * 1024 * 1024;
}

/// <summary>Pure complete copying/encoding only; no provider, database or editor effects.</summary>
public interface IFormRecoveryPayloadCodec<TInput> where TInput : class
{
    FormRecoveryKind Kind { get; }
    string Context { get; }
    int FormatVersion { get; }
    byte[] Encode(FormRecoveryPayload<TInput> payload);
    FormRecoveryPayload<TInput> Decode(ReadOnlySpan<byte> encoded);
}

public interface IFormRecoveryStoreFactory
{
    IConditionalDocumentStore<FormRecoveryPayload<TInput>> Create<TInput>(
        FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec) where TInput : class;

    /// <summary>Memory-only candidate; the transaction separately checks non-reuse.</summary>
    string CreateRecordIdentity();
}
