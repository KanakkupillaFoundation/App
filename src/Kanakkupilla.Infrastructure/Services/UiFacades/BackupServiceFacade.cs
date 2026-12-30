using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class BackupServiceFacade(
    ScopedDataOperationRunner runner,
    ILiveExchangeRateService? liveExchangeRates = null,
    IOptionalGatewayConnectionService? gatewayConnection = null) : IBackupService
{
    public Task<BackupMetadata> ExportAsync(Stream destination, string recoveryPassword, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IBackupService, BackupMetadata>(
            (service, operationCt) => service.ExportAsync(destination, recoveryPassword, operationCt), ct);

    public Task<BackupMetadata> ReadMetadataAsync(Stream source, CancellationToken ct = default)
        => runner.RunAsync<IBackupService, BackupMetadata>(
            (service, operationCt) => service.ReadMetadataAsync(source, operationCt), ct);

    public Task<BackupMetadata> ImportAsync(Stream source, string recoveryPassword, CancellationToken ct = default)
        => runner.RunPreludeAsync(token => ImportCoreAsync(source, recoveryPassword, token), ct);

    private async Task<BackupMetadata> ImportCoreAsync(Stream source, string recoveryPassword, CancellationToken ct)
    {
        var generation = runner.Generation;
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
            throw new ArgumentException("The backup source must be readable.", nameof(source));
        if (string.IsNullOrEmpty(recoveryPassword))
            throw new BackupException(
                BackupFailureReason.AuthenticationFailed,
                "Enter the recovery password for this backup.");

        if (liveExchangeRates is not null)
        {
            runner.VerifyOriginalPrelude(generation, ct);
            // Restored data cannot inherit optional network consent. Secure storage
            // is separate from the database and must not wait behind its data gate.
            var status = await liveExchangeRates.SetEnabledAsync(false, ct).ConfigureAwait(false);
            if (!status.IsConfigurationLoaded || status.Error == LiveExchangeRateError.SecureStorageUnavailable || status.Enabled)
                throw new BackupException(BackupFailureReason.ProviderSettingsCleanupFailed,
                    "Exchange-rate updates could not be disabled. The backup was not restored.");
        }
        if (gatewayConnection is not null)
        {
            runner.VerifyOriginalPrelude(generation, ct);
            var status = await gatewayConnection.DisableAsync(ct).ConfigureAwait(false);
            if (!status.IsConfigurationLoaded || status.Error != GatewayConnectionError.None || status.ConsentEnabled)
                throw new BackupException(BackupFailureReason.ProviderSettingsCleanupFailed,
                    "Gateway consent could not be disabled. The backup was not restored.");
        }
        return await runner.RunForCurrentLifecycleAsync<IBackupService, BackupMetadata>(
            (service, operationCt) => service.ImportAsync(source, recoveryPassword, operationCt),
            ct, generation).ConfigureAwait(false);
    }

    public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default)
        => runner.RunAsync<IBackupService, long>(
            (service, operationCt) => service.GetDatabaseSizeAsync(operationCt), ct);

    public Task DeleteLocalDataAsync(CancellationToken ct = default)
        => runner.RunPreludeAsync(token => DeleteLocalDataCoreAsync(token), ct);

    private async Task DeleteLocalDataCoreAsync(CancellationToken ct)
    {
        var generation = runner.Generation;
        if (liveExchangeRates is not null)
        {
            runner.VerifyOriginalPrelude(generation, ct);
            // Clear first to invalidate in-flight HTTP before a database operation
            // can wait for the gate. A failed secure-storage erase retains the ledger.
            var status = await liveExchangeRates.ClearLocalConfigurationAsync(ct).ConfigureAwait(false);
            if (!status.IsConfigurationLoaded || status.Error == LiveExchangeRateError.SecureStorageUnavailable
                || status.Enabled || status.HasApiKey || status.HasCachedRates)
                throw new BackupException(BackupFailureReason.ProviderSettingsCleanupFailed,
                    "Exchange-rate settings could not be removed. Local financial data was not erased.");
        }
        if (gatewayConnection is not null)
        {
            runner.VerifyOriginalPrelude(generation, ct);
            var status = await gatewayConnection.ForgetAsync(ct).ConfigureAwait(false);
            if (!status.IsConfigurationLoaded || status.Error != GatewayConnectionError.None
                || status.ConsentEnabled || status.HasConfiguration || status.HasAccessToken)
                throw new BackupException(BackupFailureReason.ProviderSettingsCleanupFailed,
                    "Gateway settings could not be removed. Local financial data was not erased.");
        }
        await runner.RunForCurrentLifecycleAsync<IBackupService>(
            (service, operationCt) => service.DeleteLocalDataAsync(operationCt),
            ct, generation).ConfigureAwait(false);
    }
}
