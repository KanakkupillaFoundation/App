using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using FluentAvalonia.Styling;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class DatePickerAccessibilityTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<DatePickerTestApplication>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public Task FocusableDateTriggerTracksItsBoundContextName()
    {
        TextBlock label = null!;
        return WithPickerAsync(
            picker =>
            {
                label = new TextBlock { Text = "Budget start date" };
                picker.Bind(AutomationProperties.NameProperty, label.GetObservable(TextBlock.TextProperty));
            },
            (picker, trigger, window) =>
            {
                Assert.True(trigger.Focusable);
                Assert.True(TemplatedControl.GetIsTemplateFocusTarget(trigger));
                var peer = ControlAutomationPeer.CreatePeerForElement(trigger);
                Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
                Assert.IsAssignableFrom<IInvokeProvider>(peer.GetProvider<IInvokeProvider>());
                Assert.Null(peer.GetProvider<IValueProvider>());
                Assert.Equal("Budget start date", peer.GetName());

                label.Text = "Goal target date";
                window.UpdateLayout();
                Assert.Equal("Goal target date", AutomationProperties.GetName(picker));
                Assert.Equal("Goal target date", peer.GetName());

                label.Text = "Subscription next billing date";
                window.UpdateLayout();
                Assert.Equal("Subscription next billing date", peer.GetName());
            });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public Task UnnamedDateTriggerOffersHumanFallbackAndAcceptsLaterContext(string? name)
        => WithPickerAsync(
            picker => AutomationProperties.SetName(picker, name),
            (picker, trigger, window) =>
            {
                var peer = ControlAutomationPeer.CreatePeerForElement(trigger);
                Assert.Equal("Choose date", peer.GetName());

                AutomationProperties.SetName(picker, "Budget end date");
                window.UpdateLayout();
                Assert.Equal("Budget end date", peer.GetName());

                AutomationProperties.SetName(picker, name);
                window.UpdateLayout();
                Assert.Equal("Choose date", peer.GetName());
            });

    [Fact]
    public Task DateSelectionRemainsTwoWayAndNativePopupRemainsInvokable()
    {
        var initialDate = new DateTimeOffset(2026, 9, 30, 0, 0, 0, TimeSpan.Zero);
        var modelDate = new DateTimeOffset(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);
        var selectedDate = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        DateSelectionSource source = null!;
        return WithPickerAsync(
            picker =>
            {
                source = new DateSelectionSource { Date = initialDate };
                picker.Bind(DatePicker.SelectedDateProperty, new Binding(nameof(DateSelectionSource.Date))
                {
                    Source = source,
                    Mode = BindingMode.TwoWay,
                });
                AutomationProperties.SetName(picker, "Subscription next billing date");
            },
            (picker, trigger, window) =>
            {
                Assert.IsType<DatePicker>(picker);
                var triggerPeer = ControlAutomationPeer.CreatePeerForElement(trigger);
                var invoke = Assert.IsAssignableFrom<IInvokeProvider>(triggerPeer.GetProvider<IInvokeProvider>());
                var value = Assert.IsAssignableFrom<IValueProvider>(
                    ControlAutomationPeer.CreatePeerForElement(picker).GetProvider<IValueProvider>());
                var changes = new List<DateTimeOffset?>();
                picker.SelectedDateChanged += (_, _) => changes.Add(picker.SelectedDate);

                Assert.Equal(initialDate, picker.SelectedDate);
                Assert.Equal(initialDate.ToString(), value.Value);
                AssertDateParts(picker, "30", "09", "2026");

                source.Date = modelDate;
                window.UpdateLayout();
                Assert.Equal(modelDate, picker.SelectedDate);
                Assert.Equal(modelDate.ToString(), value.Value);
                AssertDateParts(picker, "31", "10", "2026");
                Assert.Equal("Subscription next billing date", triggerPeer.GetName());

                picker.SetCurrentValue(DatePicker.SelectedDateProperty, selectedDate);
                window.UpdateLayout();
                Assert.Equal(selectedDate, source.Date);
                Assert.Equal(selectedDate.ToString(), value.Value);
                AssertDateParts(picker, "30", "11", "2026");
                Assert.Equal("Subscription next billing date", triggerPeer.GetName());

                var popup = FindTemplatePart<Popup>(picker, "PART_Popup");
                Assert.False(popup.IsOpen);
                invoke.Invoke();
                window.UpdateLayout();
                Assert.True(popup.IsOpen);
                var presenter = Assert.IsType<DatePickerPresenter>(popup.Child);
                presenter.ApplyTemplate();
                Assert.Equal(selectedDate, presenter.Date);
                Assert.Equal(selectedDate, source.Date);

                var acceptPeer = FindPopupActionPeer(presenter, "PART_AcceptButton");
                var dismissPeer = FindPopupActionPeer(presenter, "PART_DismissButton");
                Assert.Equal("Save", acceptPeer.GetName());
                Assert.Equal("Cancel", dismissPeer.GetName());
                var app = Assert.IsType<DatePickerTestApplication>(Avalonia.Application.Current);
                try
                {
                    app.Localization.SetLanguage(AppLanguage.Tamil);
                    window.UpdateLayout();
                    Assert.Equal("சேமி", acceptPeer.GetName());
                    Assert.Equal("ரத்து செய்", dismissPeer.GetName());
                    Assert.True(popup.IsOpen);
                    Assert.Equal(selectedDate, picker.SelectedDate);
                    Assert.Equal(selectedDate, source.Date);
                }
                finally
                {
                    app.Localization.SetLanguage(AppLanguage.English);
                }

                window.UpdateLayout();
                Assert.Equal("Save", acceptPeer.GetName());
                Assert.Equal("Cancel", dismissPeer.GetName());
                popup.Close();

                source.Date = null;
                window.UpdateLayout();
                Assert.Null(picker.SelectedDate);
                Assert.Null(value.Value);
                Assert.Equal("Subscription next billing date", triggerPeer.GetName());
                Assert.Equal(new DateTimeOffset?[] { modelDate, selectedDate, null }, changes);

                picker.IsEnabled = false;
                Assert.Throws<ElementNotEnabledException>(() => invoke.Invoke());
                Assert.False(popup.IsOpen);
            });
    }

    [Fact]
    public Task PopupActionsCommitOnlyAcceptedPendingDate()
    {
        var initialDate = new DateTimeOffset(2026, 9, 30, 0, 0, 0, TimeSpan.Zero);
        var acceptedDate = new DateTimeOffset(2027, 10, 31, 0, 0, 0, TimeSpan.Zero);
        var dismissedDate = new DateTimeOffset(2028, 12, 31, 0, 0, 0, TimeSpan.Zero);
        DateSelectionSource source = null!;
        return WithPickerAsync(
            picker =>
            {
                source = new DateSelectionSource { Date = initialDate };
                picker.Bind(DatePicker.SelectedDateProperty, new Binding(nameof(DateSelectionSource.Date))
                {
                    Source = source,
                    Mode = BindingMode.TwoWay,
                });
                AutomationProperties.SetName(picker, "Goal target date");
            },
            (picker, trigger, window) =>
            {
                var invoke = Assert.IsAssignableFrom<IInvokeProvider>(
                    ControlAutomationPeer.CreatePeerForElement(trigger).GetProvider<IInvokeProvider>());
                var popup = FindTemplatePart<Popup>(picker, "PART_Popup");
                var changes = new List<DateTimeOffset?>();
                picker.SelectedDateChanged += (_, _) => changes.Add(picker.SelectedDate);

                invoke.Invoke();
                window.UpdateLayout();
                Assert.True(popup.IsOpen);
                var presenter = Assert.IsType<DatePickerPresenter>(popup.Child);
                presenter.ApplyTemplate();
                SetPendingDate(presenter, acceptedDate);
                window.UpdateLayout();
                Assert.Equal(initialDate, presenter.Date);
                Assert.Equal(initialDate, picker.SelectedDate);
                Assert.Equal(initialDate, source.Date);
                Assert.Empty(changes);

                var acceptPeer = FindPopupActionPeer(presenter, "PART_AcceptButton");
                Assert.Equal("Save", acceptPeer.GetName());
                Assert.IsAssignableFrom<IInvokeProvider>(acceptPeer.GetProvider<IInvokeProvider>()).Invoke();
                window.UpdateLayout();
                Assert.False(popup.IsOpen);
                Assert.Equal(acceptedDate, presenter.Date);
                Assert.Equal(acceptedDate, picker.SelectedDate);
                Assert.Equal(acceptedDate, source.Date);
                AssertDateParts(picker, "31", "10", "2027");
                Assert.Equal(new DateTimeOffset?[] { acceptedDate }, changes);

                invoke.Invoke();
                window.UpdateLayout();
                Assert.True(popup.IsOpen);
                SetPendingDate(presenter, dismissedDate);
                window.UpdateLayout();
                Assert.Equal(acceptedDate, presenter.Date);
                Assert.Equal(acceptedDate, picker.SelectedDate);
                Assert.Equal(acceptedDate, source.Date);

                var dismissPeer = FindPopupActionPeer(presenter, "PART_DismissButton");
                Assert.Equal("Cancel", dismissPeer.GetName());
                Assert.IsAssignableFrom<IInvokeProvider>(dismissPeer.GetProvider<IInvokeProvider>()).Invoke();
                window.UpdateLayout();
                Assert.False(popup.IsOpen);
                Assert.Equal(acceptedDate, presenter.Date);
                Assert.Equal(acceptedDate, picker.SelectedDate);
                Assert.Equal(acceptedDate, source.Date);
                AssertDateParts(picker, "31", "10", "2027");
                Assert.Equal(new DateTimeOffset?[] { acceptedDate }, changes);
            });
    }

    private static AutomationPeer FindPopupActionPeer(DatePickerPresenter presenter, string name)
    {
        var peer = ControlAutomationPeer.CreatePeerForElement(FindTemplatePart<Button>(presenter, name));
        Assert.Equal(AutomationControlType.Button, peer.GetAutomationControlType());
        Assert.IsAssignableFrom<IInvokeProvider>(peer.GetProvider<IInvokeProvider>());
        return peer;
    }

    private static void SetPendingDate(DatePickerPresenter presenter, DateTimeOffset date)
    {
        var year = FindTemplatePart<DateTimePickerPanel>(presenter, "PART_YearSelector");
        var month = FindTemplatePart<DateTimePickerPanel>(presenter, "PART_MonthSelector");
        var day = FindTemplatePart<DateTimePickerPanel>(presenter, "PART_DaySelector");
        year.SelectedValue = date.Year;
        month.SelectedValue = date.Month;
        day.SelectedValue = date.Day;
        Assert.Equal(date.Year, year.SelectedValue);
        Assert.Equal(date.Month, month.SelectedValue);
        Assert.Equal(date.Day, day.SelectedValue);
    }

    private static async Task WithPickerAsync(
        Action<DatePicker> configure,
        Action<DatePicker, Button, Window> verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        await session.Dispatch(() =>
        {
            var picker = new DatePicker { DayFormat = "dd", MonthFormat = "MM", YearFormat = "yyyy" };
            configure(picker);
            var window = new Window { Content = picker, Width = 400, Height = 600 };
            try
            {
                window.Show();
                window.UpdateLayout();
                picker.ApplyTemplate();
                var trigger = FindTemplatePart<Button>(picker, "PART_FlyoutButton");
                verify(picker, trigger, window);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static T FindTemplatePart<T>(TemplatedControl owner, string name) where T : Control
        => Assert.Single(owner.GetTemplateDescendants().OfType<T>(), control => control.Name == name);

    private static void AssertDateParts(DatePicker picker, string day, string month, string year)
    {
        Assert.Equal(day, FindTemplatePart<TextBlock>(picker, "PART_DayTextBlock").Text);
        Assert.Equal(month, FindTemplatePart<TextBlock>(picker, "PART_MonthTextBlock").Text);
        Assert.Equal(year, FindTemplatePart<TextBlock>(picker, "PART_YearTextBlock").Text);
    }

    public sealed class DateSelectionSource : AvaloniaObject
    {
        public static readonly StyledProperty<DateTimeOffset?> DateProperty =
            AvaloniaProperty.Register<DateSelectionSource, DateTimeOffset?>(nameof(Date));

        public DateTimeOffset? Date
        {
            get => GetValue(DateProperty);
            set => SetValue(DateProperty, value);
        }
    }

    public sealed class DatePickerTestApplication : Avalonia.Application
    {
        public LocalizationService Localization { get; } = new(NullLogger<LocalizationService>.Instance);

        public override void Initialize()
        {
            var resourceRoot = new Uri("avares://Kanakkupilla.UI/");
            var sharedDesignRoot = new Uri("avares://Innvt.Framework.Design/");
            Resources.MergedDictionaries.Add(new ResourceInclude(sharedDesignRoot)
            {
                Source = new Uri(sharedDesignRoot, "Themes/DesignTokens.axaml"),
            });
            foreach (var path in new[]
                     {
                         "Styles/Tokens/ColorTokens.axaml",
                         "Styles/Tokens/TypographyTokens.axaml",
                         "Styles/Tokens/SpacingTokens.axaml",
                         "Styles/Tokens/OpacityTokens.axaml",
                         "Styles/Tokens/AnimationTokens.axaml",
                         "Styles/Tokens/ThemeBrushes.axaml",
                         "Styles/Tokens/FinanceTokens.axaml",
                         "Styles/Tokens/InnvtThemeBridge.axaml",
                         "Strings/Strings.gateway.en.axaml",
                     })
            {
                Resources.MergedDictionaries.Add(new ResourceInclude(resourceRoot)
                {
                    Source = new Uri(resourceRoot, path),
                });
            }

            Localization.SetLanguage(AppLanguage.English);
            Styles.Add(new FluentAvaloniaTheme());
            Styles.Add(new StyleInclude(sharedDesignRoot)
            {
                Source = new Uri(sharedDesignRoot, "Themes/InnvtTheme.axaml"),
            });
            Styles.Add(new StyleInclude(resourceRoot)
            {
                Source = new Uri(resourceRoot, "Styles/AppStyles.axaml"),
            });
            Kanakkupilla.UI.App.EnableInheritedTextBoxFontSize(this);
        }
    }
}
