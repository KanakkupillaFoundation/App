using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Infrastructure.Services.Gateway;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.Infrastructure.Services.UiFacades;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class GatewayDataBoundaryTests
{
    [Theory]
    [InlineData("restore")]
    [InlineData("reset")]
    [InlineData("erase")]
    public async Task CleanupCompletesBeforeFinanceGateAndNeverUsesImplicitLoadOrHttp(string action)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var financial = new FinancialProbe();
        var gateway = new GatewayProbe();
        var provider = Services(financial);
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var lease = await coordinator.EnterAsync();
        Task? operation = null;
        Exception? observationFailure = null;
        try
        {
            operation = Call(action, runner, gateway);
            Assert.Equal(action == "erase" ? 1 : 0, gateway.ForgetCalls);
            Assert.Equal(action == "erase" ? 0 : 1, gateway.DisableCalls);
            Assert.Equal(0, financial.Calls);
            Assert.False(operation.IsCompleted);
            await lease.DisposeAsync();
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, financial.Calls);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            List<Exception> settlementFailures = [];
            try { await lease.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            await JoinFixtureTasksAsync(observationFailure, settlementFailures, [operation]);
            try { await provider.DisposeAsync(); } catch (Exception failure) { AddFixtureFailure(settlementFailures, failure); }
            ThrowGatewayObservationFailures(observationFailure, null, settlementFailures);
        }
    }

    [Theory]
    [InlineData("restore", GatewayConfigurationKnowledge.Unknown, GatewayConnectionError.ConfigurationLoading)]
    [InlineData("reset", GatewayConfigurationKnowledge.Unknown, GatewayConnectionError.ConfigurationLoading)]
    [InlineData("erase", GatewayConfigurationKnowledge.Unknown, GatewayConnectionError.ConfigurationLoading)]
    [InlineData("restore", GatewayConfigurationKnowledge.Loaded, GatewayConnectionError.SecureStorageUnavailable)]
    [InlineData("reset", GatewayConfigurationKnowledge.Loaded, GatewayConnectionError.TimedOut)]
    [InlineData("erase", GatewayConfigurationKnowledge.Loaded, GatewayConnectionError.TimedOut)]
    public async Task UnestablishedProtectedPostconditionNeverResolvesOrMutatesFinancialScope(
        string action, GatewayConfigurationKnowledge knowledge, GatewayConnectionError error)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var financial = new FinancialProbe();
        var resolutions = 0;
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => { resolutions++; return financial; })
            .AddScoped<IUserPreferenceResetService>(_ => { resolutions++; return financial; }).BuildServiceProvider();
        var gateway = new GatewayProbe { Result = EmptyStatus() with { ConfigurationKnowledge = knowledge, Error = error } };
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        if (action == "reset") await Assert.ThrowsAsync<InvalidOperationException>(() => Call(action, runner, gateway));
        else
        {
            var failure = await Assert.ThrowsAsync<BackupException>(() => Call(action, runner, gateway));
            Assert.Equal(BackupFailureReason.ProviderSettingsCleanupFailed, failure.Reason);
        }
        Assert.Equal(0, resolutions);
        Assert.Equal(0, financial.Calls);
    }

    [Theory]
    [InlineData("restore")]
    [InlineData("reset")]
    [InlineData("erase")]
    public async Task CleanupChangingLifecycleCannotResolveReplacementFinancialScope(string action)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var financial = new FinancialProbe();
        var resolutions = 0;
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => { resolutions++; return financial; })
            .AddScoped<IUserPreferenceResetService>(_ => { resolutions++; return financial; }).BuildServiceProvider();
        var gateway = new GatewayProbe { BeforeReturn = coordinator.InvalidateLifecycle };
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Call(action, runner, gateway));
        Assert.Equal(0, resolutions);
        Assert.Equal(0, financial.Calls);
    }

    [Fact]
    public async Task RestoreAndResetDisableConsentWhileKeepingDeviceOwnedAddressAndToken()
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        var financial = new FinancialProbe();
        await using var provider = Services(financial);
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), fixture.Coordinator);
        await Call("restore", runner, fixture.Service);
        var disabled = fixture.Service.GetCachedStatus();
        Assert.True(disabled.IsConfigurationLoaded);
        Assert.True(disabled.HasConfiguration);
        Assert.True(disabled.HasAccessToken);
        Assert.False(disabled.ConsentEnabled);
        await Call("reset", runner, fixture.Service); // Already-disabled no-op must return known, settled state.
        Assert.Equal(2, financial.Calls);
        Assert.Equal(0, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task EraseDatabaseFailureDoesNotRollbackSuccessfulProtectedRemoval()
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        var financial = new FinancialProbe { FailErase = true };
        await using var provider = Services(financial);
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), fixture.Coordinator);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Call("erase", runner, fixture.Service));
        Assert.Equal(1, financial.Calls);
        Assert.Empty(fixture.Storage.Values);
        Assert.False(fixture.Service.GetCachedStatus().HasAccessToken);
        Assert.Equal(1, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Theory]
    [InlineData("restore")]
    [InlineData("reset")]
    [InlineData("erase")]
    public async Task EnteredProtectedCancellationCannotResolveFollowingFinancialScope(string action)
    {
        var fixture = new GatewayFixture();
        await fixture.ConfigureAsync();
        fixture.Storage.WriteFailure = new OperationCanceledException("Synthetic entered native cancellation.");
        var financial = new FinancialProbe();
        var resolutions = 0;
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => { resolutions++; return financial; })
            .AddScoped<IUserPreferenceResetService>(_ => { resolutions++; return financial; }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), fixture.Coordinator);
        if (action == "reset") await Assert.ThrowsAsync<InvalidOperationException>(() => Call(action, runner, fixture.Service));
        else
        {
            var failure = await Assert.ThrowsAsync<BackupException>(() => Call(action, runner, fixture.Service));
            Assert.Equal(BackupFailureReason.ProviderSettingsCleanupFailed, failure.Reason);
        }
        Assert.False(fixture.Service.GetCachedStatus().IsConfigurationLoaded);
        Assert.Equal(GatewayConnectionError.SecureStorageUnavailable, fixture.Service.GetCachedStatus().Error);
        Assert.Equal(0, resolutions);
        Assert.Equal(0, financial.Calls);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Fact]
    public async Task OrdinaryLocalBackupMetadataNeverLoadsOptionalGatewayConfiguration()
    {
        var fixture = new GatewayFixture();
        var financial = new FinancialProbe();
        await using var provider = Services(financial);
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), fixture.Coordinator);
        await new BackupServiceFacade(runner, gatewayConnection: fixture.Service).GetDatabaseSizeAsync();
        Assert.Equal(0, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Storage.Removals);
        Assert.Equal(0, fixture.Client.Calls);
    }

    [Theory]
    [InlineData("restore")]
    [InlineData("erase")]
    [InlineData("reset")]
    public async Task Queued_original_prelude_refuses_before_any_actual_gateway_access(string action)
    {
        var fixture = new GatewayFixture();
        var financial = new FinancialProbe();
        await using var provider = Services(financial);
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
            fixture.Coordinator, new InterposingWork(fixture.Coordinator.InvalidateLifecycle));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Call(action, runner, fixture.Service));
        Assert.Equal(0, fixture.Storage.Reads);
        Assert.Equal(0, fixture.Storage.Writes);
        Assert.Equal(0, fixture.Storage.Removals);
        Assert.Equal(0, financial.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shared_held_loader_cannot_recapture_a_gateway_check_after_original_frame_changes(bool accessLost)
    {
        var inner = ProtectedGatewayStorage();
        var storage = new HeldGatewayRead(inner);
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new GatewayOriginalAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        var work = new RecordingGatewayWork();
        var client = new GatewayTestClient();
        var service = new OptionalGatewayConnectionService(storage, client, TimeProvider.System, coordinator, work, requests);
        var expected = new IOException("Original gateway access was withdrawn.");
        var invalidated = false;
        service.StateChanged += (_, _) =>
        {
            // The original load itself succeeded; invalidate after its cache publication,
            // before the shared task releases the older waiting capability-check caller.
            if (!invalidated && service.GetCachedStatus().IsConfigurationLoaded)
            {
                invalidated = true;
                if (accessLost) admission.Failure = expected;
                else replacements.InvalidateBeforeReplacement();
            }
        };
        Task? loader = null;
        Task? check = null;
        Exception? observationFailure = null;
        Exception? checkFailure = null;
        List<Exception> settlementFailures = [];
        try
        {
            loader = service.LoadConfigurationAsync();
            await storage.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            check = service.CheckCapabilitiesAsync();
            Assert.False(check.IsCompleted);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            storage.Release.TrySetResult();
            if (loader is not null)
            {
                var failure = await Record.ExceptionAsync(() => loader);
                if (failure is not null) settlementFailures.Add(failure);
            }
            if (check is not null) checkFailure = await Record.ExceptionAsync(() => check);
            await CaptureOriginalGatewayRetirementAsync(work, checkFailure, settlementFailures);
        }
        ThrowGatewayObservationFailures(observationFailure, checkFailure, settlementFailures);
        Assert.True(invalidated);
        if (accessLost) Assert.Same(expected, checkFailure);
        else Assert.IsType<InvalidOperationException>(checkFailure);
        Assert.Equal(1, inner.Reads);
        Assert.Equal(0, client.Calls);
        Assert.Empty(service.GetCachedStatus().Capabilities);
        Assert.Null(service.GetCachedStatus().CheckedAtUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Entered_gateway_http_settles_but_cannot_publish_after_its_original_frame_changes(bool accessLost)
    {
        var storage = ProtectedGatewayStorage();
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new GatewayOriginalAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        var work = new RecordingGatewayWork();
        var client = new GatewayTestClient();
        var entered = GatewayFixture.Signal();
        var response = GatewayFixture.Signal<GatewayCapabilitiesResultDto>();
        client.Check = (_, _, _) => { entered.TrySetResult(); return response.Task; };
        var service = new OptionalGatewayConnectionService(storage, client, TimeProvider.System, coordinator, work, requests);
        var expected = new IOException("Original gateway response authority was withdrawn.");
        Task? check = null;
        Exception? observationFailure = null;
        Exception? checkFailure = null;
        List<Exception> settlementFailures = [];
        try
        {
            await service.LoadConfigurationAsync();
            check = service.CheckCapabilitiesAsync();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (accessLost) admission.Failure = expected;
            else replacements.InvalidateBeforeReplacement();
            Assert.False(check.IsCompleted); // An entered HTTP call remains owned until its actual response.
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            response.TrySetResult(new GatewayCapabilitiesResultDto(
                [new GatewayCapabilityDto("gateway-health", GatewayCapabilityState.Available,
                    GatewayCapabilityExecutionLocation.ServerLocal)], GatewayConnectionError.None));
            if (check is not null) checkFailure = await Record.ExceptionAsync(() => check);
            await CaptureOriginalGatewayRetirementAsync(work, checkFailure, settlementFailures);
        }
        ThrowGatewayObservationFailures(observationFailure, checkFailure, settlementFailures);
        if (accessLost) Assert.Same(expected, checkFailure);
        else Assert.IsType<InvalidOperationException>(checkFailure);
        Assert.Equal(1, client.Calls); // Actual entered HTTP was settled, not replayed or claimed canceled.
        Assert.Empty(service.GetCachedStatus().Capabilities);
        Assert.Null(service.GetCachedStatus().CheckedAtUtc);
        Assert.NotEqual(GatewayConnectionState.Connected, service.GetCachedStatus().ConnectionState);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Original_current_entry_reentry_refuses_the_gateway_http_effect(bool lifecycleChanged)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var replacements = new DatabaseReplacementGeneration();
        var admission = new GatewayOriginalAdmission();
        var requests = new ProtectedDatabaseRequestCapture(admission, admission, coordinator, replacements);
        var work = new RecordingGatewayWork();
        var client = new GatewayTestClient();
        var service = new OptionalGatewayConnectionService(ProtectedGatewayStorage(), client,
            TimeProvider.System, coordinator, work, requests);
        var supplierChecks = 0;
        Task? check = null;
        Exception? observationFailure = null;
        Exception? checkFailure = null;
        List<Exception> settlementFailures = [];
        try
        {
            await service.LoadConfigurationAsync();
            admission.OnCurrentCheck = () =>
            {
                // Loaded fast path, post-load check, then the actual pre-HTTP entry.
                if (++supplierChecks != 3) return;
                if (lifecycleChanged) coordinator.InvalidateLifecycle();
                else replacements.InvalidateBeforeReplacement();
            };
            check = service.CheckCapabilitiesAsync();
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            if (check is not null) checkFailure = await Record.ExceptionAsync(() => check);
            admission.OnCurrentCheck = null;
            await CaptureOriginalGatewayRetirementAsync(work, checkFailure, settlementFailures);
        }
        ThrowGatewayObservationFailures(observationFailure, checkFailure, settlementFailures);
        if (lifecycleChanged) Assert.IsType<OperationCanceledException>(checkFailure);
        else Assert.IsType<InvalidOperationException>(checkFailure);
        Assert.Equal(3, supplierChecks);
        Assert.Equal(0, client.Calls);
        Assert.Empty(service.GetCachedStatus().Capabilities);
        Assert.Null(service.GetCachedStatus().CheckedAtUtc);
    }

    private static GatewayTestStorage ProtectedGatewayStorage()
    {
        var storage = new GatewayTestStorage();
        storage.Values[GatewayFixture.StorageKey] = GatewayConfigurationSerializer.Serialize(new GatewayConfiguration
        {
            BaseAddress = GatewayFixture.Address,
            AccessToken = GatewayFixture.Token,
            ConsentEnabled = true,
        });
        return storage;
    }

    private static async Task CaptureOriginalGatewayRetirementAsync(
        RecordingGatewayWork work, Exception? originalCheckOutcome, List<Exception> failures)
    {
        // These are the exact tasks returned by the original AppWorkLifetime, not timeout observers.
        foreach (var producer in work.AcceptedTasks)
        {
            var failure = await Record.ExceptionAsync(() => producer);
            if (failure is not null && !ReferenceEquals(failure, originalCheckOutcome)
                && !failures.Any(previous => ReferenceEquals(previous, failure)))
                failures.Add(failure);
        }
        var drainFailure = await Record.ExceptionAsync(() => work.CloseAsync());
        if (drainFailure is not null) failures.Add(drainFailure);
        var stopFailure = await Record.ExceptionAsync(() => work.RequestStop());
        if (stopFailure is not null) failures.Add(stopFailure);
        try { work.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
    }

    private static void ThrowGatewayObservationFailures(
        Exception? observationFailure, Exception? originalOutcome, List<Exception> settlementFailures)
    {
        if (observationFailure is not null)
        {
            settlementFailures.Insert(0, observationFailure);
            if (originalOutcome is not null) settlementFailures.Insert(1, originalOutcome);
        }
        if (settlementFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(settlementFailures[0]).Throw();
        if (settlementFailures.Count > 1)
            throw new AggregateException("Gateway observation and original work retirement failed.", settlementFailures);
    }

    private sealed class RecordingGatewayWork : IAppWorkLifetime, IDisposable
    {
        private readonly AppWorkLifetime _original = new();
        private readonly object _gate = new();
        private readonly List<Task> _accepted = [];
        public Task[] AcceptedTasks { get { lock (_gate) return [.. _accepted]; } }
        public bool IsClosing => _original.IsClosing;
        public CancellationToken Stopping => _original.Stopping;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            var actual = _original.RunAsync(operation, ct);
            lock (_gate) _accepted.Add(actual);
            return actual;
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            var actual = _original.RunAsync(operation, ct);
            lock (_gate) _accepted.Add(actual);
            return actual;
        }
        public Task CloseAdmission() => _original.CloseAdmission();
        public Task RequestStop() => _original.RequestStop();
        public Task CloseAsync() => _original.CloseAsync();
        public void Dispose() => _original.Dispose();
    }

    private sealed class HeldGatewayRead(GatewayTestStorage original) : ISecureStorageService
    {
        public TaskCompletionSource Entered { get; } = GatewayFixture.Signal();
        public TaskCompletionSource Release { get; } = GatewayFixture.Signal();
        public async Task<string?> GetAsync(string key)
        {
            var actualRead = original.GetAsync(key);
            Entered.TrySetResult();
            await Release.Task;
            return await actualRead;
        }
        public Task SetAsync(string key, string value) => original.SetAsync(key, value);
        public Task<bool> RemoveAsync(string key) => original.RemoveAsync(key);
    }

    private sealed class GatewayOriginalAdmission : IProtectedDatabaseProfileAdmission, IOriginalLocalInstanceCapture
    {
        public LocalInstanceRole Role => LocalInstanceRole.Test;
        public Exception? Failure { get; set; }
        public Action? OnCurrentCheck { get; set; }
        public IOriginalLocalInstanceCapture CaptureSelectedInstance() => this;
        public IOriginalColdStartupCapture CaptureOriginalColdStartup() => throw new NotSupportedException();
        public ISecureStorageService CaptureOriginalProtectedStorage(
            IOriginalLocalInstanceCapture originalInstance, IOriginalColdStartupCapture originalCold,
            Func<ISecureStorageService> createInertOriginalProvider) => throw new NotSupportedException();
        public void VerifyOriginalProtectedStorage(
            IOriginalLocalInstanceCapture originalInstance, IOriginalColdStartupCapture originalCold,
            IOriginalBaselineCapture originalBaseline, ISecureStorageService originalStorage)
            => throw new NotSupportedException();
        public IAdmittedProfileLeaseOwner AcquireAdmittedOwner(string path) => throw new NotSupportedException();
        public void VerifyCurrentDatabaseAccess(IOriginalLocalInstanceCapture originalInstance)
        {
            Assert.Same(this, originalInstance);
            OnCurrentCheck?.Invoke();
            if (Failure is not null) throw Failure;
        }
    }

    private sealed class InterposingWork(Action beforeInvocation) : IAppWorkLifetime
    {
        public bool IsClosing => false;
        public CancellationToken Stopping => CancellationToken.None;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            beforeInvocation();
            return operation(ct);
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            beforeInvocation();
            return operation(ct);
        }
        public Task CloseAdmission() => Task.CompletedTask;
        public Task RequestStop() => Task.CompletedTask;
        public Task CloseAsync() => Task.CompletedTask;
    }

    private static ServiceProvider Services(FinancialProbe probe) => new ServiceCollection()
        .AddScoped<IBackupService>(_ => probe).AddScoped<IUserPreferenceResetService>(_ => probe).BuildServiceProvider();

    private static async Task Call(string action, ScopedDataOperationRunner runner, IOptionalGatewayConnectionService gateway)
    {
        using var source = new MemoryStream();
        if (action == "reset") await new UserPreferenceResetServiceFacade(runner, gatewayConnection: gateway).ResetAsync();
        else if (action == "erase") await new BackupServiceFacade(runner, gatewayConnection: gateway).DeleteLocalDataAsync();
        else await new BackupServiceFacade(runner, gatewayConnection: gateway).ImportAsync(source, "synthetic-backup-password");
    }

    private static GatewayConnectionStatusDto EmptyStatus() => new(GatewayConfigurationKnowledge.Loaded,
        GatewayConnectionState.NotConfigured, false, false, false, null, [], GatewayConnectionError.None);

    private sealed class GatewayProbe : IOptionalGatewayConnectionService
    {
        public event EventHandler? StateChanged { add { } remove { } }
        public GatewayConnectionStatusDto? Result { get; init; }
        public Action? BeforeReturn { get; init; }
        public int DisableCalls { get; private set; }
        public int ForgetCalls { get; private set; }
        public GatewayConnectionStatusDto GetCachedStatus() => throw new InvalidOperationException("Cleanup uses its returned postcondition only.");
        public Task<GatewayConnectionStatusDto> LoadConfigurationAsync(CancellationToken ct = default) => throw new InvalidOperationException("No implicit load.");
        public Task<GatewayConnectionStatusDto> SaveConfigurationAsync(string baseAddress, string accessToken, bool consentEnabled, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<GatewayConnectionStatusDto> CheckCapabilitiesAsync(CancellationToken ct = default) => throw new InvalidOperationException("No cleanup HTTP.");
        public Task<GatewayConnectionStatusDto> DisableAsync(CancellationToken ct = default)
        {
            DisableCalls++;
            BeforeReturn?.Invoke();
            return Task.FromResult(Result ?? (EmptyStatus() with { HasConfiguration = true, HasAccessToken = true }));
        }
        public Task<GatewayConnectionStatusDto> ForgetAsync(CancellationToken ct = default)
        {
            ForgetCalls++;
            BeforeReturn?.Invoke();
            return Task.FromResult(Result ?? EmptyStatus());
        }
        public void CancelPendingCheck() => throw new NotSupportedException();
    }

    private sealed class FinancialProbe : IBackupService, IUserPreferenceResetService
    {
        public bool FailErase { get; init; }
        public int Calls { get; private set; }
        public Task DeleteLocalDataAsync(CancellationToken ct = default)
        {
            Calls++;
            return FailErase ? Task.FromException(new InvalidOperationException("Synthetic database failure.")) : Task.CompletedTask;
        }
        public Task<BackupMetadata> ImportAsync(Stream source, string recoveryPassword, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new BackupMetadata(1, DateTimeOffset.UnixEpoch, "synthetic", "synthetic", 0));
        }
        public Task ResetAsync(CancellationToken ct = default) { Calls++; return Task.CompletedTask; }
        public Task<BackupMetadata> ExportAsync(Stream destination, string recoveryPassword, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<BackupMetadata> ReadMetadataAsync(Stream source, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default) => Task.FromResult(0L);
    }
    private static void AddFixtureFailure(List<Exception> failures, Exception failure)
    {
        if (!failures.Any(previous => ReferenceEquals(previous, failure))) failures.Add(failure);
    }

    private static async Task JoinFixtureTasksAsync(
        Exception? observationFailure, List<Exception> failures, IEnumerable<Task?> originals,
        ISet<Task>? verifiedFailures = null)
    {
        foreach (var original in originals.Where(task => task is not null).Cast<Task>().Distinct())
        {
            try { await original; }
            catch (Exception failure)
            {
                if (ReferenceEquals(failure, observationFailure)) continue;
                if (observationFailure is not null || verifiedFailures?.Contains(original) != true)
                    AddFixtureFailure(failures, failure);
            }
        }
    }

}
