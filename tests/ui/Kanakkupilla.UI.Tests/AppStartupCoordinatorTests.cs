using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

public sealed class AppStartupCoordinatorTests
{
    [Fact]
    public async Task InitializeAsync_IncludesCurrentSetupRequirement()
    {
        var setup = new StartupSetupService();
        var dataOperations = new RecordingDataOperations();
        var services = new ServiceCollection();
        services.AddScoped<IDatabaseInitializationService>(
            _ => new RecordingDatabaseInitializationService(dataOperations));
        services.AddScoped<IPhaseOneSetupService>(_ => setup);
        services.AddScoped<IFontScalePreferenceService, StubFontScalePreferenceService>();
        services.AddScoped<IPrivacyPresentationPreferenceService, StubPrivacyPreferenceService>();
        using var provider = services.BuildServiceProvider();
        var coordinator = new AppStartupCoordinator(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new UnusedAssetProvider(),
            new NullAppReadinessReporter(),
            NullLogger<AppStartupCoordinator>.Instance,
            dataOperations);

        var result = await coordinator.InitializeAsync();

        Assert.True(result.NeedsSetup);
        Assert.Equal(1, setup.StatusCalls);
        Assert.Equal(ThemePreference.System, result.ThemePreference);
        Assert.Equal(1.2, result.FontScale);
        Assert.True(result.AreAmountsHidden);
        Assert.Equal(1, dataOperations.Entries);
        Assert.False(dataOperations.IsActive);
    }

    [Fact]
    public async Task InitializeAsync_ReleasesDataOperationAfterSchemaFailure()
    {
        var dataOperations = new RecordingDataOperations();
        var services = new ServiceCollection();
        services.AddScoped<IDatabaseInitializationService>(
            _ => new RecordingDatabaseInitializationService(dataOperations, failInitialization: true));
        using var provider = services.BuildServiceProvider();
        var coordinator = new AppStartupCoordinator(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new UnusedAssetProvider(),
            new NullAppReadinessReporter(),
            NullLogger<AppStartupCoordinator>.Instance,
            dataOperations);

        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.InitializeAsync());

