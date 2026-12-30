using Kanakkupilla.Infrastructure.Data;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class SqlCipherRuntimeTests
{
    [Fact]
    public void Configuration_DefersNativeEffects_AndSameModeInitializationIsIdempotent()
    {
        var calls = new List<SqlCipherProviderMode>();
        var state = new SqlCipherInitializationState(calls.Add);

        state.Configure(SqlCipherProviderMode.Dynamic);
        state.Configure(SqlCipherProviderMode.Dynamic);
        Assert.Empty(calls);

        state.EnsureInitialized();
        state.Configure(SqlCipherProviderMode.Dynamic);
        state.EnsureInitialized();

        Assert.Equal(SqlCipherProviderMode.Dynamic, Assert.Single(calls));
        Assert.Throws<InvalidOperationException>(() => state.Configure(SqlCipherProviderMode.StaticIos));
    }

    [Fact]
    public void UnconfiguredOrConflictingMode_CannotReachTheInitializer()
    {
        var calls = new List<SqlCipherProviderMode>();
        var state = new SqlCipherInitializationState(calls.Add);

        Assert.Throws<InvalidOperationException>(state.EnsureInitialized);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.Configure((SqlCipherProviderMode)int.MaxValue));
        state.Configure(SqlCipherProviderMode.StaticIos);
        Assert.Throws<InvalidOperationException>(() => state.Configure(SqlCipherProviderMode.Dynamic));
        Assert.Empty(calls);

        state.EnsureInitialized();
        Assert.Equal(SqlCipherProviderMode.StaticIos, Assert.Single(calls));
    }

    [Fact]
    public void PartialNativeFailure_IsLatchedWithoutRetryOrModeFallback()
    {
        var calls = 0;
        var failure = new EntryPointNotFoundException("Injected provider setup failure.");
        var state = new SqlCipherInitializationState(_ =>
        {
            calls++;
            throw failure;
        });
        state.Configure(SqlCipherProviderMode.Dynamic);

        Assert.Same(failure, Assert.Throws<EntryPointNotFoundException>(state.EnsureInitialized));
        state.Configure(SqlCipherProviderMode.Dynamic);
        Assert.Same(failure, Assert.Throws<EntryPointNotFoundException>(state.EnsureInitialized));
        Assert.Throws<InvalidOperationException>(() => state.Configure(SqlCipherProviderMode.StaticIos));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void RecursiveInitialization_IsRejectedAndTheOuterFailureStaysLatched()
    {
        var calls = 0;
        SqlCipherInitializationState? state = null;
        state = new SqlCipherInitializationState(_ =>
        {
            calls++;
            state!.EnsureInitialized();
        });
        state.Configure(SqlCipherProviderMode.Dynamic);

        var failure = Assert.Throws<InvalidOperationException>(state.EnsureInitialized);
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(state.EnsureInitialized));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecursiveFailure_CaughtByInitializer_CannotBeClearedOrReplaced(bool throwAfterCatch)
    {
        var calls = 0;
        InvalidOperationException? recursiveFailure = null;
        SqlCipherInitializationState? state = null;
        state = new SqlCipherInitializationState(_ =>
        {
            calls++;
            try
            {
                state!.EnsureInitialized();
            }
            catch (InvalidOperationException exception)
            {
                recursiveFailure = exception;
            }
            if (throwAfterCatch)
                throw new EntryPointNotFoundException("A later setup failure must not replace the recursive failure.");
        });
        state.Configure(SqlCipherProviderMode.Dynamic);

        var failure = Assert.Throws<InvalidOperationException>(state.EnsureInitialized);
        Assert.Same(recursiveFailure, failure);
        state.Configure(SqlCipherProviderMode.Dynamic);
        Assert.Same(recursiveFailure, Assert.Throws<InvalidOperationException>(state.EnsureInitialized));
        Assert.Throws<InvalidOperationException>(() => state.Configure(SqlCipherProviderMode.StaticIos));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ConcurrentFirstUses_HaveOneNativeInitializationOwner()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var secondAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var state = new SqlCipherInitializationState(_ =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("The test did not release the initialization owner.");
        });
        state.Configure(SqlCipherProviderMode.Dynamic);
        var first = Task.Run(state.EnsureInitialized);
        Task? second = null;
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            second = Task.Run(() =>
            {
                secondAttempt.SetResult();
                state.EnsureInitialized();
            });
            await secondAttempt.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            release.Set();
            await (second is null ? first : Task.WhenAll(first, second)).WaitAsync(TimeSpan.FromSeconds(5));
        }

        state.EnsureInitialized();
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(3_039_002)]
    [InlineData(3_046_000)]
    public void UnsupportedNativeBaseline_FailsAndRemainsLatched(int version)
    {
        var calls = 0;
        var state = new SqlCipherInitializationState(_ =>
        {
            calls++;
            SqlCipherRuntime.RequireSupportedVersion(version);
        });
        state.Configure(SqlCipherProviderMode.Dynamic);

        var failure = Assert.Throws<InvalidOperationException>(state.EnsureInitialized);
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(state.EnsureInitialized));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(3_046_001)]
    [InlineData(3_053_004)]
    public void SupportedNativeBaseline_IsAcceptedWithoutLoadingNativeCode(int version)
        => SqlCipherRuntime.RequireSupportedVersion(version);

    [Theory]
    [InlineData("sqlite3_key")]
    [InlineData("sqlite3_rekey")]
    public void LibraryMissingEncryptionExport_IsRejected(string missing)
        => Assert.Throws<EntryPointNotFoundException>(() =>
            SqlCipherRuntime.RequireEncryptionExports(new FunctionResolver(missing)));

    [Fact]
    public void LibraryWithBothEncryptionExports_PassesTheExportGate()
        => SqlCipherRuntime.RequireEncryptionExports(new FunctionResolver(null));

    private sealed class FunctionResolver(string? missing) : SQLitePCL.IGetFunctionPointer
    {
        public IntPtr GetFunctionPointer(string name) => name == missing ? IntPtr.Zero : new IntPtr(1);
    }
}
