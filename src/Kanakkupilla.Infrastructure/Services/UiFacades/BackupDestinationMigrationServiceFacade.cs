using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation backup destination switch or immediate backup in its own coordinated scope.</summary>
public sealed class BackupDestinationMigrationServiceFacade(
    ScopedDataOperationRunner runner) : IBackupDestinationMigrationService
{
    public Task<AppBackupSwitchOutcome> SwitchBackupDestinationAsync(
        AppBackupSwitchRequest request,
        IProgress<AppBackupMigrationProgress>? progress = null,
        CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IBackupDestinationMigrationService, AppBackupSwitchOutcome>(
            (service, operationCt) => service.SwitchBackupDestinationAsync(request, progress, operationCt),
            ct);

    public Task<AppBackupSwitchOutcome> RunBackupNowAsync(CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IBackupDestinationMigrationService, AppBackupSwitchOutcome>(
            (service, operationCt) => service.RunBackupNowAsync(operationCt),
            ct);

    public Task<AppBackupMetadataSummary> ReadCurrentBackupMetadataAsync(CancellationToken ct = default)
        => runner.RunAsync<IBackupDestinationMigrationService, AppBackupMetadataSummary>(
            (service, operationCt) => service.ReadCurrentBackupMetadataAsync(operationCt),
            ct);

    public Task<int> RecoverInterruptedMigrationAsync(CancellationToken ct = default)
        => runner.RunAsync<IBackupDestinationMigrationService, int>(
            (service, operationCt) => service.RecoverInterruptedMigrationAsync(operationCt),
            ct);
}
