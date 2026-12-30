using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Modules.Chat;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class LocalAssistantChatHostTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task SharedHostUsesExplicitMaskedRowsAndExistingLocalConfirmation()
    {
        await Run(async () =>
        {
            using var host = new LocalAssistantChatTestHost((input, confirmed, _) =>
                Task.FromResult(new LocalAssistantResultDto("Account needs INR 12345", "accounts", !confirmed, false, false)));
            host.Show();
            await host.Actor.OnNavigatedToAsync();
            host.Actor.InputText = "open accounts";
            await host.Actor.SendCommand.ExecuteAsync(null);
            Assert.Equal(1, host.ServiceCalls);
            Assert.True(host.Actor.HasPendingConfirmation);
            Assert.Equal(0, host.OpenedFeatures);
            host.Window.UpdateLayout();
            var shared = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
            Assert.True(shared.IsPresentationCurrent);
            Assert.Null(shared.Presentation!.ObservedProviderCapabilities);
            Assert.Equal(ChatTextRenderingMode.HostTemplates, shared.Presentation.TextRenderingMode);
            Assert.Null(shared.Presentation.CancelCommand);
            Assert.Null(shared.Presentation.OpenHistoryCommand);
            PrivacyPresentation.SetAreAmountsHidden(host.Window, true);
            var sensitive = host.View.GetVisualDescendants().OfType<SensitiveTextBlock>()
                .Where(control => control.SensitiveText?.Contains("12345", StringComparison.Ordinal) == true).ToArray();
            Assert.NotEmpty(sensitive);
            Assert.All(sensitive, control =>
            {
                Assert.Equal("Amount hidden", control.Text);
                Assert.Equal("Amount hidden", AutomationProperties.GetName(control));
            });
            Assert.Contains(host.View.GetVisualDescendants().OfType<SensitiveTextBlock>(),
                control => control.Text == "Try: open account funding");
            await host.Actor.ConfirmCommand.ExecuteAsync(null);
            Assert.Equal(2, host.ServiceCalls);
            Assert.Equal(("add accounts", true), host.Inputs[1]);
            Assert.Equal(1, host.OpenedFeatures);
        });
    }

    [Fact]
    public async Task RealHelperKnownAddRequiresConfirmationAndOpensExactEditorOnlyOnce()
    {
        await Run(async () =>
        {
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
                throw new InvalidOperationException($"Routing must not enter the plan service: {method.Name}"));
            var assistant = new LocalAssistantService(plan);
            using var host = new LocalAssistantChatTestHost(assistant.HandleAsync);
            host.Show();
            await host.Actor.OnNavigatedToAsync();
            host.Actor.InputText = "add recurring investment";

            await host.Actor.SendCommand.ExecuteAsync(null);

            Assert.Equal(1, host.ServiceCalls);
            Assert.Equal(("add recurring investment", false), host.Inputs[0]);
            Assert.True(host.Actor.HasPendingConfirmation);
            Assert.Equal(FeatureIds.RecurringInvestments, host.Actor.PendingFeatureId);
            Assert.Equal(0, host.OpenedFeatures);
            Assert.Null(host.LastOpenedFeatureId);

            await host.Actor.ConfirmCommand.ExecuteAsync(null);

            Assert.Equal(2, host.ServiceCalls);
            Assert.Equal(("add recurring-investments", true), host.Inputs[1]);
            Assert.False(host.Actor.HasPendingConfirmation);
            Assert.Null(host.Actor.PendingFeatureId);
            Assert.Equal(1, host.OpenedFeatures);
            Assert.Equal(FeatureIds.RecurringInvestments, host.LastOpenedFeatureId);

            await host.Actor.ConfirmCommand.ExecuteAsync(null);

            Assert.Equal(2, host.ServiceCalls);
            Assert.Equal(1, host.OpenedFeatures);
            Assert.Equal(FeatureIds.RecurringInvestments, host.LastOpenedFeatureId);
        });
    }

    [Theory]
    [InlineData("departure")]
    [InlineData("generation")]
    [InlineData("background")]
    [InlineData("lock")]
    public async Task RealHelperPendingAddCannotConfirmAfterOriginalHostBecomesStale(string boundary)
    {
        await Run(async () =>
        {
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
                throw new InvalidOperationException($"Routing must not enter the plan service: {method.Name}"));
            var assistant = new LocalAssistantService(plan);
            using var host = new LocalAssistantChatTestHost(assistant.HandleAsync);
            host.Show();
            await host.Actor.OnNavigatedToAsync();
            host.Actor.InputText = "add recurring investment";
            await host.Actor.SendCommand.ExecuteAsync(null);
            Assert.True(host.Actor.HasPendingConfirmation);
            Assert.Equal(1, host.ServiceCalls);
            Assert.Equal(0, host.OpenedFeatures);
            var shared = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
            var presentation = Assert.IsType<LocalAssistantChatPresentation>(shared.Presentation);
            var staleConfirm = presentation.GuardedConfirmCommand;
            Assert.True(staleConfirm.CanExecute(null));

            switch (boundary)
            {
                case "departure": await host.Actor.OnNavigatedFromAsync(); break;
                case "generation": host.Generation++; break;
                case "background": host.Foreground.OnBackgrounded(); break;
                case "lock": host.Unlocked = false; break;
                default: throw new ArgumentOutOfRangeException(nameof(boundary));
            }

            staleConfirm.Execute(null); // The old advisory true cannot grant current authority.
            await host.Actor.ConfirmCommand.ExecuteAsync(null); // Direct VM path uses the same guard.

            Assert.Equal(1, host.ServiceCalls);
            Assert.Equal(0, host.OpenedFeatures);
            Assert.Null(host.LastOpenedFeatureId);
            Assert.False(host.Actor.HasPendingConfirmation);
            Assert.Null(host.Actor.PendingFeatureId);
        });
    }

    [Fact]
    public async Task InactivityCoordinatorPrecedesUnlockAndDirectCommandCannotUseStaleAdmission()
    {
        await Run(async () =>
        {
            using var host = new LocalAssistantChatTestHost((_, _, _) =>
                throw new InvalidOperationException("Denied commands must not enter the service."));
            host.Show();
            await host.Actor.OnNavigatedToAsync();
            host.Actor.InputText = "top-up 12345";
            var shared = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
            var command = shared.Presentation!.SendCommand!;
            Assert.True(command.CanExecute(null));
            host.Calls.Clear();
            host.OnCheck = () => host.Unlocked = false;
            command.Execute(null); // Execute after the old true CanExecute.
            await host.Actor.SendCommand.ExecuteAsync(null); // Direct VM command also uses host authority.
            Assert.Equal(0, host.ServiceCalls);
            Assert.Contains("check", host.Calls);
            Assert.True(host.Calls.IndexOf("check") < host.Calls.IndexOf("unlock"));
            Assert.Empty(host.Actor.InputText);
            Assert.All(host.Actor.Messages, message => Assert.False(message.IsSensitive));
        });
    }

    [Theory]
    [InlineData("root")]
    [InlineData("hidden")]
    [InlineData("generation")]
    [InlineData("rationale")]
    [InlineData("background")]
    public async Task DelayedLocalReplyAfterOwnerInvalidationCannotPublishPrivateStateOrNavigate(string boundary)
    {
        await Run(async () =>
        {
            var pending = new TaskCompletionSource<LocalAssistantResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var host = new LocalAssistantChatTestHost((_, _, _) => pending.Task);
            host.Show();
            await host.Actor.OnNavigatedToAsync();
            host.Actor.InputText = "open accounts";
            var sending = host.Actor.SendCommand.ExecuteAsync(null);
            Assert.Equal(1, host.ServiceCalls);
            Window? replacement = null;
            IDisposable? replacementLease = null;
            try
            {
                switch (boundary)
                {
                    case "root":
                        replacement = new Window { Content = new Border() };
                        replacement.Show(); replacementLease = host.Roots.Attach(replacement);
                        break;
                    case "hidden": host.Window.IsVisible = false; break;
                    case "generation": host.Generation++; break;
                    case "rationale": host.RationaleVisible = true; break;
                    case "background": host.Foreground.OnBackgrounded(); break;
                }
                pending.SetResult(new("Private account summary", "accounts", false, false, false));
                await sending;
                Assert.Equal(0, host.OpenedFeatures);
                Assert.All(host.Actor.Messages, message => Assert.False(message.IsSensitive));
                Assert.False(host.Actor.IsStatusSensitive);
                Assert.Null(host.Actor.PendingFeatureId);
                Assert.Empty(host.Actor.InputText);
            }
            finally { replacementLease?.Dispose(); replacement?.Close(); }
        });
    }

    [Fact]
    public async Task PlainConstructionWithoutCurrentRootIsClosedAndPerformsNoLocalServiceWork()
    {
        await Run(async () =>
        {
            using var host = new LocalAssistantChatTestHost((_, _, _) =>
                throw new InvalidOperationException("Construction cannot call the local service."));
            host.Window.Show(); host.Window.UpdateLayout(); // Deliberately no host root lease.
            var shared = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
            Assert.False(shared.Presentation!.IsAdmitted);
            Assert.Null(shared.Presentation.PresentationScope);
            Assert.Empty(host.View.GetVisualDescendants().OfType<SensitiveTextBlock>());
            host.Actor.InputText = "open accounts";
            await host.Actor.SendCommand.ExecuteAsync(null);
            Assert.Equal(0, host.ServiceCalls);
        });
    }

    [Fact]
    public async Task ReplacingTheViewRetiresOldCommandsAndLateReplyBeforeFreshOwnerSend()
    {
        await Run(async () =>
        {
            var oldReply = new TaskCompletionSource<LocalAssistantResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var host = new LocalAssistantChatTestHost((input, _, _) => input == "old command"
                ? oldReply.Task : Task.FromResult(new LocalAssistantResultDto("Fresh reply", null, false, false, false)));
            host.Show();
            await host.Actor.OnNavigatedToAsync();
            host.Actor.InputText = "old command";
            var oldChat = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
            var oldPresentation = oldChat.Presentation!;
            oldPresentation.SendCommand!.Execute(null);
            var sending = host.Actor.SendCommand.ExecutionTask!;
            Assert.Equal(1, host.ServiceCalls);
            var replacement = new LocalAssistantView { DataContext = host.Actor };
            host.Window.Content = replacement;
            host.Window.UpdateLayout();
            var fresh = Assert.Single(replacement.GetVisualDescendants().OfType<ChatView>());
            Assert.NotSame(oldPresentation, fresh.Presentation);
            Assert.False(oldPresentation.IsAdmitted);
            oldPresentation.SendCommand.Execute(null);
            Assert.Equal(1, host.ServiceCalls);
            oldReply.SetResult(new("Stale private reply", "accounts", false, false, false));
            await sending;
            Assert.Equal(0, host.OpenedFeatures);
            Assert.DoesNotContain(host.Actor.Messages, message => message.Text.Contains("Stale", StringComparison.Ordinal));
            host.Actor.InputText = "fresh command";
            fresh.Presentation!.SendCommand!.Execute(null);
            await host.Actor.SendCommand.ExecutionTask!;
            Assert.Equal(2, host.ServiceCalls);
            Assert.Contains(host.Actor.Messages, message => message.Text == "Helper: Fresh reply");
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BindingNotificationCannotInstallItsReturningLeaseIntoDetachedOrReplacementOwner(bool rebind)
    {
        await Run(async () =>
        {
            using var host = new LocalAssistantChatTestHost((_, _, _) =>
                Task.FromResult(new LocalAssistantResultDto("Fresh reply", null, false, false, false)));
            var oldActor = host.Actor;
            var replacement = host.CreateReplacementActor();
            await oldActor.OnNavigatedToAsync();
            await replacement.OnNavigatedToAsync();
            oldActor.InputText = "private draft 12345";
            var notified = false;
            System.ComponentModel.PropertyChangedEventHandler reenter = (_, change) =>
            {
                if (notified || change.PropertyName != nameof(LocalAssistantViewModel.InputText)
                    || oldActor.InputText.Length != 0) return;
                notified = true; // BindHost is still clearing old private state before returning its lease.
                if (rebind)
                {
                    oldActor.Dashboard.ActiveTab = replacement;
                    host.View.DataContext = replacement;
                }
                else host.Window.Content = new Border();
            };
            oldActor.PropertyChanged += reenter;
            try
            {
                host.Show();
                Assert.True(notified);
                Assert.Equal(0, host.ServiceCalls);
                Assert.False(oldActor.CanAct());
                await oldActor.SendCommand.ExecuteAsync(null);
                Assert.Equal(0, host.ServiceCalls);
                if (rebind)
                {
                    var fresh = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
                    var presentation = Assert.IsType<LocalAssistantChatPresentation>(fresh.Presentation);
                    Assert.Same(replacement, presentation.Owner);
                    Assert.True(presentation.IsAdmitted);
                    replacement.InputText = "fresh command";
                    presentation.SendCommand.Execute(null);
                    await replacement.SendCommand.ExecutionTask!;
                    Assert.Equal(1, host.ServiceCalls);
                    Assert.Contains(replacement.Messages, message => message.Text == "Helper: Fresh reply");
                    Assert.DoesNotContain(replacement.Messages, message => message.Text.Contains("12345", StringComparison.Ordinal));
                }
                else Assert.Empty(host.Window.GetVisualDescendants().OfType<ChatView>());
                Assert.Equal(0, host.OpenedFeatures);
            }
            finally { oldActor.PropertyChanged -= reenter; }
        });
    }

    [Fact]
    public async Task ClosingRendererCallbackRebindsOnlyAfterCapturedOwnerCleanup()
    {
        await Run(async () =>
        {
            using var host = new LocalAssistantChatTestHost((_, _, _) =>
                Task.FromResult(new LocalAssistantResultDto("Fresh reply", null, false, false, false)));
            host.Show();
            await host.Actor.OnNavigatedToAsync();
            host.Actor.InputText = "private draft 12345";
            var replacement = host.CreateReplacementActor();
            await replacement.OnNavigatedToAsync();
            var helper = host.View.FindControl<ExplicitTemplatePresenter>("HelperHost")!;
            var oldPresentation = helper.Data;
            var notified = false;
            EventHandler<AvaloniaPropertyChangedEventArgs> reenter = (_, change) =>
            {
                if (notified || change.Property != ExplicitTemplatePresenter.DataProperty || helper.Data is not null) return;
                notified = true; // Old CloseOwner is still inside a notifying renderer clear.
                host.Actor.Dashboard.ActiveTab = replacement;
                host.View.DataContext = replacement;
            };
            helper.PropertyChanged += reenter;
            try
            {
                host.View.DataContext = null;
                host.Window.UpdateLayout();
                Assert.True(notified);
                Assert.NotSame(oldPresentation, helper.Data);
                var fresh = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
                var presentation = Assert.IsType<LocalAssistantChatPresentation>(fresh.Presentation);
                Assert.Same(replacement, presentation.Owner);
                Assert.True(presentation.IsAdmitted);
                Assert.False(host.Actor.CanAct());
                Assert.Empty(host.Actor.InputText);
                Assert.Equal(0, host.ServiceCalls);
                replacement.InputText = "fresh command";
                presentation.SendCommand.Execute(null);
                await replacement.SendCommand.ExecutionTask!;
                Assert.Equal(1, host.ServiceCalls);
                Assert.Contains(replacement.Messages, message => message.Text == "Helper: Fresh reply");
                Assert.Equal(0, host.OpenedFeatures);
            }
            finally { helper.PropertyChanged -= reenter; }
        });
    }

    private static async Task Run(Func<Task> verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalAssistantChatHostTests));
        await session.Dispatch<bool>(async () => { await verify(); return true; }, CancellationToken.None);
    }
}

