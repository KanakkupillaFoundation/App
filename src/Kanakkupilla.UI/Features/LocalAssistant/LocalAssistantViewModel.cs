using Microsoft.Extensions.DependencyInjection;
using Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class LocalAssistantViewModel : ViewModelBase
{
    private readonly ILocalAssistantService _assistant;
    private readonly Action<string> _openFeature;
    private readonly PresentationVisit _visit = new();
    private long _requestVersion;
    private readonly DashboardViewModel _dashboard;
    private readonly INavigationService _navigation;
    private readonly IAppLockState _lock;
    private readonly IAppLifecycleCoordinator _lifecycle;
    private readonly ILocalDataOperationCoordinator _operations;
    private readonly INativeAccessRationaleState _rationale;
    private readonly IGatewayConnectionLifetime _foreground;
    private readonly IHostTopLevelAccessor _roots;
    private readonly IFinanceAiIntelligenceService? _financeAi;
    private WeakReference<Control>? _view;
    private object _hostOwner = new();
    private long _generation;
    private bool _active;
    private bool _invalidating;

    public bool IsFeatureActive => _active;
    public IServiceProvider HostServices { get; }
    public DashboardViewModel Dashboard => _dashboard;

    public override string Title => "Local Command Helper";

    [ObservableProperty]
    private string _inputText = string.Empty;

    [ObservableProperty]
    private string _status = "Rule-based local commands. No cloud AI is used.";

    [ObservableProperty]
    private bool _isStatusSensitive;

    [ObservableProperty]
    private string? _pendingFeatureId;

    public bool HasPendingConfirmation => !string.IsNullOrWhiteSpace(PendingFeatureId);
    public bool IsLocalAiConfigured => _financeAi is not null;

    [ObservableProperty]
    private bool _isLocalAiOptedIn;

    [ObservableProperty]
    private string _aiProvenanceText = string.Empty;

    [ObservableProperty]
    private CopyActionState _copyProvenanceState = CopyActionState.Idle;

    public bool HasAiProvenance => !string.IsNullOrWhiteSpace(AiProvenanceText);

    partial void OnAiProvenanceTextChanged(string value)
        => OnPropertyChanged(nameof(HasAiProvenance));

    public ObservableCollection<LocalCommandMessage> Messages { get; } =
    [
        new("Try: open account funding", false),
        new("Try: which account needs top-up?", false),
        new("Try: add recurring investment", false),
    ];

    public LocalAssistantViewModel([FromKeyedServices(LocalDataServiceKeys.Ui)] ILocalAssistantService assistant,
        Action<string> openFeature, DashboardViewModel dashboard, IServiceProvider services,
        IFinanceAiIntelligenceService? financeAi = null)
    {
        _assistant = assistant;
        _openFeature = openFeature;
        _dashboard = dashboard;
        HostServices = services;
        _financeAi = financeAi;
        _navigation = services.GetRequiredService<INavigationService>();
        _lock = services.GetRequiredService<IAppLockState>();
        _lifecycle = services.GetRequiredService<IAppLifecycleCoordinator>();
        _operations = services.GetRequiredService<ILocalDataOperationCoordinator>();
        _rationale = services.GetRequiredService<INativeAccessRationaleState>();
        _foreground = services.GetRequiredService<IGatewayConnectionLifetime>();
        _roots = services.GetRequiredService<IHostTopLevelAccessor>();
    }

    public override Task OnNavigatedToAsync()
    {
        if (_invalidating) return Task.CompletedTask;
        _active = true;
        _generation = _operations.Generation;
        _visit.Enter();
        OnPropertyChanged(nameof(IsFeatureActive));
        return Task.CompletedTask;
    }

    public override Task OnNavigatedFromAsync()
    {
        _active = false;
        InvalidatePresentation();
        OnPropertyChanged(nameof(IsFeatureActive));
        return Task.CompletedTask;
    }

    /// <summary>A narrow owner lease for the actual helper view; an older lease cannot retire its replacement.</summary>
    public IDisposable? TryBindHost(Control view)
    {
        if (_invalidating) return null;
        InvalidatePresentation();
        var owner = _hostOwner = new object();
        _view = new(view);
        _generation = _operations.Generation;
        if (_active) _visit.Enter();
        return new HostLease(this, owner);
    }

    public bool CanAct()
    {
        var owner = _hostOwner;
        var visit = _visit.Capture();
        if (_invalidating) return false;
        if (!_active || !_visit.IsCurrent(visit) || !CurrentHost(owner))
        {
            if (_active && ReferenceEquals(owner, _hostOwner)) InvalidatePresentation();
            return false;
        }
        // This coordinator publishes inactivity lock/navigation before IsUnlocked can expire itself.
        _lifecycle.CheckInactivity();
        var allowed = ReferenceEquals(owner, _hostOwner) && _active && _visit.IsCurrent(visit)
            && CurrentHost(owner) && _generation == _operations.Generation && _foreground.IsForeground
            && !_rationale.IsVisible && _lock.IsUnlocked
            && ReferenceEquals(owner, _hostOwner) && _active && _visit.IsCurrent(visit) && CurrentHost(owner)
            && _generation == _operations.Generation && _foreground.IsForeground && !_rationale.IsVisible;
        if (!allowed && ReferenceEquals(owner, _hostOwner)) InvalidatePresentation();
        return allowed;
    }

    public void InvalidatePresentation()
    {
        if (_invalidating) return;
        _invalidating = true; _requestVersion++;
        var cleanup = new PresentationCleanup();
        try
        {
            cleanup.Attempt(_visit.Leave);
            ClearSensitiveState(cleanup);
        }
        finally { _invalidating = false; }
        cleanup.ThrowIfFailed();
    }

    private bool CurrentHost(object owner) => ReferenceEquals(owner, _hostOwner)
        && _view is not null && _view.TryGetTarget(out var view) && view.IsEffectivelyVisible
        && TopLevel.GetTopLevel(view) is { } root && ReferenceEquals(root, _roots.Current)
        && ReferenceEquals(_navigation.CurrentView, _dashboard) && ReferenceEquals(_dashboard.ActiveTab, this)
        && _dashboard.SelectedFeatureId == Kanakkupilla.Application.Services.FeatureIds.Assistant;

    private bool CanPublish(PresentationVisitSnapshot visit, long request, object owner)
        => _visit.IsCurrent(visit) && request == _requestVersion && ReferenceEquals(owner, _hostOwner)
            && CanAct() && _visit.IsCurrent(visit) && request == _requestVersion;

    private void ClearSensitiveState(PresentationCleanup cleanup)
    {
        cleanup.Attempt(() => InputText = string.Empty);
        cleanup.Attempt(() => PendingFeatureId = null);
        foreach (var message in Messages.Where(message => message.IsSensitive).ToArray())
            cleanup.Attempt(() => Messages.Remove(message));
        cleanup.Attempt(() => Status = "Rule-based local commands. No cloud AI is used.");
        cleanup.Attempt(() => IsStatusSensitive = false);
        cleanup.Attempt(() => IsLocalAiOptedIn = false);
        cleanup.Attempt(() => AiProvenanceText = string.Empty);
        cleanup.Attempt(() => CopyProvenanceState = CopyActionState.Idle);
        cleanup.Attempt(() => OnPropertyChanged(nameof(HasPendingConfirmation)));
    }

    private sealed class HostLease(LocalAssistantViewModel actor, object owner) : IDisposable
    {
        public void Dispose()
        {
            if (!ReferenceEquals(owner, actor._hostOwner)) return;
            actor._hostOwner = new object(); actor._view = null;
            actor.InvalidatePresentation();
        }
    }

    [RelayCommand]
    private void ToggleLocalAiOptIn()
    {
        if (!CanAct() || !IsLocalAiConfigured)
            return;

        IsLocalAiOptedIn = !IsLocalAiOptedIn;
        IsStatusSensitive = false;
        Status = IsLocalAiOptedIn
            ? "Local Ava Q&A opted in (offline only; advisory responses require confirmation for any ledger action)."
            : "Rule-based local commands. No cloud AI is used.";
        if (!IsLocalAiOptedIn)
        {
            AiProvenanceText = string.Empty;
            CopyProvenanceState = CopyActionState.Idle;
        }
    }

    [RelayCommand]
    private async Task CopyProvenanceAsync()
    {
        if (!HasAiProvenance)
        {
            CopyProvenanceState = CopyActionState.Unavailable;
            return;
        }

        CopyProvenanceState = CopyActionState.Copying;
        CopyProvenanceState = await HostClipboardCopyHelper.TryCopyNonSecretTextAsync(_roots, AiProvenanceText);
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        var visit = _visit.Capture();
        if (!CanAct() || !_visit.IsCurrent(visit)) return;
        var owner = _hostOwner;
        var request = ++_requestVersion;
        var text = InputText.Trim();
        if (string.IsNullOrWhiteSpace(text) || InputText.Length > 65536)
            return;

        Messages.Add(new LocalCommandMessage($"You: {text}", true));
        if (!CanPublish(visit, request, owner)) return;
        InputText = string.Empty;
        var result = await GetResponseAsync(text, false, visit, request, owner);
        if (result is null || !CanPublish(visit, request, owner)) return;

        if (IsLocalAiOptedIn && _financeAi is not null && !result.RequiresConfirmation && result.TargetFeatureId == Kanakkupilla.Application.Services.FeatureIds.More)
        {
            var aiResult = await QueryLocalFinanceAiAsync(text, visit, request, owner);
            if (!CanPublish(visit, request, owner)) return;
            if (aiResult is { Succeeded: true } && !string.IsNullOrWhiteSpace(aiResult.AnswerText))
            {
                Messages.Add(new LocalCommandMessage($"Ava (local advisory): {aiResult.AnswerText}", true));
                if (!CanPublish(visit, request, owner)) return;
                IsStatusSensitive = true;
                if (!CanPublish(visit, request, owner)) return;
                Status = aiResult.AnswerText;
                if (!CanPublish(visit, request, owner)) return;
                AiProvenanceText = aiResult.ModelProvenance is not null
                    ? $"Backend: {aiResult.ExecutedBackend} ({aiResult.ModelProvenance.ModelId})"
                    : $"Backend: {aiResult.ExecutedBackend}";
                PendingFeatureId = null;
                OnPropertyChanged(nameof(HasPendingConfirmation));
                return;
            }
            if (aiResult is not null)
            {
                AiProvenanceText = $"Offline helper fallback ({aiResult.ExecutedBackend})";
            }
        }

        Messages.Add(new LocalCommandMessage($"Helper: {result.Message}", true));
        if (!CanPublish(visit, request, owner)) return;
        IsStatusSensitive = true;
        if (!CanPublish(visit, request, owner)) return;
        Status = result.Message;
        if (!CanPublish(visit, request, owner)) return;
        PendingFeatureId = result.RequiresConfirmation ? result.TargetFeatureId : null;
        if (!CanPublish(visit, request, owner)) return;
        OnPropertyChanged(nameof(HasPendingConfirmation));

        if (!result.RequiresConfirmation && result.TargetFeatureId is not null
            && CanPublish(visit, request, owner))
            _openFeature(result.TargetFeatureId);
    }

    private async Task<LedgerQueryResultDto?> QueryLocalFinanceAiAsync(
        string question,
        PresentationVisitSnapshot visit,
        long request,
        object owner)
    {
        if (_financeAi is null || !CanPublish(visit, request, owner))
            return null;

        try
        {
            var requestDto = new LedgerQueryRequestDto(
                question,
                "Local Kanakkupilla household finance context (advisory only; never mutates ledger).",
                new FinanceAiExecutionOptions(
                    PrivacyMode: FinanceAiPrivacyMode.OfflineOnly,
                    ExplicitCloudOptIn: false,
                    AutoDetectIndicLanguageTrack: true));
            return await _financeAi.QueryLedgerAsync(requestDto, visit.Token);
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            return new LedgerQueryResultDto(false, string.Empty, AiBackendKind.Unknown, ErrorCode: "ai_host_error", ErrorMessage: ex.Message);
        }
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        var visit = _visit.Capture();
        var target = PendingFeatureId;
        if (!CanAct() || !_visit.IsCurrent(visit) || target is null
            || !string.Equals(target, PendingFeatureId, StringComparison.Ordinal))
            return;
        var owner = _hostOwner;
        var request = ++_requestVersion;
        var result = await GetResponseAsync($"add {target}", true, visit, request, owner);
        if (result is null || !CanPublish(visit, request, owner)) return;
        Messages.Add(new LocalCommandMessage($"Helper: {result.Message}", true));
        if (!CanPublish(visit, request, owner)) return;
        PendingFeatureId = null;
        if (!CanPublish(visit, request, owner)) return;
        OnPropertyChanged(nameof(HasPendingConfirmation));

        if (result.TargetFeatureId is not null && CanPublish(visit, request, owner))
            _openFeature(result.TargetFeatureId);
    }

    private async Task<LocalAssistantResultDto?> GetResponseAsync(
        string input, bool confirmed, PresentationVisitSnapshot visit, long request, object owner)
    {
        if (!CanPublish(visit, request, owner)) return null;
        try { return await _assistant.HandleAsync(input, confirmed, visit.Token); }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (CanPublish(visit, request, owner))
            {
                IsStatusSensitive = true;
                if (CanPublish(visit, request, owner)) Status = ex.Message;
            }
        }
        return null;
    }
}

/// <summary>Command input and responses can contain amounts; static usage tips remain readable.</summary>
public sealed record LocalCommandMessage(string Text, bool IsSensitive);
