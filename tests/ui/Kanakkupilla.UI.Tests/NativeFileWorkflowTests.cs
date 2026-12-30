using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class NativeFileWorkflowTests
{
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(
        new DateTimeOffset(2026, 7, 18, 12, 30, 0, TimeSpan.Zero));

    [Fact]
    public async Task CreateBackup_WhenNativePickerIsCanceled_DoesNotExport()
    {
        var backupService = new RecordingBackupService();
        var fileService = new CancelingFileService();
        var viewModel = new SettingsViewModel(
            null!,
            null!,
            backupService,
            null!,
            fileService,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            _timeProvider,
            null!)
        {
            BackupRecoveryPassword = "correct horse battery staple",
            BackupRecoveryPasswordConfirmation = "correct horse battery staple",
        };

        await viewModel.CreateBackupCommand.ExecuteAsync(null);

        Assert.False(backupService.ExportWasCalled);
        Assert.Equal("kpbackup", fileService.LastSaveRequest?.Extension);
        Assert.Equal(UserFilePurpose.BackupSave, fileService.LastSaveRequest?.Purpose);
        Assert.Contains("canceled", viewModel.BackupStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ChooseBackup_WhenNativePickerIsCanceled_DoesNotReadOrRestore()
    {
        var backupService = new RecordingBackupService();
        var fileService = new CancelingFileService();
        var viewModel = new SettingsViewModel(
            null!,
            null!,
            backupService,
            null!,
            fileService,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            _timeProvider,
            null!);

        await viewModel.RestoreLatestBackupCommand.ExecuteAsync(null);

        Assert.False(backupService.ReadMetadataWasCalled);
        Assert.False(backupService.ImportWasCalled);
        Assert.False(viewModel.IsRestorePending);
        Assert.Equal("kpbackup", fileService.LastOpenRequest?.Extension);
        Assert.Equal(UserFilePurpose.BackupRestore, fileService.LastOpenRequest?.Purpose);
    }

    [Fact]
    public async Task ExportPersonalData_RequiresPlaintextConfirmationAndHonorsPickerCancellation()
    {
        var backupService = new RecordingBackupService();
        var personalDataExport = new RecordingPersonalDataExportService();
        var fileService = new CancelingFileService();
        var viewModel = new SettingsViewModel(
            null!,
            null!,
            backupService,
            personalDataExport,
            fileService,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            _timeProvider,
            null!);

        await viewModel.ExportPersonalDataCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsExportPersonalDataPending);
        Assert.Null(fileService.LastSaveRequest);
        Assert.Contains("not encrypted", viewModel.BackupStatus, StringComparison.OrdinalIgnoreCase);

        await viewModel.ExportPersonalDataCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsExportPersonalDataPending);
        Assert.False(personalDataExport.ExportWasCalled);
        Assert.Equal("json", fileService.LastSaveRequest?.Extension);
        Assert.Equal(UserFilePurpose.PersonalDataExport, fileService.LastSaveRequest?.Purpose);
        Assert.Contains("canceled", viewModel.BackupStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportReport_WhenNativePickerIsCanceled_DoesNotRunExporter()
    {
        var fileService = new CancelingFileService();
        var viewModel = new ReportsViewModel(
            null!,
            null!,
            null!,
            fileService,
            _timeProvider);

        await viewModel.ExportPdfCommand.ExecuteAsync(null);

        Assert.Equal("pdf", fileService.LastSaveRequest?.Extension);
        Assert.Equal(UserFilePurpose.ReportExport, fileService.LastSaveRequest?.Purpose);
        Assert.Contains("canceled", viewModel.ExportStatus, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class RecordingBackupService : IBackupService
    {
        public bool ExportWasCalled { get; private set; }
        public bool ReadMetadataWasCalled { get; private set; }
        public bool ImportWasCalled { get; private set; }

        public Task<BackupMetadata> ExportAsync(
            Stream destination,
            string recoveryPassword,
            CancellationToken ct = default)
        {
            ExportWasCalled = true;
            return Task.FromResult(CreateMetadata());
        }

        public Task<BackupMetadata> ReadMetadataAsync(
            Stream source,
            CancellationToken ct = default)
        {
            ReadMetadataWasCalled = true;
            return Task.FromResult(CreateMetadata());
        }

        public Task<BackupMetadata> ImportAsync(
            Stream source,
            string recoveryPassword,
            CancellationToken ct = default)
        {
            ImportWasCalled = true;
            return Task.FromResult(CreateMetadata());
        }

        public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default)
            => Task.FromResult(0L);

        public Task DeleteLocalDataAsync(CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class RecordingPersonalDataExportService : IPersonalDataExportService
    {
        public bool ExportWasCalled { get; private set; }

        public Task<PersonalDataExportMetadata> ExportJsonAsync(
            Stream destination,
            CancellationToken ct = default)
        {
            ExportWasCalled = true;
            return Task.FromResult(new PersonalDataExportMetadata(
                1,
                DateTimeOffset.UnixEpoch,
                "1.0.0",
                0));
        }
    }

    private static BackupMetadata CreateMetadata() => new(
            1,
            DateTimeOffset.UnixEpoch,
            "1.0.0",
            "schema",
            512);

    private sealed class CancelingFileService : IUserFileService
    {
        public UserFilePickerRequest? LastSaveRequest { get; private set; }
        public UserFilePickerRequest? LastOpenRequest { get; private set; }

        public Task<IUserFile?> SaveFileAsync(
            UserFilePickerRequest request,
            CancellationToken ct = default)
        {
            LastSaveRequest = request;
            return Task.FromResult<IUserFile?>(null);
        }

        public Task<IUserFile?> OpenFileAsync(
            UserFilePickerRequest request,
            CancellationToken ct = default)
        {
            LastOpenRequest = request;
            return Task.FromResult<IUserFile?>(null);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