/// <summary>Actual production helper/root/composition; only external application services are recorded.</summary>
internal sealed class LocalAssistantChatTestHost : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly ILocalAssistantService _assistant;
    private IDisposable? _rootLease;
    public HostTopLevelAccessor Roots { get; } = new();
    public LocalAssistantViewModel Actor { get; }
    public LocalAssistantView View { get; }
    public Window Window { get; }
    public LocalAssistantForeground Foreground { get; } = new();
    public bool Unlocked { get; set; } = true;
    public bool RationaleVisible { get; set; }
    public long Generation { get; set; } = 1;
    public Action? OnCheck { get; set; }
    public int ServiceCalls { get; private set; }
    public int OpenedFeatures { get; private set; }
    public string? LastOpenedFeatureId { get; private set; }
    public List<(string Input, bool Confirmed)> Inputs { get; } = [];
    public List<string> Calls { get; } = [];

    public LocalAssistantChatTestHost(Func<string, bool, CancellationToken, Task<LocalAssistantResultDto>> handle)
    {
        DashboardViewModel? dashboard = null;
        var navigation = RecordingServiceProxy.Create<INavigationService>((method, _) =>
            method.Name == "get_CurrentView" ? dashboard : throw new NotSupportedException(method.Name));
        var lockState = RecordingServiceProxy.Create<IAppLockState>((method, _) =>
        {
            Assert.Equal("get_IsUnlocked", method.Name); Calls.Add("unlock"); return Unlocked;
        });
        var lifecycle = RecordingServiceProxy.Create<IAppLifecycleCoordinator>((method, _) =>
        {
            Assert.Equal(nameof(IAppLifecycleCoordinator.CheckInactivity), method.Name);
            Calls.Add("check"); OnCheck?.Invoke(); return null;
        });
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
            method.Name == "get_Generation" ? Generation : throw new NotSupportedException(method.Name));
        var rationale = RecordingServiceProxy.Create<INativeAccessRationaleState>((method, _) =>
            method.Name == "get_IsVisible" ? RationaleVisible : throw new NotSupportedException(method.Name));
        _assistant = RecordingServiceProxy.Create<ILocalAssistantService>((method, args) =>
        {
            Assert.Equal(nameof(ILocalAssistantService.HandleAsync), method.Name);
            ServiceCalls++; var input = (string)args![0]!; var confirmed = (bool)args[1]!;
            Inputs.Add((input, confirmed)); return handle(input, confirmed, (CancellationToken)args[2]!);
        });
        _services = new ServiceCollection().AddSingleton(navigation).AddSingleton(lockState)
            .AddSingleton(lifecycle).AddSingleton(operations).AddSingleton(rationale)
            .AddSingleton<IHostTopLevelAccessor>(Roots).AddSingleton<IGatewayConnectionLifetime>(Foreground)
            .AddSingleton<IPrivacyPresentationState, PrivacyPresentationState>()
            .AddSingleton<ILocalizationService>(new LocalizationService(Microsoft.Extensions.Logging.Abstractions.NullLogger<LocalizationService>.Instance))
            .BuildServiceProvider();
        var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, _) =>
            throw new NotSupportedException(method.Name));
        dashboard = new DashboardViewModel(_services, preferences);
        Actor = new(_assistant, OpenFeature, dashboard, _services);
        dashboard.SelectedFeatureId = FeatureIds.Assistant;
        dashboard.ActiveTab = Actor;
        View = new LocalAssistantView { DataContext = Actor };
        Window = new Window { Content = View, Width = 1000, Height = 800 };
    }
    public LocalAssistantViewModel CreateReplacementActor()
        => new(_assistant, OpenFeature, Actor.Dashboard, _services);
    private void OpenFeature(string featureId) { OpenedFeatures++; LastOpenedFeatureId = featureId; }
    public void Show() { Window.Show(); _rootLease = Roots.Attach(Window); Window.UpdateLayout(); }
    public void Dispose()
    {
        _rootLease?.Dispose(); Window.Close(); _services.Dispose();
    }
}

internal sealed class LocalAssistantForeground : IGatewayConnectionLifetime
{
    public bool IsForeground { get; private set; } = true;
    public event Action? SensitiveDraftsInvalidated;
    public event Action? AvailabilityChanged;
    public void Initialize() { }
    public void OnBackgrounded() { IsForeground = false; SensitiveDraftsInvalidated?.Invoke(); AvailabilityChanged?.Invoke(); }
    public void OnForegrounded() { IsForeground = true; AvailabilityChanged?.Invoke(); }
}
