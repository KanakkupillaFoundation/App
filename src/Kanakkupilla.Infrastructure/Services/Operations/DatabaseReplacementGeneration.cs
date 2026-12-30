namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Invalidates existing request loans before owned database replacement or recovery.</summary>
/// <remarks>This managed counter is distinct from presentation locking and is not native admission.</remarks>
public sealed class DatabaseReplacementGeneration
{
    private long _generation;
    public long Generation => Interlocked.Read(ref _generation);

    public void InvalidateBeforeReplacement() => Interlocked.Increment(ref _generation);

    internal long InvalidateAndCaptureReplacement(long originalGeneration)
    {
        var enteredGeneration = checked(originalGeneration + 1);
        if (Interlocked.CompareExchange(ref _generation, enteredGeneration, originalGeneration) != originalGeneration)
            throw new InvalidOperationException("The original database binding changed before owned replacement.");
        return enteredGeneration;
    }
}