        Assert.Equal(1, dataOperations.Entries);
        Assert.False(dataOperations.IsActive);
    }

    [Fact]
    public async Task RunDeferredWorkAsync_ReleasesDataOperationBeforeNotificationFacadeCalls()
    {
        var dataOperations = new RecordingDataOperations();
        var notifications = new RecordingNotifications(dataOperations);
        var services = new ServiceCollection();
        services.AddScoped<IDatabaseInitializationService>(
            _ => new RecordingDatabaseInitializationService(dataOperations));
        services.AddSingleton<ILocalNotificationCoordinator>(notifications);
        using var provider = services.BuildServiceProvider();
        var coordinator = new AppStartupCoordinator(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ManifestAssetProvider(),
            new NullAppReadinessReporter(),
            NullLogger<AppStartupCoordinator>.Instance,
            dataOperations);

        await coordinator.RunDeferredWorkAsync();

        Assert.Equal(1, dataOperations.Entries);
        Assert.False(dataOperations.IsActive);
        Assert.Equal(1, notifications.RefreshCalls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OriginalStartupGeneration_RefusesStaleScopesWithoutReportingTimeout(
        bool deferred, bool admissionInterposes)
    {
        var dataOperations = new RecordingDataOperations();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!admissionInterposes)
            dataOperations.EntryRelease = release.Task;
        var resolutions = 0;
        var services = new ServiceCollection();
        services.AddScoped<IDatabaseInitializationService>(_ =>
        {
            resolutions++;
            return new RecordingDatabaseInitializationService(dataOperations);
        });
        services.AddSingleton<ILocalNotificationCoordinator>(_ =>
        {
            resolutions++;
            return new RecordingNotifications(dataOperations);
        });
        var provider = services.BuildServiceProvider();
        var coordinator = new AppStartupCoordinator(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new ManifestAssetProvider(),
            new NullAppReadinessReporter(),
            NullLogger<AppStartupCoordinator>.Instance,
            dataOperations,
            admissionInterposes ? new InterposingWork(dataOperations.InvalidateLifecycle) : null);
        Task? operation = null;
        Exception? observationFailure = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            operation = deferred ? coordinator.RunDeferredWorkAsync() : coordinator.InitializeAsync();
            if (!admissionInterposes)
            {
                await dataOperations.EntryWaiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
                dataOperations.InvalidateLifecycle();
                release.SetResult();
            }

            if (deferred)
                await operation.WaitAsync(TimeSpan.FromSeconds(5)); // Deferred failures retain retry behavior.
            else
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(5)));
                verifiedFailures.Add(operation);
            }
            Assert.Equal(0, resolutions);
            Assert.False(dataOperations.IsActive);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            release.TrySetResult();
            await OriginalUiTaskSettlement.JoinAsync(observationFailure, [operation], verifiedFailures, owner: provider);
        }
    }

    private sealed class StartupSetupService : SetupServiceStub
    {
        public int StatusCalls { get; private set; }

        public override Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default)
            => Task.FromResult(new AppStartupPreferencesDto(
                ThemePreference.System,
                "en",
                new SecuritySettingsDto(false, false, false)));

        public override Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
        {
            StatusCalls++;
            return Task.FromResult(
                new PhaseOneSetupStatusDto(false, false, 0, 0, 0, 0, 0, 0));
        }
    }

    private sealed class RecordingDatabaseInitializationService(
        RecordingDataOperations dataOperations,
        bool failInitialization = false) : IDatabaseInitializationService
    {
        public Task InitializeSchemaAsync(CancellationToken ct = default)
        {
            Assert.True(dataOperations.IsActive);
            if (failInitialization)
                throw new InvalidOperationException("Schema initialization failed.");
            return Task.CompletedTask;
        }

        public Task SynchronizeReferenceDataAsync(Stream manifestStream, CancellationToken ct = default)
        {
            Assert.True(dataOperations.IsActive);
            Assert.Equal(0, manifestStream.Position);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDataOperations : ILocalDataOperationCoordinator
    {
        public bool IsActive { get; private set; }
        public int Entries { get; private set; }
        public long Generation { get; private set; }
        public Task? EntryRelease { get; set; }
        public TaskCompletionSource EntryWaiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void InvalidateLifecycle() => Generation++;

        public async ValueTask<IAsyncDisposable> EnterAsync(CancellationToken ct = default)
        {
            if (EntryRelease is not null)
            {
                EntryWaiting.TrySetResult();
                await EntryRelease.WaitAsync(ct);
            }
            ct.ThrowIfCancellationRequested();
            Assert.False(IsActive);
            IsActive = true;
            Entries++;
            return new Lease(this);
        }

        private sealed class Lease(RecordingDataOperations owner) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                Assert.True(owner.IsActive);
                owner.IsActive = false;
                return ValueTask.CompletedTask;
            }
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

    private sealed class RecordingNotifications(RecordingDataOperations dataOperations)
        : ILocalNotificationCoordinator
    {
        public int RefreshCalls { get; private set; }

        public Task<LocalNotificationRefreshResult> RefreshAsync(CancellationToken ct = default)
        {
            Assert.False(dataOperations.IsActive);
            RefreshCalls++;
            return Task.FromResult(new LocalNotificationRefreshResult(
                LocalNotificationAuthorizationStatus.NotDetermined, false, 0));
        }

        public Task<LocalNotificationRefreshResult> EnableAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task DisableAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class StubFontScalePreferenceService : IFontScalePreferenceService
    {
        public Task<double> GetScaleAsync(CancellationToken ct = default) => Task.FromResult(1.2);
        public Task SetScaleAsync(double scale, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class StubPrivacyPreferenceService : IPrivacyPresentationPreferenceService
    {
        public Task<bool> GetAmountsHiddenAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task SetAmountsHiddenAsync(bool hidden, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class UnusedAssetProvider : IStartupAssetProvider
    {
        public Stream OpenFinancialLiteracyManifest() => throw new NotSupportedException();
    }

    private sealed class ManifestAssetProvider : IStartupAssetProvider
    {
        public Stream OpenFinancialLiteracyManifest() => new MemoryStream([1, 2, 3]);
    }
}
