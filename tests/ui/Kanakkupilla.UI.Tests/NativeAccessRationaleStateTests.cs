using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class NativeAccessRationaleStateTests
{
    [Fact]
    public void NewState_DoesNotShowOrRequestAnythingAtLaunch()
    {
        var state = CreateState();

        Assert.False(state.IsVisible);
        Assert.Null(state.CurrentPurpose);
    }

    [Fact]
    public async Task ExplicitRequest_PublishesAccessibleContentAndWaitsForContinuation()
    {
        var state = CreateState();

        var result = state.RequestAsync(NativeAccessPurpose.LocalNotifications);

        Assert.True(state.IsVisible);
        Assert.Equal(NativeAccessPurpose.LocalNotifications, state.CurrentPurpose);
        Assert.Contains("reminders", state.Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("system permission", state.ContinueLabel, StringComparison.OrdinalIgnoreCase);
        Assert.False(result.IsCompleted);

        state.ContinueCommand.Execute(null);

        Assert.True(await result);
        Assert.False(state.IsVisible);
        Assert.Null(state.CurrentPurpose);
    }

    [Fact]
    public async Task AcceptedPurpose_IsRememberedOnlyForTheCurrentStateInstance()
    {
        var state = CreateState();
        var first = state.RequestAsync(NativeAccessPurpose.BiometricUnlock);
        state.ContinueCommand.Execute(null);
        Assert.True(await first);

        var repeated = await state.RequestAsync(NativeAccessPurpose.BiometricUnlock);
        var newSession = CreateState();
        var nextSessionRequest = newSession.RequestAsync(NativeAccessPurpose.BiometricUnlock);

        Assert.True(repeated);
        Assert.False(state.IsVisible);
        Assert.True(newSession.IsVisible);
        newSession.CancelCommand.Execute(null);
        Assert.False(await nextSessionRequest);
    }

    [Fact]
    public async Task EveryRequestFrequency_RepeatsAnAlreadyAcknowledgedRationale()
    {
        var state = CreateState();
        var first = state.RequestAsync(NativeAccessPurpose.LocalNotifications);
        state.ContinueCommand.Execute(null);
        Assert.True(await first);

        var retry = state.RequestAsync(
            NativeAccessPurpose.LocalNotifications,
            NativeAccessRationaleFrequency.EveryRequest);

        Assert.True(state.IsVisible);
        Assert.False(retry.IsCompleted);
        state.CancelCommand.Execute(null);
        Assert.False(await retry);
    }

    [Fact]
    public async Task Cancel_DeniesCurrentActionAndDoesNotAcknowledgePurpose()
    {
        var state = CreateState();
        var first = state.RequestAsync(NativeAccessPurpose.StatementImport);

        Assert.Contains("statement file", state.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CSV", state.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Choose statement file", state.ContinueLabel);
        Assert.True(state.TryCancel());
        Assert.False(await first);

        var second = state.RequestAsync(NativeAccessPurpose.StatementImport);
        Assert.True(state.IsVisible);
        Assert.False(second.IsCompleted);
        state.CancelCommand.Execute(null);
        Assert.False(await second);
    }

    [Fact]
    public async Task ConcurrentRequest_IsRejectedWithoutReplacingActiveExplanation()
    {
        var state = CreateState();
        var active = state.RequestAsync(NativeAccessPurpose.BackupSave);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            state.RequestAsync(NativeAccessPurpose.ReportExport));

        Assert.Equal(NativeAccessPurpose.BackupSave, state.CurrentPurpose);
        state.CancelCommand.Execute(null);
        Assert.False(await active);
    }

    private static NativeAccessRationaleState CreateState()
        => new(new FallbackLocalizationService());

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }
}
