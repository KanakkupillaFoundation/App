using Avalonia.Platform.Storage;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

public sealed class NativeDocumentSessionTests
{
    private static readonly UserFilePickerRequest Picker = new("Choose file", "audit.csv", "CSV", "csv", "text/csv", "public.data");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativePicker_ReturnsHandleOnlyAfterCurrentPinUnlock(bool save)
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var service = fixture.CreateFileService(() =>
        {
            fixture.Lifecycle.OnBackgrounded();
            return file;
        });

        var pending = save ? service.SaveFileAsync(Picker) : service.OpenFileAsync(Picker);
        var authentication = Assert.IsType<LockViewModel>(fixture.Navigation.CurrentView);
        Assert.False(pending.IsCompleted);
        Assert.False(fixture.LockState.IsUnlocked);
        Assert.False(fixture.Navigation.CanGoBack);
        Assert.False(fixture.Navigation.TryHandleBackRequest());
        Assert.Equal(0, fixture.Owner.Departures);
        Assert.Equal(0, fixture.Invalidations);
        Assert.Equal(1, fixture.PreviewInvalidations);

        authentication.Pin = "9999";
        await authentication.UnlockCommand.ExecuteAsync(null);
        Assert.False(pending.IsCompleted);
        Assert.Same(authentication, fixture.Navigation.CurrentView);
        Assert.Contains("Incorrect PIN", authentication.StatusText);

