using System.Collections.Immutable;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.Infrastructure.Services.Gateway;
using Kanakkupilla.Infrastructure.Services.UiFacades;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LiveExchangeRateDataBoundaryTests
{
    [Fact]
    public async Task Erase_InvalidatesProviderBeforeWaitingForTheDatabaseGate()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var backup = new BackupProbe();
        var rates = new RateProbe();
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => backup).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var facade = new BackupServiceFacade(runner, rates);
        var lease = await coordinator.EnterAsync();

        var erase = facade.DeleteLocalDataAsync();
        Assert.Equal(1, rates.ClearCalls);
        Assert.Equal(0, backup.EraseCalls);
        Assert.False(erase.IsCompleted);
        await lease.DisposeAsync();
        await erase.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, backup.EraseCalls);
    }

    [Fact]
    public async Task Erase_StorageFailureRetainsFinancialData()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var backup = new BackupProbe();
        var rates = new RateProbe { Result = Status(LiveExchangeRateError.SecureStorageUnavailable) };
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => backup).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);

        var error = await Assert.ThrowsAsync<BackupException>(() =>
            new BackupServiceFacade(runner, rates).DeleteLocalDataAsync());
        Assert.Equal(BackupFailureReason.ProviderSettingsCleanupFailed, error.Reason);
        Assert.Equal(0, backup.EraseCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownProtectedConfiguration_CannotApproveRestoreOrErase(bool erase)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var backup = new BackupProbe();
        var rates = new RateProbe
        {
            Result = Status(LiveExchangeRateError.ConfigurationLoading) with { IsConfigurationLoaded = false },
        };
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => backup).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        var facade = new BackupServiceFacade(runner, rates);
        using var source = new MemoryStream();

        var error = await Assert.ThrowsAsync<BackupException>(async () =>
        {
            if (erase) await facade.DeleteLocalDataAsync();
            else await facade.ImportAsync(source, "synthetic-recovery");
        });

        Assert.Equal(BackupFailureReason.ProviderSettingsCleanupFailed, error.Reason);
        Assert.Equal(0, backup.EraseCalls);
        Assert.Equal(0, backup.ImportCalls);
    }

    [Fact]
    public async Task UnknownProtectedConfiguration_CannotApprovePreferenceReset()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var reset = new ResetProbe();
        var rates = new RateProbe
        {
            Result = Status(LiveExchangeRateError.ConfigurationLoading) with { IsConfigurationLoaded = false },
        };
        await using var provider = new ServiceCollection()
            .AddScoped<IUserPreferenceResetService>(_ => reset).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new UserPreferenceResetServiceFacade(runner, rates).ResetAsync());

        Assert.Equal(0, reset.Calls);
    }

    [Fact]
    public async Task Erase_DatabaseFailureAfterProviderCleanupDoesNotClaimCrossStoreRollback()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var backup = new BackupProbe { EraseFailure = new InvalidOperationException("Synthetic database failure.") };
        var rates = new RateProbe();
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => backup).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new BackupServiceFacade(runner, rates).DeleteLocalDataAsync());

        Assert.Equal(1, rates.ClearCalls);
        Assert.Equal(1, backup.EraseCalls);
        Assert.Empty(rates.EnableArguments);
        Assert.Equal(0, rates.RemoveCalls);
    }

    [Fact]
    public async Task Erase_ProfileChangesDuringProviderCleanup_DoNotResolveReplacementDatabase()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var resolutions = 0;
        var rates = new RateProbe
        {
            BeforeClearCompletes = () => coordinator.InvalidateLifecycle(),
        };
        await using var provider = new ServiceCollection().AddScoped<IBackupService>(_ =>
        {
            resolutions++;
            return new BackupProbe();
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new BackupServiceFacade(runner, rates).DeleteLocalDataAsync());
        Assert.Equal(1, rates.ClearCalls);
        Assert.Equal(0, resolutions);
    }

    [Fact]
    public async Task Restore_DisablesDeviceConsentWithoutRemovingKeyOrCache()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var backup = new BackupProbe();
        var rates = new RateProbe();
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => backup).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        using var source = new MemoryStream();

        await new BackupServiceFacade(runner, rates).ImportAsync(source, "synthetic-recovery");
        Assert.Equal(new[] { false }, rates.EnableArguments);
        Assert.Equal(0, rates.ClearCalls);
        Assert.Equal(0, rates.RemoveCalls);
        Assert.Equal(1, backup.ImportCalls);
    }

    [Fact]
    public async Task Restore_CannotMutateDatabaseWhenConsentDisableFails()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var backup = new BackupProbe();
        var rates = new RateProbe { Result = Status(LiveExchangeRateError.SecureStorageUnavailable) };
        await using var provider = new ServiceCollection()
            .AddScoped<IBackupService>(_ => backup).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        using var source = new MemoryStream();

        var error = await Assert.ThrowsAsync<BackupException>(() =>
            new BackupServiceFacade(runner, rates).ImportAsync(source, "synthetic-recovery"));
        Assert.Equal(BackupFailureReason.ProviderSettingsCleanupFailed, error.Reason);
        Assert.Equal(0, backup.ImportCalls);
    }

    [Fact]
    public async Task PreferenceReset_DisablesRatesBeforeLocalResetAndKeepsOriginalOwnership()
    {
        var coordinator = new LocalDataOperationCoordinator();
        var reset = new ResetProbe();
        var rates = new RateProbe { BeforeEnableCompletes = () => coordinator.InvalidateLifecycle() };
        await using var provider = new ServiceCollection()
            .AddScoped<IUserPreferenceResetService>(_ => reset).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new UserPreferenceResetServiceFacade(runner, rates).ResetAsync());
        Assert.Equal(new[] { false }, rates.EnableArguments);
        Assert.Equal(0, rates.ClearCalls);
        Assert.Equal(0, reset.Calls);
    }

    [Theory]
    [InlineData("restore")]
    [InlineData("erase")]
    [InlineData("reset")]
    public async Task Original_first_provider_invalidation_refuses_the_following_gateway_effect(string action)
    {
        var coordinator = new LocalDataOperationCoordinator();
        var rates = new RateProbe
        {
            BeforeClearCompletes = coordinator.InvalidateLifecycle,
            BeforeEnableCompletes = coordinator.InvalidateLifecycle,
        };
        var storage = new GatewayTestStorage();
        var gateway = new OptionalGatewayConnectionService(storage, new GatewayTestClient(), TimeProvider.System, coordinator);
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator);
        await using var source = new MemoryStream();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            if (action == "reset")
                await new UserPreferenceResetServiceFacade(runner, rates, gateway).ResetAsync();
            else if (action == "erase")
                await new BackupServiceFacade(runner, rates, gateway).DeleteLocalDataAsync();
            else
                await new BackupServiceFacade(runner, rates, gateway).ImportAsync(source, "synthetic-recovery");
        });
        Assert.Equal(0, storage.Reads);
        Assert.Equal(0, storage.Writes);
        Assert.Equal(0, storage.Removals);
    }

    [Theory]
    [InlineData("null-source")]
    [InlineData("unreadable-source")]
    [InlineData("null-password")]
    [InlineData("empty-password")]
    public async Task Restore_InvalidArgumentsRefuseBeforeProvidersOrBackend(string input)
    {
        var coordinator = new LocalDataOperationCoordinator();
        using var work = new AppWorkLifetime();
        var backup = new BackupProbe();
        var rates = new RateProbe();
        var gateway = new ImportGatewayProbe();
        var resolutions = 0;
        await using var provider = new ServiceCollection().AddScoped<IBackupService>(_ =>
        {
            resolutions++;
            return backup;
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator, work);
        var facade = new BackupServiceFacade(runner, rates, gateway);
        using var ownedSource = new ImportValidationStream(input != "unreadable-source");
        var source = input == "null-source" ? null : ownedSource;
        var password = input == "null-password" ? null : input == "empty-password" ? string.Empty : "synthetic-recovery";

        try
        {
            // Direct invocation must return the original facade task, even for bad arguments.
            var original = facade.ImportAsync(source!, password!);
            Assert.NotNull(original);
            if (input == "null-source")
            {
                var failure = await Assert.ThrowsAsync<ArgumentNullException>(() => original);
                Assert.Equal("source", failure.ParamName);
            }
            else if (input == "unreadable-source")
            {
                var failure = await Assert.ThrowsAsync<ArgumentException>(() => original);
                Assert.Equal("source", failure.ParamName);
            }
            else
            {
                var failure = await Assert.ThrowsAsync<BackupException>(() => original);
                Assert.Equal(BackupFailureReason.AuthenticationFailed, failure.Reason);
            }

            Assert.True(original.IsFaulted);
            Assert.Empty(rates.EnableArguments);
            Assert.Equal(0, rates.ClearCalls);
            Assert.Equal(0, rates.RemoveCalls);
            Assert.Equal(0, gateway.DisableCalls);
            Assert.Equal(0, resolutions);
            Assert.Equal(0, backup.ImportCalls);
            Assert.Equal(0, ownedSource.ReadCalls);
        }
        finally
        {
            var quiescence = work.CloseAdmission();
            var stop = work.RequestStop();
            await stop;
            await quiescence;
        }
    }

    [Fact]
    public async Task Restore_ReadabilityCallbackCannotRenewTheCapturedGeneration()
    {
        var coordinator = new LocalDataOperationCoordinator();
        using var work = new AppWorkLifetime();
        var backup = new BackupProbe();
        var rates = new RateProbe();
        var gateway = new ImportGatewayProbe();
        var resolutions = 0;
        await using var provider = new ServiceCollection().AddScoped<IBackupService>(_ =>
        {
            resolutions++;
            return backup;
        }).BuildServiceProvider();
        var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(), coordinator, work);
        var facade = new BackupServiceFacade(runner, rates, gateway);
        using var source = new ImportValidationStream(true, coordinator.InvalidateLifecycle);

        try
        {
            var original = facade.ImportAsync(source, "synthetic-recovery");
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => original);

            Assert.True(source.ReadabilityObserved);
            Assert.True(original.IsCanceled);
            Assert.Empty(rates.EnableArguments);
            Assert.Equal(0, rates.ClearCalls);
            Assert.Equal(0, rates.RemoveCalls);
            Assert.Equal(0, gateway.DisableCalls);
            Assert.Equal(0, resolutions);
            Assert.Equal(0, backup.ImportCalls);
            Assert.Equal(0, source.ReadCalls);
        }
        finally
        {
            var quiescence = work.CloseAdmission();
            var stop = work.RequestStop();
            await stop;
            await quiescence;
        }
    }

    private sealed class ImportValidationStream(bool readable, Action? onCanRead = null) : Stream
    {
        public bool ReadabilityObserved { get; private set; }
        public int ReadCalls { get; private set; }
        public override bool CanRead
        {
            get
            {
                ReadabilityObserved = true;
                onCanRead?.Invoke();
                return readable;
            }
        }
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            ReadCalls++;
            throw new InvalidOperationException("No backup read may enter for these refusals.");
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ImportGatewayProbe : IOptionalGatewayConnectionService
    {
        public event EventHandler? StateChanged { add { } remove { } }
        public int DisableCalls { get; private set; }
        public GatewayConnectionStatusDto GetCachedStatus() => throw new NotSupportedException();
        public Task<GatewayConnectionStatusDto> LoadConfigurationAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GatewayConnectionStatusDto> SaveConfigurationAsync(string baseAddress, string accessToken, bool consentEnabled, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GatewayConnectionStatusDto> CheckCapabilitiesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<GatewayConnectionStatusDto> DisableAsync(CancellationToken ct = default)
        {
            DisableCalls++;
            return Task.FromResult(new GatewayConnectionStatusDto(GatewayConfigurationKnowledge.Loaded,
                GatewayConnectionState.Disabled, true, false, true, null, [], GatewayConnectionError.None));
        }
        public Task<GatewayConnectionStatusDto> ForgetAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public void CancelPendingCheck() => throw new NotSupportedException();
    }

    private static LiveExchangeRateStatusDto Status(LiveExchangeRateError error = LiveExchangeRateError.None)
        => new(false, false, null, null, null, false,
            ImmutableArray<LiveExchangeRateQuoteDto>.Empty, error, false,
            LiveExchangeRateKeyValidationState.NotConfigured, null);

    private sealed class RateProbe : ILiveExchangeRateService
    {
        public event EventHandler? ConfigurationStateChanged { add { } remove { } }
        public LiveExchangeRateStatusDto GetCachedStatus() => Result;
        public LiveExchangeRateStatusDto Result { get; init; } = Status();
        public Action? BeforeClearCompletes { get; init; }
        public Action? BeforeEnableCompletes { get; init; }
        public int ClearCalls { get; private set; }
        public int RemoveCalls { get; private set; }
        public List<bool> EnableArguments { get; } = [];
        public Task<LiveExchangeRateStatusDto> GetStatusAsync(CancellationToken ct = default)
            => Task.FromResult(Result);
        public Task<LiveExchangeRateStatusDto> ReplaceApiKeyAsync(string apiKey, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<LiveExchangeRateStatusDto> SetEnabledAsync(bool enabled, CancellationToken ct = default)
        {
            EnableArguments.Add(enabled);
            BeforeEnableCompletes?.Invoke();
            return Task.FromResult(Result);
        }
        public Task<LiveExchangeRateStatusDto> RemoveApiKeyAsync(CancellationToken ct = default)
        {
            RemoveCalls++;
            return Task.FromResult(Result);
        }
        public Task<LiveExchangeRateStatusDto> ClearLocalConfigurationAsync(CancellationToken ct = default)
        {
            ClearCalls++;
            BeforeClearCompletes?.Invoke();
            return Task.FromResult(Result);
        }
        public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class BackupProbe : IBackupService
    {
        public Exception? EraseFailure { get; init; }
        public int EraseCalls { get; private set; }
        public int ImportCalls { get; private set; }
        public Task DeleteLocalDataAsync(CancellationToken ct = default)
        {
            EraseCalls++;
            return EraseFailure is null ? Task.CompletedTask : Task.FromException(EraseFailure);
        }
        public Task<BackupMetadata> ImportAsync(Stream source, string recoveryPassword, CancellationToken ct = default)
        {
            ImportCalls++;
            return Task.FromResult(new BackupMetadata(1, DateTimeOffset.UnixEpoch, "audit", "audit", 0));
        }
        public Task<BackupMetadata> ExportAsync(Stream destination, string recoveryPassword, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<BackupMetadata> ReadMetadataAsync(Stream source, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default)
            => Task.FromResult(0L);
    }

    private sealed class ResetProbe : IUserPreferenceResetService
    {
        public int Calls { get; private set; }
        public Task ResetAsync(CancellationToken ct = default)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }
}