        authentication.Pin = "1234";
        await authentication.UnlockCommand.ExecuteAsync(null);
        using var selected = await pending;
        Assert.NotNull(selected);
        Assert.Equal("audit.csv", selected.Name);
        Assert.Same(fixture.Owner, fixture.Navigation.CurrentView);
        Assert.Equal(1, fixture.Owner.Arrivals);
        Assert.Equal(0, fixture.Owner.Departures);
        Assert.Equal(0, fixture.Disposals);
        Assert.Equal(0, fixture.StreamOpens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackgroundingAuthentication_CancelsVisitAndDisposesLateHandle(bool save)
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var service = fixture.CreateFileService(() => { fixture.Lifecycle.OnBackgrounded(); return file; });
        var pending = save ? service.SaveFileAsync(Picker) : service.OpenFileAsync(Picker);
        var authentication = fixture.Navigation.CurrentView;

        fixture.Lifecycle.OnBackgrounded();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Same(authentication, fixture.Navigation.CurrentView);
        Assert.Equal(1, fixture.Owner.Departures);
        Assert.Equal(1, fixture.Invalidations);
        Assert.False(fixture.LockState.IsUnlocked);
        Assert.Equal(1, fixture.Disposals);
        Assert.Equal(0, fixture.StreamOpens);
        Assert.False(fixture.Navigation.CanGoBack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DataReplacement_RejectsPreviouslySelectedDocument(bool save)
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var service = fixture.CreateFileService(() => { fixture.Lifecycle.OnBackgrounded(); return file; });
        var pending = save ? service.SaveFileAsync(Picker) : service.OpenFileAsync(Picker);
        fixture.Generation++;
        fixture.LockState.Unlock();

        Assert.False(fixture.Session.TryResumeAfterUnlock());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, fixture.Disposals);
        Assert.Equal(1, fixture.Owner.Departures);
        Assert.IsType<LockViewModel>(fixture.Navigation.CurrentView);
        Assert.False(fixture.Navigation.CanGoBack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CallerCancellation_RejectsNativeHandleWithoutOpeningIt(bool save)
    {
        using var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        var file = fixture.CreateFile();
        var service = fixture.CreateFileService(() => { fixture.Lifecycle.OnBackgrounded(); return file; });
        var pending = save ? service.SaveFileAsync(Picker, cancellation.Token) : service.OpenFileAsync(Picker, cancellation.Token);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, fixture.Disposals);
        Assert.Equal(1, fixture.Owner.Departures);
        Assert.Equal(0, fixture.StreamOpens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledNativePicker_ResumesOriginalVisitAfterUnlock(bool save)
    {
        using var fixture = new Fixture();
        var service = fixture.CreateFileService(() => { fixture.Lifecycle.OnBackgrounded(); return null; });
        var pending = save ? service.SaveFileAsync(Picker) : service.OpenFileAsync(Picker);
        var authentication = Assert.IsType<LockViewModel>(fixture.Navigation.CurrentView);
        authentication.Pin = "1234";

        await authentication.UnlockCommand.ExecuteAsync(null);

        Assert.Null(await pending);
        Assert.Same(fixture.Owner, fixture.Navigation.CurrentView);
        Assert.Equal(0, fixture.Owner.Departures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledPin_DocumentRequestRemainsOwnedWithoutAuthentication(bool save)
    {
        using var fixture = new Fixture(pin: false);
        var file = fixture.CreateFile();
        var service = fixture.CreateFileService(() => { fixture.Lifecycle.OnBackgrounded(); return file; });

        using var selected = await (save ? service.SaveFileAsync(Picker) : service.OpenFileAsync(Picker));

        Assert.NotNull(selected);
        Assert.Same(fixture.Owner, fixture.Navigation.CurrentView);
        Assert.True(fixture.LockState.IsUnlocked);
        Assert.Equal(0, fixture.Invalidations);
        Assert.Equal(1, fixture.PreviewInvalidations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProviderWithoutActivityTransition_DoesNotAddAuthentication(bool save)
    {
        using var fixture = new Fixture();
        var file = fixture.CreateFile();
        var service = fixture.CreateFileService(() => file);

        using var selected = await (save ? service.SaveFileAsync(Picker) : service.OpenFileAsync(Picker));

        Assert.NotNull(selected);
        Assert.Same(fixture.Owner, fixture.Navigation.CurrentView);
        Assert.True(fixture.LockState.IsUnlocked);
        Assert.Equal(0, fixture.Invalidations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProviderFailure_ReleasesNativeRequestSlot(bool save)
    {
        using var fixture = new Fixture();
        var service = fixture.CreateFileService(() => throw new IOException("Native provider unavailable."));

        await Assert.ThrowsAsync<IOException>(() => save ? service.SaveFileAsync(Picker) : service.OpenFileAsync(Picker));

        using var next = fixture.Session.Begin();
        Assert.Same(fixture.Owner, fixture.Navigation.CurrentView);
        Assert.Equal(0, fixture.Owner.Departures);
    }

    [Fact]
    public async Task OtherPlatforms_RetainOrdinaryBackgroundInvalidation()
    {
        using var fixture = new Fixture(enabled: false);
        using var request = fixture.Session.Begin();

        fixture.Lifecycle.OnBackgrounded();

        Assert.Equal(1, fixture.Owner.Departures);
        Assert.True(fixture.Invalidations > 0);
        Assert.IsType<LockViewModel>(fixture.Navigation.CurrentView);
        Assert.False(fixture.LockState.IsUnlocked);
        await request.WaitForAccessAsync();
    }

    [Fact]
    public void ConcurrentPicker_IsRejectedUntilCanceledNativeRequestReturns()
    {
        using var fixture = new Fixture();
        var request = fixture.Session.Begin();
        fixture.Session.Cancel();

        Assert.Throws<InvalidOperationException>(() => fixture.Session.Begin());

        request.Dispose();
        using var replacement = fixture.Session.Begin();
    }

    [Fact]
    public async Task NavigationAway_CancelsOriginalDocumentVisit()
    {
        using var fixture = new Fixture();
        using var request = fixture.Session.Begin();
        fixture.Lifecycle.OnBackgrounded();

        fixture.Navigation.NavigateAndClear<OnboardingViewModel>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitForAccessAsync());
        Assert.Equal(1, fixture.Owner.Departures);
        Assert.IsType<RecordingOnboarding>(fixture.Navigation.CurrentView);
        Assert.False(fixture.Session.TryResumeAfterUnlock());
    }

    [Fact]
    public async Task LateAuthentication_AfterSecondBackgroundCannotReleaseDocument()
    {
        using var fixture = new Fixture();
        using var request = fixture.Session.Begin();
        fixture.Lifecycle.OnBackgrounded();
        var authentication = Assert.IsType<LockViewModel>(fixture.Navigation.CurrentView);
        var verification = new TaskCompletionSource<PinVerificationResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Setup.Verification = verification.Task;
        authentication.Pin = "1234";
        var pending = authentication.UnlockCommand.ExecuteAsync(null);

        fixture.Lifecycle.OnBackgrounded();
        verification.SetResult(new(true, false, 0, 0));
        await pending;

        Assert.False(fixture.LockState.IsUnlocked);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitForAccessAsync());
        Assert.Equal(1, fixture.Owner.Departures);
    }

    [Fact]
    public async Task Resume_RestoresOriginalBackStackWithoutReloadingOwner()
    {
        using var fixture = new Fixture();
        var detail = new RecordingViewModel();
        fixture.Navigation.NavigateTo(detail);
        using var request = fixture.Session.Begin();
        fixture.Lifecycle.OnBackgrounded();
        fixture.LockState.Unlock();

        Assert.True(fixture.Session.TryResumeAfterUnlock());
        await request.WaitForAccessAsync();
        request.Dispose();

        Assert.Same(detail, fixture.Navigation.CurrentView);
        Assert.Equal(1, detail.Arrivals);
        Assert.Equal(0, detail.Departures);
        Assert.True(fixture.Navigation.TryGoBack());
        Assert.Same(fixture.Owner, fixture.Navigation.CurrentView);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _services;
        public AppLockState LockState { get; } = new(TimeProvider.System);
        public RecordingViewModel Owner { get; } = new();
        public NavigationService Navigation { get; }
        public NativeDocumentSession Session { get; }
        public AppLifecycleCoordinator Lifecycle { get; }
        public DocumentSetup Setup { get; } = new();
        public long Generation { get; set; } = 1;
        public int Invalidations { get; private set; }
        public int PreviewInvalidations { get; private set; }
        public int Disposals { get; private set; }
        public int StreamOpens { get; private set; }

        public Fixture(bool pin = true, bool enabled = true)
        {
            LockState.Configure(pin);
            LockState.Unlock();
            var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) => method.Name switch
            {
                "get_Generation" => Generation,
                nameof(ILocalDataOperationCoordinator.InvalidateLifecycle) => Invalidate(),
                _ => throw new NotSupportedException(method.Name),
            });
            object? Invalidate() { Generation++; Invalidations++; return null; }
            var previews = RecordingServiceProxy.Create<IStatementImportPreviewLifetime>((_, _) =>
            { PreviewInvalidations++; return null; });
            var registrations = new ServiceCollection();
            registrations.AddTransient<LockViewModel>(_ => new LockViewModel(Setup,
                new UnavailableBiometricUnlockService(), LockState,
                Navigation ?? throw new InvalidOperationException("Initialize navigation first."),
                new NullAppReadinessReporter(), localDataOperations: operations,
                nativeDocumentSession: Session ?? throw new InvalidOperationException("Initialize document session first.")));
            registrations.AddTransient<OnboardingViewModel>(_ => new RecordingOnboarding());
            _services = registrations.BuildServiceProvider();
            Navigation = new NavigationService(_services, NullLogger<NavigationService>.Instance, LockState);
            Session = new NativeDocumentSession(Navigation, LockState, operations, enabled);
            Lifecycle = new AppLifecycleCoordinator(LockState, Navigation, previewLifetime: previews,
                localDataOperations: operations, nativeDocumentSession: Session);
            Navigation.NavigateTo(Owner);
        }

        public IStorageFile CreateFile() => RecordingServiceProxy.Create<IStorageFile>((method, _) => method.Name switch
        {
            "get_Name" => "audit.csv",
            "Dispose" => DisposeFile(),
            nameof(IStorageFile.OpenReadAsync) or nameof(IStorageFile.OpenWriteAsync) => OpenStream(),
            _ => throw new NotSupportedException(method.Name),
        });
        private object? DisposeFile() { Disposals++; return null; }
        private Task<Stream> OpenStream() { StreamOpens++; return Task.FromResult<Stream>(new MemoryStream()); }

        public AvaloniaUserFileService CreateFileService(Func<IStorageFile?> select)
        {
            var provider = RecordingServiceProxy.Create<IStorageProvider>((method, _) => method.Name switch
            {
                "get_CanSave" or "get_CanOpen" => true,
                nameof(IStorageProvider.SaveFilePickerAsync) => Task.FromResult(select()),
                nameof(IStorageProvider.OpenFilePickerAsync) => Task.FromResult<IReadOnlyList<IStorageFile>>(select() is { } file ? [file] : []),
                _ => throw new NotSupportedException(method.Name),
            });
            return new AvaloniaUserFileService(() => provider, nativeDocumentSession: Session);
        }
        public void Dispose() { Session.Cancel(); _services.Dispose(); }
    }

    private sealed class DocumentSetup : SetupServiceStub
    {
        public Task<PinVerificationResultDto>? Verification { get; set; }
        public override Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default)
            => Task.FromResult(new SecuritySettingsDto(true, false, true));
        public override Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default)
            => Verification ?? Task.FromResult(new PinVerificationResultDto(pin == "1234", false, 0, 0));
        public override Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
            => Task.FromResult(new PhaseOneSetupStatusDto(true, true, 1, 0, 0, 0, 0, 0, SetupState.Completed));
    }

    private sealed class RecordingViewModel : ViewModelBase
    {
        public int Arrivals { get; private set; }
        public int Departures { get; private set; }
        public override Task OnNavigatedToAsync() { Arrivals++; return Task.CompletedTask; }
        public override Task OnNavigatedFromAsync() { Departures++; return Task.CompletedTask; }
    }

    private sealed class RecordingOnboarding() : OnboardingViewModel(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!)
    {
        public override Task OnNavigatedToAsync() => Task.CompletedTask;
        public override Task OnNavigatedFromAsync() => Task.CompletedTask;
    }
}
