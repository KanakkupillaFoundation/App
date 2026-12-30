using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.Recovery;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class FinanceFeatureViewModel
{
    internal sealed record PublicationOwner(long Visit, long Load, long Category, object Intent, bool Active);
    private sealed class PublicationFrame(PublicationOwner owner, FinanceFormRawInput? input = null, string? property = null)
    {
        internal readonly PublicationOwner Owner = owner;
        internal readonly FinanceFormRawInput? Input = input;
        internal readonly string? Property = property;
        internal bool SetterClaimed;
    }
    private PublicationFrame? _publicationFrame;
    private PublicationOwner CapturePublicationOwner() => new(_navigationVersion, _loadVersion, _categoryRequestVersion, _formIntent, _isActive);
    private bool SamePublicationOwner(PublicationOwner owner) => owner.Visit == _navigationVersion && owner.Load == _loadVersion && owner.Category == _categoryRequestVersion && ReferenceEquals(owner.Intent, _formIntent) && owner.Active == _isActive;
    private bool IsCurrentPublicationOwner(PublicationOwner owner) => owner.Active && SamePublicationOwner(owner) && !_visitCancellation.IsCancellationRequested && !_work.IsClosing;
    private void PublishOriginal(PublicationOwner owner, Action publish, FinanceFormRawInput? input = null, string? property = null)
    {
        if (!IsCurrentPublicationOwner(owner)) return;
        var previous = _publicationFrame;
        var frame = new PublicationFrame(owner, input, property); _publicationFrame = frame;
        try { publish(); }
        finally
        {
            if (ReferenceEquals(_publicationFrame, frame))
                _publicationFrame = previous is not null && IsCurrentPublicationOwner(previous.Owner) ? previous : null;
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isBusy, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isBusy;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isBusy, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isBusy, value);
            if (!Unchanged()) return;
            OnIsBusyChanging(value);
            if (!Unchanged()) return;
            OnIsBusyChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsBusy));
            if (!Unchanged()) return;
            _isBusy = value;
            OnIsBusyChanged(value);
            if (!Published()) return;
            OnIsBusyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsBusy));
            if (!Published()) return;
        }
    }
    partial void OnIsBusyChanging(bool value);
    partial void OnIsBusyChanging(bool oldValue, bool newValue);
    partial void OnIsBusyChanged(bool value);
    partial void OnIsBusyChanged(bool oldValue, bool newValue);

    public string NameText
    {
        get => _nameText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_nameText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _nameText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_nameText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_nameText, value);
            if (!Unchanged()) return;
            OnNameTextChanging(value);
            if (!Unchanged()) return;
            OnNameTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(NameText));
            if (!Unchanged()) return;
            _nameText = value;
            OnNameTextChanged(value);
            if (!Published()) return;
            OnNameTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(NameText));
            if (!Published()) return;
        }
    }
    partial void OnNameTextChanging(string value);
    partial void OnNameTextChanging(string oldValue, string newValue);
    partial void OnNameTextChanged(string value);
    partial void OnNameTextChanged(string oldValue, string newValue);

    public string CategoryText
    {
        get => _categoryText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_categoryText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _categoryText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_categoryText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_categoryText, value);
            if (!Unchanged()) return;
            OnCategoryTextChanging(value);
            if (!Unchanged()) return;
            OnCategoryTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CategoryText));
            if (!Unchanged()) return;
            _categoryText = value;
            OnCategoryTextChanged(value);
            if (!Published()) return;
            OnCategoryTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(CategoryText));
            if (!Published()) return;
        }
    }
    partial void OnCategoryTextChanging(string value);
    partial void OnCategoryTextChanging(string oldValue, string newValue);
    partial void OnCategoryTextChanged(string value);
    partial void OnCategoryTextChanged(string oldValue, string newValue);

    public string AmountText
    {
        get => _amountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_amountText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _amountText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_amountText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_amountText, value);
            if (!Unchanged()) return;
            OnAmountTextChanging(value);
            if (!Unchanged()) return;
            OnAmountTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(AmountText));
            if (!Unchanged()) return;
            _amountText = value;
            OnAmountTextChanged(value);
            if (!Published()) return;
            OnAmountTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(AmountText));
            if (!Published()) return;
        }
    }
    partial void OnAmountTextChanging(string value);
    partial void OnAmountTextChanging(string oldValue, string newValue);
    partial void OnAmountTextChanged(string value);
    partial void OnAmountTextChanged(string oldValue, string newValue);

    public string GrossAmountText
    {
        get => _grossAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_grossAmountText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _grossAmountText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_grossAmountText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_grossAmountText, value);
            if (!Unchanged()) return;
            OnGrossAmountTextChanging(value);
            if (!Unchanged()) return;
            OnGrossAmountTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(GrossAmountText));
            if (!Unchanged()) return;
            _grossAmountText = value;
            OnGrossAmountTextChanged(value);
            if (!Published()) return;
            OnGrossAmountTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(GrossAmountText));
            if (!Published()) return;
        }
    }
    partial void OnGrossAmountTextChanging(string value);
    partial void OnGrossAmountTextChanging(string oldValue, string newValue);
    partial void OnGrossAmountTextChanged(string value);
    partial void OnGrossAmountTextChanged(string oldValue, string newValue);

    public string TaxWithheldAmountText
    {
        get => _taxWithheldAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_taxWithheldAmountText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _taxWithheldAmountText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_taxWithheldAmountText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_taxWithheldAmountText, value);
            if (!Unchanged()) return;
            OnTaxWithheldAmountTextChanging(value);
            if (!Unchanged()) return;
            OnTaxWithheldAmountTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TaxWithheldAmountText));
            if (!Unchanged()) return;
            _taxWithheldAmountText = value;
            OnTaxWithheldAmountTextChanged(value);
            if (!Published()) return;
            OnTaxWithheldAmountTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TaxWithheldAmountText));
            if (!Published()) return;
        }
    }
    partial void OnTaxWithheldAmountTextChanging(string value);
    partial void OnTaxWithheldAmountTextChanging(string oldValue, string newValue);
    partial void OnTaxWithheldAmountTextChanged(string value);
    partial void OnTaxWithheldAmountTextChanged(string oldValue, string newValue);

    public FrequencyChoice? SelectedIncomeFrequency
    {
        get => _selectedIncomeFrequency;
        set
        {
            if (EqualityComparer<FrequencyChoice?>.Default.Equals(_selectedIncomeFrequency, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedIncomeFrequency;
            bool Unchanged() => Owns() && EqualityComparer<FrequencyChoice?>.Default.Equals(_selectedIncomeFrequency, before);
            bool Published() => Owns() && EqualityComparer<FrequencyChoice?>.Default.Equals(_selectedIncomeFrequency, value);
            if (!Unchanged()) return;
            OnSelectedIncomeFrequencyChanging(value);
            if (!Unchanged()) return;
            OnSelectedIncomeFrequencyChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedIncomeFrequency));
            if (!Unchanged()) return;
            _selectedIncomeFrequency = value;
            OnSelectedIncomeFrequencyChanged(value);
            if (!Published()) return;
            OnSelectedIncomeFrequencyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedIncomeFrequency));
            if (!Published()) return;
        }
    }
    partial void OnSelectedIncomeFrequencyChanging(FrequencyChoice? value);
    partial void OnSelectedIncomeFrequencyChanging(FrequencyChoice? oldValue, FrequencyChoice? newValue);
    partial void OnSelectedIncomeFrequencyChanged(FrequencyChoice? value);
    partial void OnSelectedIncomeFrequencyChanged(FrequencyChoice? oldValue, FrequencyChoice? newValue);

    public FrequencyChoice? SelectedScheduleFrequency
    {
        get => _selectedScheduleFrequency;
        set
        {
            if (EqualityComparer<FrequencyChoice?>.Default.Equals(_selectedScheduleFrequency, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedScheduleFrequency;
            bool Unchanged() => Owns() && EqualityComparer<FrequencyChoice?>.Default.Equals(_selectedScheduleFrequency, before);
            bool Published() => Owns() && EqualityComparer<FrequencyChoice?>.Default.Equals(_selectedScheduleFrequency, value);
            if (!Unchanged()) return;
            OnSelectedScheduleFrequencyChanging(value);
            if (!Unchanged()) return;
            OnSelectedScheduleFrequencyChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedScheduleFrequency));
            if (!Unchanged()) return;
            _selectedScheduleFrequency = value;
            OnSelectedScheduleFrequencyChanged(value);
            if (!Published()) return;
            OnSelectedScheduleFrequencyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedScheduleFrequency));
            if (!Published()) return;
        }
    }
    partial void OnSelectedScheduleFrequencyChanging(FrequencyChoice? value);
    partial void OnSelectedScheduleFrequencyChanging(FrequencyChoice? oldValue, FrequencyChoice? newValue);
    partial void OnSelectedScheduleFrequencyChanged(FrequencyChoice? value);
    partial void OnSelectedScheduleFrequencyChanged(FrequencyChoice? oldValue, FrequencyChoice? newValue);

    public string EveryNMonthsText
    {
        get => _everyNMonthsText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_everyNMonthsText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _everyNMonthsText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_everyNMonthsText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_everyNMonthsText, value);
            if (!Unchanged()) return;
            OnEveryNMonthsTextChanging(value);
            if (!Unchanged()) return;
            OnEveryNMonthsTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(EveryNMonthsText));
            if (!Unchanged()) return;
            _everyNMonthsText = value;
            OnEveryNMonthsTextChanged(value);
            if (!Published()) return;
            OnEveryNMonthsTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(EveryNMonthsText));
            if (!Published()) return;
        }
    }
    partial void OnEveryNMonthsTextChanging(string value);
    partial void OnEveryNMonthsTextChanging(string oldValue, string newValue);
    partial void OnEveryNMonthsTextChanged(string value);
    partial void OnEveryNMonthsTextChanged(string oldValue, string newValue);

    public string Status
    {
        get => OriginalSubmissionOutcomeText is { Length: > 0 } outcome
            ? string.IsNullOrEmpty(_status) || string.Equals(outcome, _status, StringComparison.Ordinal)
                ? outcome : outcome + Environment.NewLine + _status
            : _status;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_status, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsInput = frame is { SetterClaimed: false } && frame.Property == nameof(Status);
            if (ownsInput) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _status;
            bool Unchanged() => Owns() && (!ownsInput || frame!.Input is null || SameVisibleFinanceInput(frame.Input, CaptureRawRecoveryInput())) && EqualityComparer<string>.Default.Equals(_status, before);
            bool Published() => Owns() && (!ownsInput || frame!.Input is null || SameVisibleFinanceInput(frame.Input, CaptureRawRecoveryInput())) && EqualityComparer<string>.Default.Equals(_status, value);
            if (!Unchanged()) return;
            OnStatusChanging(value);
            if (!Unchanged()) return;
            OnStatusChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(Status));
            if (!Unchanged()) return;
            _status = value;
            OnStatusChanged(value);
            if (!Published()) return;
            OnStatusChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(Status));
            if (!Published()) return;
        }
    }
    partial void OnStatusChanging(string value);
    partial void OnStatusChanging(string oldValue, string newValue);
    partial void OnStatusChanged(string value);
    partial void OnStatusChanged(string oldValue, string newValue);

    public string FormTitle
    {
        get => _formTitle;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_formTitle, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _formTitle;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_formTitle, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_formTitle, value);
            if (!Unchanged()) return;
            OnFormTitleChanging(value);
            if (!Unchanged()) return;
            OnFormTitleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(FormTitle));
            if (!Unchanged()) return;
            _formTitle = value;
            OnFormTitleChanged(value);
            if (!Published()) return;
            OnFormTitleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(FormTitle));
            if (!Published()) return;
        }
    }
    partial void OnFormTitleChanging(string value);
    partial void OnFormTitleChanging(string oldValue, string newValue);
    partial void OnFormTitleChanged(string value);
    partial void OnFormTitleChanged(string oldValue, string newValue);

    public string ActionButtonText
    {
        get => _actionButtonText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_actionButtonText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _actionButtonText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_actionButtonText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_actionButtonText, value);
            if (!Unchanged()) return;
            OnActionButtonTextChanging(value);
            if (!Unchanged()) return;
            OnActionButtonTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ActionButtonText));
            if (!Unchanged()) return;
            _actionButtonText = value;
            OnActionButtonTextChanged(value);
            if (!Published()) return;
            OnActionButtonTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ActionButtonText));
            if (!Published()) return;
        }
    }
    partial void OnActionButtonTextChanging(string value);
    partial void OnActionButtonTextChanging(string oldValue, string newValue);
    partial void OnActionButtonTextChanged(string value);
    partial void OnActionButtonTextChanged(string oldValue, string newValue);

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isEditing, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isEditing;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isEditing, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isEditing, value);
            if (!Unchanged()) return;
            OnIsEditingChanging(value);
            if (!Unchanged()) return;
            OnIsEditingChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsEditing));
            if (!Unchanged()) return;
            _isEditing = value;
            OnIsEditingChanged(value);
            if (!Published()) return;
            OnIsEditingChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsEditing));
            if (!Published()) return;
        }
    }
    partial void OnIsEditingChanging(bool value);
    partial void OnIsEditingChanging(bool oldValue, bool newValue);
    partial void OnIsEditingChanged(bool value);
    partial void OnIsEditingChanged(bool oldValue, bool newValue);

    public AccountChoice? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (EqualityComparer<AccountChoice?>.Default.Equals(_selectedAccount, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedAccount;
            bool Unchanged() => Owns() && EqualityComparer<AccountChoice?>.Default.Equals(_selectedAccount, before);
            bool Published() => Owns() && EqualityComparer<AccountChoice?>.Default.Equals(_selectedAccount, value);
            if (!Unchanged()) return;
            OnSelectedAccountChanging(value);
            if (!Unchanged()) return;
            OnSelectedAccountChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedAccount));
            if (!Unchanged()) return;
            _selectedAccount = value;
            OnSelectedAccountChanged(value);
            if (!Published()) return;
            OnSelectedAccountChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedAccount));
            if (!Published()) return;
        }
    }
    partial void OnSelectedAccountChanging(AccountChoice? value);
    partial void OnSelectedAccountChanging(AccountChoice? oldValue, AccountChoice? newValue);
    partial void OnSelectedAccountChanged(AccountChoice? value);
    partial void OnSelectedAccountChanged(AccountChoice? oldValue, AccountChoice? newValue);

    public AccountChoice? SelectedSourceAccount
    {
        get => _selectedSourceAccount;
        set
        {
            if (EqualityComparer<AccountChoice?>.Default.Equals(_selectedSourceAccount, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedSourceAccount;
            bool Unchanged() => Owns() && EqualityComparer<AccountChoice?>.Default.Equals(_selectedSourceAccount, before);
            bool Published() => Owns() && EqualityComparer<AccountChoice?>.Default.Equals(_selectedSourceAccount, value);
            if (!Unchanged()) return;
            OnSelectedSourceAccountChanging(value);
            if (!Unchanged()) return;
            OnSelectedSourceAccountChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedSourceAccount));
            if (!Unchanged()) return;
            _selectedSourceAccount = value;
            OnSelectedSourceAccountChanged(value);
            if (!Published()) return;
            OnSelectedSourceAccountChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedSourceAccount));
            if (!Published()) return;
        }
    }
    partial void OnSelectedSourceAccountChanging(AccountChoice? value);
    partial void OnSelectedSourceAccountChanging(AccountChoice? oldValue, AccountChoice? newValue);
    partial void OnSelectedSourceAccountChanged(AccountChoice? value);
    partial void OnSelectedSourceAccountChanged(AccountChoice? oldValue, AccountChoice? newValue);

    public string InstrumentNameText
    {
        get => _instrumentNameText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_instrumentNameText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _instrumentNameText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_instrumentNameText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_instrumentNameText, value);
            if (!Unchanged()) return;
            OnInstrumentNameTextChanging(value);
            if (!Unchanged()) return;
            OnInstrumentNameTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(InstrumentNameText));
            if (!Unchanged()) return;
            _instrumentNameText = value;
            OnInstrumentNameTextChanged(value);
            if (!Published()) return;
            OnInstrumentNameTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(InstrumentNameText));
            if (!Published()) return;
        }
    }
    partial void OnInstrumentNameTextChanging(string value);
    partial void OnInstrumentNameTextChanging(string oldValue, string newValue);
    partial void OnInstrumentNameTextChanged(string value);
    partial void OnInstrumentNameTextChanged(string oldValue, string newValue);

    public string ExpectedReturnText
    {
        get => _expectedReturnText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_expectedReturnText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _expectedReturnText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_expectedReturnText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_expectedReturnText, value);
            if (!Unchanged()) return;
            OnExpectedReturnTextChanging(value);
            if (!Unchanged()) return;
            OnExpectedReturnTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ExpectedReturnText));
            if (!Unchanged()) return;
            _expectedReturnText = value;
            OnExpectedReturnTextChanged(value);
            if (!Published()) return;
            OnExpectedReturnTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ExpectedReturnText));
            if (!Published()) return;
        }
    }
    partial void OnExpectedReturnTextChanging(string value);
    partial void OnExpectedReturnTextChanging(string oldValue, string newValue);
    partial void OnExpectedReturnTextChanged(string value);
    partial void OnExpectedReturnTextChanged(string oldValue, string newValue);

    public string DueDayText
    {
        get => _dueDayText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_dueDayText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _dueDayText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_dueDayText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_dueDayText, value);
            if (!Unchanged()) return;
            OnDueDayTextChanging(value);
            if (!Unchanged()) return;
            OnDueDayTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(DueDayText));
            if (!Unchanged()) return;
            _dueDayText = value;
            OnDueDayTextChanged(value);
            if (!Published()) return;
            OnDueDayTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(DueDayText));
            if (!Published()) return;
        }
    }
    partial void OnDueDayTextChanging(string value);
    partial void OnDueDayTextChanging(string oldValue, string newValue);
    partial void OnDueDayTextChanged(string value);
    partial void OnDueDayTextChanged(string oldValue, string newValue);

    public string OutstandingAmountText
    {
        get => _outstandingAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_outstandingAmountText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _outstandingAmountText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_outstandingAmountText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_outstandingAmountText, value);
            if (!Unchanged()) return;
            OnOutstandingAmountTextChanging(value);
            if (!Unchanged()) return;
            OnOutstandingAmountTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(OutstandingAmountText));
            if (!Unchanged()) return;
            _outstandingAmountText = value;
            OnOutstandingAmountTextChanged(value);
            if (!Published()) return;
            OnOutstandingAmountTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(OutstandingAmountText));
            if (!Published()) return;
        }
    }
    partial void OnOutstandingAmountTextChanging(string value);
    partial void OnOutstandingAmountTextChanging(string oldValue, string newValue);
    partial void OnOutstandingAmountTextChanged(string value);
    partial void OnOutstandingAmountTextChanged(string oldValue, string newValue);

    public string RemainingMonthsText
    {
        get => _remainingMonthsText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_remainingMonthsText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _remainingMonthsText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_remainingMonthsText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_remainingMonthsText, value);
            if (!Unchanged()) return;
            OnRemainingMonthsTextChanging(value);
            if (!Unchanged()) return;
            OnRemainingMonthsTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(RemainingMonthsText));
            if (!Unchanged()) return;
            _remainingMonthsText = value;
            OnRemainingMonthsTextChanged(value);
            if (!Published()) return;
            OnRemainingMonthsTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(RemainingMonthsText));
            if (!Published()) return;
        }
    }
    partial void OnRemainingMonthsTextChanging(string value);
    partial void OnRemainingMonthsTextChanging(string oldValue, string newValue);
    partial void OnRemainingMonthsTextChanged(string value);
    partial void OnRemainingMonthsTextChanged(string oldValue, string newValue);

    public string AnnualInterestRateText
    {
        get => _annualInterestRateText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_annualInterestRateText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _annualInterestRateText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_annualInterestRateText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_annualInterestRateText, value);
            if (!Unchanged()) return;
            OnAnnualInterestRateTextChanging(value);
            if (!Unchanged()) return;
            OnAnnualInterestRateTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(AnnualInterestRateText));
            if (!Unchanged()) return;
            _annualInterestRateText = value;
            OnAnnualInterestRateTextChanged(value);
            if (!Published()) return;
            OnAnnualInterestRateTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(AnnualInterestRateText));
            if (!Published()) return;
        }
    }
    partial void OnAnnualInterestRateTextChanging(string value);
    partial void OnAnnualInterestRateTextChanging(string oldValue, string newValue);
    partial void OnAnnualInterestRateTextChanged(string value);
    partial void OnAnnualInterestRateTextChanged(string oldValue, string newValue);

    public bool IsEssential
    {
        get => _isEssential;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isEssential, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isEssential;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isEssential, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isEssential, value);
            if (!Unchanged()) return;
            OnIsEssentialChanging(value);
            if (!Unchanged()) return;
            OnIsEssentialChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsEssential));
            if (!Unchanged()) return;
            _isEssential = value;
            OnIsEssentialChanged(value);
            if (!Published()) return;
            OnIsEssentialChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsEssential));
            if (!Published()) return;
        }
    }
    partial void OnIsEssentialChanging(bool value);
    partial void OnIsEssentialChanging(bool oldValue, bool newValue);
    partial void OnIsEssentialChanged(bool value);
    partial void OnIsEssentialChanged(bool oldValue, bool newValue);

    public bool IsAutoRenewing
    {
        get => _isAutoRenewing;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isAutoRenewing, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isAutoRenewing;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isAutoRenewing, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isAutoRenewing, value);
            if (!Unchanged()) return;
            OnIsAutoRenewingChanging(value);
            if (!Unchanged()) return;
            OnIsAutoRenewingChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsAutoRenewing));
            if (!Unchanged()) return;
            _isAutoRenewing = value;
            OnIsAutoRenewingChanged(value);
            if (!Published()) return;
            OnIsAutoRenewingChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsAutoRenewing));
            if (!Published()) return;
        }
    }
    partial void OnIsAutoRenewingChanging(bool value);
    partial void OnIsAutoRenewingChanging(bool oldValue, bool newValue);
    partial void OnIsAutoRenewingChanged(bool value);
    partial void OnIsAutoRenewingChanged(bool oldValue, bool newValue);

    public bool HasTrial
    {
        get => _hasTrial;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_hasTrial, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _hasTrial;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_hasTrial, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_hasTrial, value);
            if (!Unchanged()) return;
            OnHasTrialChanging(value);
            if (!Unchanged()) return;
            OnHasTrialChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(HasTrial));
            if (!Unchanged()) return;
            _hasTrial = value;
            OnHasTrialChanged(value);
            if (!Published()) return;
            OnHasTrialChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(HasTrial));
            if (!Published()) return;
        }
    }
    partial void OnHasTrialChanging(bool value);
    partial void OnHasTrialChanging(bool oldValue, bool newValue);
    partial void OnHasTrialChanged(bool value);
    partial void OnHasTrialChanged(bool oldValue, bool newValue);

    public DateTimeOffset TrialEndDate
    {
        get => _trialEndDate;
        set
        {
            if (EqualityComparer<DateTimeOffset>.Default.Equals(_trialEndDate, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _trialEndDate;
            bool Unchanged() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_trialEndDate, before);
            bool Published() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_trialEndDate, value);
            if (!Unchanged()) return;
            OnTrialEndDateChanging(value);
            if (!Unchanged()) return;
            OnTrialEndDateChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TrialEndDate));
            if (!Unchanged()) return;
            _trialEndDate = value;
            OnTrialEndDateChanged(value);
            if (!Published()) return;
            OnTrialEndDateChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TrialEndDate));
            if (!Published()) return;
        }
    }
    partial void OnTrialEndDateChanging(DateTimeOffset value);
    partial void OnTrialEndDateChanging(DateTimeOffset oldValue, DateTimeOffset newValue);
    partial void OnTrialEndDateChanged(DateTimeOffset value);
    partial void OnTrialEndDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue);

    public DateTimeOffset PriceChangeEffectiveDate
    {
        get => _priceChangeEffectiveDate;
        set
        {
            if (EqualityComparer<DateTimeOffset>.Default.Equals(_priceChangeEffectiveDate, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _priceChangeEffectiveDate;
            bool Unchanged() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_priceChangeEffectiveDate, before);
            bool Published() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_priceChangeEffectiveDate, value);
            if (!Unchanged()) return;
            OnPriceChangeEffectiveDateChanging(value);
            if (!Unchanged()) return;
            OnPriceChangeEffectiveDateChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(PriceChangeEffectiveDate));
            if (!Unchanged()) return;
            _priceChangeEffectiveDate = value;
            OnPriceChangeEffectiveDateChanged(value);
            if (!Published()) return;
            OnPriceChangeEffectiveDateChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(PriceChangeEffectiveDate));
            if (!Published()) return;
        }
    }
    partial void OnPriceChangeEffectiveDateChanging(DateTimeOffset value);
    partial void OnPriceChangeEffectiveDateChanging(DateTimeOffset oldValue, DateTimeOffset newValue);
    partial void OnPriceChangeEffectiveDateChanged(DateTimeOffset value);
    partial void OnPriceChangeEffectiveDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue);

    public string PriceChangeReasonText
    {
        get => _priceChangeReasonText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_priceChangeReasonText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _priceChangeReasonText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_priceChangeReasonText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_priceChangeReasonText, value);
            if (!Unchanged()) return;
            OnPriceChangeReasonTextChanging(value);
            if (!Unchanged()) return;
            OnPriceChangeReasonTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(PriceChangeReasonText));
            if (!Unchanged()) return;
            _priceChangeReasonText = value;
            OnPriceChangeReasonTextChanged(value);
            if (!Published()) return;
            OnPriceChangeReasonTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(PriceChangeReasonText));
            if (!Published()) return;
        }
    }
    partial void OnPriceChangeReasonTextChanging(string value);
    partial void OnPriceChangeReasonTextChanging(string oldValue, string newValue);
    partial void OnPriceChangeReasonTextChanged(string value);
    partial void OnPriceChangeReasonTextChanged(string oldValue, string newValue);

    public DateTimeOffset StartDate
    {
        get => _startDate;
        set
        {
            if (EqualityComparer<DateTimeOffset>.Default.Equals(_startDate, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _startDate;
            bool Unchanged() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_startDate, before);
            bool Published() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_startDate, value);
            if (!Unchanged()) return;
            OnStartDateChanging(value);
            if (!Unchanged()) return;
            OnStartDateChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(StartDate));
            if (!Unchanged()) return;
            _startDate = value;
            OnStartDateChanged(value);
            if (!Published()) return;
            OnStartDateChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(StartDate));
            if (!Published()) return;
        }
    }
    partial void OnStartDateChanging(DateTimeOffset value);
    partial void OnStartDateChanging(DateTimeOffset oldValue, DateTimeOffset newValue);
    partial void OnStartDateChanged(DateTimeOffset value);
    partial void OnStartDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue);

    public bool HasEndDate
    {
        get => _hasEndDate;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_hasEndDate, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _hasEndDate;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_hasEndDate, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_hasEndDate, value);
            if (!Unchanged()) return;
            OnHasEndDateChanging(value);
            if (!Unchanged()) return;
            OnHasEndDateChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(HasEndDate));
            if (!Unchanged()) return;
            _hasEndDate = value;
            OnHasEndDateChanged(value);
            if (!Published()) return;
            OnHasEndDateChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(HasEndDate));
            if (!Published()) return;
        }
    }
    partial void OnHasEndDateChanging(bool value);
    partial void OnHasEndDateChanging(bool oldValue, bool newValue);
    partial void OnHasEndDateChanged(bool value);
    partial void OnHasEndDateChanged(bool oldValue, bool newValue);

    public DateTimeOffset EndDate
    {
        get => _endDate;
        set
        {
            if (EqualityComparer<DateTimeOffset>.Default.Equals(_endDate, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _endDate;
            bool Unchanged() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_endDate, before);
            bool Published() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_endDate, value);
            if (!Unchanged()) return;
            OnEndDateChanging(value);
            if (!Unchanged()) return;
            OnEndDateChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(EndDate));
            if (!Unchanged()) return;
            _endDate = value;
            OnEndDateChanged(value);
            if (!Published()) return;
            OnEndDateChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(EndDate));
            if (!Published()) return;
        }
    }
    partial void OnEndDateChanging(DateTimeOffset value);
    partial void OnEndDateChanging(DateTimeOffset oldValue, DateTimeOffset newValue);
    partial void OnEndDateChanged(DateTimeOffset value);
    partial void OnEndDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue);

    public DateTimeOffset NextBillingDate
    {
        get => _nextBillingDate;
        set
        {
            if (EqualityComparer<DateTimeOffset>.Default.Equals(_nextBillingDate, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _nextBillingDate;
            bool Unchanged() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_nextBillingDate, before);
            bool Published() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_nextBillingDate, value);
            if (!Unchanged()) return;
            OnNextBillingDateChanging(value);
            if (!Unchanged()) return;
            OnNextBillingDateChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(NextBillingDate));
            if (!Unchanged()) return;
            _nextBillingDate = value;
            OnNextBillingDateChanged(value);
            if (!Published()) return;
            OnNextBillingDateChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(NextBillingDate));
            if (!Published()) return;
        }
    }
    partial void OnNextBillingDateChanging(DateTimeOffset value);
    partial void OnNextBillingDateChanging(DateTimeOffset oldValue, DateTimeOffset newValue);
    partial void OnNextBillingDateChanged(DateTimeOffset value);
    partial void OnNextBillingDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue);

    public InvestmentInstrumentChoice? SelectedInvestmentInstrument
    {
        get => _selectedInvestmentInstrument;
        set
        {
            if (EqualityComparer<InvestmentInstrumentChoice?>.Default.Equals(_selectedInvestmentInstrument, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedInvestmentInstrument;
            bool Unchanged() => Owns() && EqualityComparer<InvestmentInstrumentChoice?>.Default.Equals(_selectedInvestmentInstrument, before);
            bool Published() => Owns() && EqualityComparer<InvestmentInstrumentChoice?>.Default.Equals(_selectedInvestmentInstrument, value);
            if (!Unchanged()) return;
            OnSelectedInvestmentInstrumentChanging(value);
            if (!Unchanged()) return;
            OnSelectedInvestmentInstrumentChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedInvestmentInstrument));
            if (!Unchanged()) return;
            _selectedInvestmentInstrument = value;
            OnSelectedInvestmentInstrumentChanged(value);
            if (!Published()) return;
            OnSelectedInvestmentInstrumentChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedInvestmentInstrument));
            if (!Published()) return;
        }
    }
    partial void OnSelectedInvestmentInstrumentChanging(InvestmentInstrumentChoice? value);
    partial void OnSelectedInvestmentInstrumentChanging(InvestmentInstrumentChoice? oldValue, InvestmentInstrumentChoice? newValue);
    partial void OnSelectedInvestmentInstrumentChanged(InvestmentInstrumentChoice? value);
    partial void OnSelectedInvestmentInstrumentChanged(InvestmentInstrumentChoice? oldValue, InvestmentInstrumentChoice? newValue);

    public SavingInstrumentChoice? SelectedSavingInstrument
    {
        get => _selectedSavingInstrument;
        set
        {
            if (EqualityComparer<SavingInstrumentChoice?>.Default.Equals(_selectedSavingInstrument, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedSavingInstrument;
            bool Unchanged() => Owns() && EqualityComparer<SavingInstrumentChoice?>.Default.Equals(_selectedSavingInstrument, before);
            bool Published() => Owns() && EqualityComparer<SavingInstrumentChoice?>.Default.Equals(_selectedSavingInstrument, value);
            if (!Unchanged()) return;
            OnSelectedSavingInstrumentChanging(value);
            if (!Unchanged()) return;
            OnSelectedSavingInstrumentChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedSavingInstrument));
            if (!Unchanged()) return;
            _selectedSavingInstrument = value;
            OnSelectedSavingInstrumentChanged(value);
            if (!Published()) return;
            OnSelectedSavingInstrumentChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedSavingInstrument));
            if (!Published()) return;
        }
    }
    partial void OnSelectedSavingInstrumentChanging(SavingInstrumentChoice? value);
    partial void OnSelectedSavingInstrumentChanging(SavingInstrumentChoice? oldValue, SavingInstrumentChoice? newValue);
    partial void OnSelectedSavingInstrumentChanged(SavingInstrumentChoice? value);
    partial void OnSelectedSavingInstrumentChanged(SavingInstrumentChoice? oldValue, SavingInstrumentChoice? newValue);

    public PlanLinkChoice? SelectedGoal
    {
        get => _selectedGoal;
        set
        {
            if (EqualityComparer<PlanLinkChoice?>.Default.Equals(_selectedGoal, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedGoal;
            bool Unchanged() => Owns() && EqualityComparer<PlanLinkChoice?>.Default.Equals(_selectedGoal, before);
            bool Published() => Owns() && EqualityComparer<PlanLinkChoice?>.Default.Equals(_selectedGoal, value);
            if (!Unchanged()) return;
            OnSelectedGoalChanging(value);
            if (!Unchanged()) return;
            OnSelectedGoalChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedGoal));
            if (!Unchanged()) return;
            _selectedGoal = value;
            OnSelectedGoalChanged(value);
            if (!Published()) return;
            OnSelectedGoalChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedGoal));
            if (!Published()) return;
        }
    }
    partial void OnSelectedGoalChanging(PlanLinkChoice? value);
    partial void OnSelectedGoalChanging(PlanLinkChoice? oldValue, PlanLinkChoice? newValue);
    partial void OnSelectedGoalChanged(PlanLinkChoice? value);
    partial void OnSelectedGoalChanged(PlanLinkChoice? oldValue, PlanLinkChoice? newValue);

    public PlanLinkChoice? SelectedAsset
    {
        get => _selectedAsset;
        set
        {
            if (EqualityComparer<PlanLinkChoice?>.Default.Equals(_selectedAsset, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _selectedAsset;
            bool Unchanged() => Owns() && EqualityComparer<PlanLinkChoice?>.Default.Equals(_selectedAsset, before);
            bool Published() => Owns() && EqualityComparer<PlanLinkChoice?>.Default.Equals(_selectedAsset, value);
            if (!Unchanged()) return;
            OnSelectedAssetChanging(value);
            if (!Unchanged()) return;
            OnSelectedAssetChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedAsset));
            if (!Unchanged()) return;
            _selectedAsset = value;
            OnSelectedAssetChanged(value);
            if (!Published()) return;
            OnSelectedAssetChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedAsset));
            if (!Published()) return;
        }
    }
    partial void OnSelectedAssetChanging(PlanLinkChoice? value);
    partial void OnSelectedAssetChanging(PlanLinkChoice? oldValue, PlanLinkChoice? newValue);
    partial void OnSelectedAssetChanged(PlanLinkChoice? value);
    partial void OnSelectedAssetChanged(PlanLinkChoice? oldValue, PlanLinkChoice? newValue);

    public bool IsCurrencyWarningVisible
    {
        get => _isCurrencyWarningVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isCurrencyWarningVisible, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isCurrencyWarningVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isCurrencyWarningVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isCurrencyWarningVisible, value);
            if (!Unchanged()) return;
            OnIsCurrencyWarningVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsCurrencyWarningVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsCurrencyWarningVisible));
            if (!Unchanged()) return;
            _isCurrencyWarningVisible = value;
            OnIsCurrencyWarningVisibleChanged(value);
            if (!Published()) return;
            OnIsCurrencyWarningVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsCurrencyWarningVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsCurrencyWarningVisibleChanging(bool value);
    partial void OnIsCurrencyWarningVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsCurrencyWarningVisibleChanged(bool value);
    partial void OnIsCurrencyWarningVisibleChanged(bool oldValue, bool newValue);

    public string CurrencyWarningText
    {
        get => _currencyWarningText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_currencyWarningText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _currencyWarningText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_currencyWarningText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_currencyWarningText, value);
            if (!Unchanged()) return;
            OnCurrencyWarningTextChanging(value);
            if (!Unchanged()) return;
            OnCurrencyWarningTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CurrencyWarningText));
            if (!Unchanged()) return;
            _currencyWarningText = value;
            OnCurrencyWarningTextChanged(value);
            if (!Published()) return;
            OnCurrencyWarningTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(CurrencyWarningText));
            if (!Published()) return;
        }
    }
    partial void OnCurrencyWarningTextChanging(string value);
    partial void OnCurrencyWarningTextChanging(string oldValue, string newValue);
    partial void OnCurrencyWarningTextChanged(string value);
    partial void OnCurrencyWarningTextChanged(string oldValue, string newValue);

    public string ExchangeRateProvenanceText
    {
        get => _exchangeRateProvenanceText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_exchangeRateProvenanceText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _exchangeRateProvenanceText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_exchangeRateProvenanceText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_exchangeRateProvenanceText, value);
            if (!Unchanged()) return;
            OnExchangeRateProvenanceTextChanging(value);
            if (!Unchanged()) return;
            OnExchangeRateProvenanceTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ExchangeRateProvenanceText));
            if (!Unchanged()) return;
            _exchangeRateProvenanceText = value;
            OnExchangeRateProvenanceTextChanged(value);
            if (!Published()) return;
            OnExchangeRateProvenanceTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ExchangeRateProvenanceText));
            if (!Published()) return;
        }
    }
    partial void OnExchangeRateProvenanceTextChanging(string value);
    partial void OnExchangeRateProvenanceTextChanging(string oldValue, string newValue);
    partial void OnExchangeRateProvenanceTextChanged(string value);
    partial void OnExchangeRateProvenanceTextChanged(string oldValue, string newValue);

    private sealed record StagedFormHook(string Property, object? Value);
    private StagedFormHook? _stagedFormHook;
    private bool ConsumeStagedFormHook(string property, object? value)
    {
        var original = _stagedFormHook;
        if (original is null || original.Property != property || !ReferenceEquals(original.Value, value)) return false;
        _stagedFormHook = null; // Consume before any ordinary derived-hook callback can reenter.
        return true;
    }

    internal Task? LastOriginalCategoryLoadTask { get; private set; }
    private void InvokeStagedIncomeHook(FrequencyChoice? value)
    {
        var previous = _stagedFormHook; var token = new StagedFormHook(nameof(SelectedIncomeFrequency), value); _stagedFormHook = token;
        try { OnSelectedIncomeFrequencyChanged(value); }
        finally { if (ReferenceEquals(_stagedFormHook, token)) _stagedFormHook = previous; }
    }
    private void InvokeStagedScheduleHook(FrequencyChoice? value)
    {
        var previous = _stagedFormHook; var token = new StagedFormHook(nameof(SelectedScheduleFrequency), value); _stagedFormHook = token;
        try { OnSelectedScheduleFrequencyChanged(value); }
        finally { if (ReferenceEquals(_stagedFormHook, token)) _stagedFormHook = previous; }
    }
    private void InvokeStagedAccountHook(AccountChoice? value)
    {
        var previous = _stagedFormHook; var token = new StagedFormHook(nameof(SelectedAccount), value); _stagedFormHook = token;
        try { OnSelectedAccountChanged(value); }
        finally { if (ReferenceEquals(_stagedFormHook, token)) _stagedFormHook = previous; }
    }
    private bool PublishFormCopy(PublicationOwner owner, FinanceFormRawInput before, FinanceMainRawInput raw,
        string title, string button, string status, bool preserveUnselected = false)
    {
        var accounts = AccountChoices; var goals = GoalChoices; var assets = AssetChoices; var previousSources = SourceAccountChoices;
        var destination = accounts.FirstOrDefault(choice => choice.Id == raw.SelectedAccountId);
        var sources = new ObservableCollection<AccountChoice>(GetSourceAccountChoices(destination));
        var oldNameText = _nameText; string newNameText = raw.NameText;
        var oldCategoryText = _categoryText; string newCategoryText = raw.CategoryText;
        var oldAmountText = _amountText; string newAmountText = raw.AmountText;
        var oldGrossAmountText = _grossAmountText; string newGrossAmountText = raw.GrossAmountText;
        var oldTaxWithheldAmountText = _taxWithheldAmountText; string newTaxWithheldAmountText = raw.TaxWithheldAmountText;
        var oldSelectedIncomeFrequency = _selectedIncomeFrequency; FrequencyChoice? newSelectedIncomeFrequency = IncomeFrequencyChoices.FirstOrDefault(choice => choice.Value == raw.SelectedIncomeFrequency);
        var oldSelectedScheduleFrequency = _selectedScheduleFrequency; FrequencyChoice? newSelectedScheduleFrequency = ScheduleFrequencyChoices.FirstOrDefault(choice => choice.Value == raw.SelectedScheduleFrequency);
        var oldEveryNMonthsText = _everyNMonthsText; string newEveryNMonthsText = raw.EveryNMonthsText;
        var oldSelectedAccount = _selectedAccount; AccountChoice? newSelectedAccount = destination;
        var oldSelectedSourceAccount = _selectedSourceAccount; AccountChoice? newSelectedSourceAccount = preserveUnselected && raw.SelectedSourceAccountId is null ? null : sources.FirstOrDefault(choice => choice.Id == raw.SelectedSourceAccountId) ?? sources.FirstOrDefault();
        var oldInstrumentNameText = _instrumentNameText; string newInstrumentNameText = raw.InstrumentNameText;
        var oldExpectedReturnText = _expectedReturnText; string newExpectedReturnText = raw.ExpectedReturnText;
        var oldDueDayText = _dueDayText; string newDueDayText = raw.DueDayText;
        var oldOutstandingAmountText = _outstandingAmountText; string newOutstandingAmountText = raw.OutstandingAmountText;
        var oldRemainingMonthsText = _remainingMonthsText; string newRemainingMonthsText = raw.RemainingMonthsText;
        var oldAnnualInterestRateText = _annualInterestRateText; string newAnnualInterestRateText = raw.AnnualInterestRateText;
        var oldIsEssential = _isEssential; bool newIsEssential = raw.IsEssential;
        var oldIsAutoRenewing = _isAutoRenewing; bool newIsAutoRenewing = raw.IsAutoRenewing;
        var oldHasTrial = _hasTrial; bool newHasTrial = raw.HasTrial;
        var oldTrialEndDate = _trialEndDate; DateTimeOffset newTrialEndDate = raw.TrialEndDate;
        var oldPriceChangeEffectiveDate = _priceChangeEffectiveDate; DateTimeOffset newPriceChangeEffectiveDate = raw.PriceChangeEffectiveDate;
        var oldPriceChangeReasonText = _priceChangeReasonText; string newPriceChangeReasonText = raw.PriceChangeReasonText;
        var oldStartDate = _startDate; DateTimeOffset newStartDate = raw.StartDate;
        var oldHasEndDate = _hasEndDate; bool newHasEndDate = raw.HasEndDate;
        var oldEndDate = _endDate; DateTimeOffset newEndDate = raw.EndDate;
        var oldNextBillingDate = _nextBillingDate; DateTimeOffset newNextBillingDate = raw.NextBillingDate;
        var oldSelectedInvestmentInstrument = _selectedInvestmentInstrument; InvestmentInstrumentChoice? newSelectedInvestmentInstrument = InvestmentInstrumentChoices.FirstOrDefault(choice => choice.Value == raw.SelectedInvestmentInstrument);
        var oldSelectedSavingInstrument = _selectedSavingInstrument; SavingInstrumentChoice? newSelectedSavingInstrument = SavingInstrumentChoices.FirstOrDefault(choice => choice.Value == raw.SelectedSavingInstrument);
        var oldSelectedGoal = _selectedGoal; PlanLinkChoice? newSelectedGoal = GoalChoices.FirstOrDefault(choice => choice.Id == raw.SelectedGoalId) ?? GoalChoices.FirstOrDefault();
        var oldSelectedAsset = _selectedAsset; PlanLinkChoice? newSelectedAsset = AssetChoices.FirstOrDefault(choice => choice.Id == raw.SelectedAssetId) ?? AssetChoices.FirstOrDefault();
        var oldIsEditing = _isEditing; bool newIsEditing = raw.IsEditing;
        var oldFormTitle = _formTitle; string newFormTitle = title;
        var oldActionButtonText = _actionButtonText; string newActionButtonText = button;
        var oldStatus = _status; string newStatus = status;
        raw = raw with
        {
            SelectedAccountId = newSelectedAccount?.Id,
            SelectedAccountCurrency = newSelectedAccount?.Currency,
            SelectedSourceAccountId = newSelectedSourceAccount?.Id,
            SelectedIncomeFrequency = newSelectedIncomeFrequency?.Value,
            SelectedScheduleFrequency = newSelectedScheduleFrequency?.Value,
            SelectedInvestmentInstrument = newSelectedInvestmentInstrument?.Value,
            SelectedSavingInstrument = newSelectedSavingInstrument?.Value,
            SelectedGoalId = newSelectedGoal?.Id,
            SelectedAssetId = newSelectedAsset?.Id
        };
        var expected = new FinanceFormRawInput(raw, before.Rows);
        bool SameRoots() => ReferenceEquals(accounts, AccountChoices) && ReferenceEquals(goals, GoalChoices) && ReferenceEquals(assets, AssetChoices);
        bool BeforeChoices() => ReferenceEquals(_selectedIncomeFrequency, oldSelectedIncomeFrequency) &&
            ReferenceEquals(_selectedScheduleFrequency, oldSelectedScheduleFrequency) &&
            ReferenceEquals(_selectedAccount, oldSelectedAccount) &&
            ReferenceEquals(_selectedSourceAccount, oldSelectedSourceAccount) &&
            ReferenceEquals(_selectedInvestmentInstrument, oldSelectedInvestmentInstrument) &&
            ReferenceEquals(_selectedSavingInstrument, oldSelectedSavingInstrument) &&
            ReferenceEquals(_selectedGoal, oldSelectedGoal) &&
            ReferenceEquals(_selectedAsset, oldSelectedAsset);
        bool PublishedChoices() => ReferenceEquals(_selectedIncomeFrequency, newSelectedIncomeFrequency) &&
            ReferenceEquals(_selectedScheduleFrequency, newSelectedScheduleFrequency) &&
            ReferenceEquals(_selectedAccount, newSelectedAccount) &&
            ReferenceEquals(_selectedSourceAccount, newSelectedSourceAccount) &&
            ReferenceEquals(_selectedInvestmentInstrument, newSelectedInvestmentInstrument) &&
            ReferenceEquals(_selectedSavingInstrument, newSelectedSavingInstrument) &&
            ReferenceEquals(_selectedGoal, newSelectedGoal) &&
            ReferenceEquals(_selectedAsset, newSelectedAsset);
        bool Before() => IsCurrentPublicationOwner(owner) && SameRoots() && BeforeChoices() && ReferenceEquals(previousSources, SourceAccountChoices) && SameVisibleFinanceInput(before, CaptureRawRecoveryInput()) && _status == oldStatus && _formTitle == oldFormTitle && _actionButtonText == oldActionButtonText;
        bool Published() => IsCurrentPublicationOwner(owner) && SameRoots() && PublishedChoices() && ReferenceEquals(sources, SourceAccountChoices) && SameVisibleFinanceInput(expected, CaptureRawRecoveryInput()) && _formTitle == title && _actionButtonText == button && _status == status;
        if (!Before()) return false;
        if (!EqualityComparer<string>.Default.Equals(oldNameText, newNameText))
        {
            OnNameTextChanging(newNameText); if (!Before()) return false;
            OnNameTextChanging(oldNameText, newNameText); if (!Before()) return false;
            OnPropertyChanging(nameof(NameText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldCategoryText, newCategoryText))
        {
            OnCategoryTextChanging(newCategoryText); if (!Before()) return false;
            OnCategoryTextChanging(oldCategoryText, newCategoryText); if (!Before()) return false;
            OnPropertyChanging(nameof(CategoryText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldAmountText, newAmountText))
        {
            OnAmountTextChanging(newAmountText); if (!Before()) return false;
            OnAmountTextChanging(oldAmountText, newAmountText); if (!Before()) return false;
            OnPropertyChanging(nameof(AmountText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldGrossAmountText, newGrossAmountText))
        {
            OnGrossAmountTextChanging(newGrossAmountText); if (!Before()) return false;
            OnGrossAmountTextChanging(oldGrossAmountText, newGrossAmountText); if (!Before()) return false;
            OnPropertyChanging(nameof(GrossAmountText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldTaxWithheldAmountText, newTaxWithheldAmountText))
        {
            OnTaxWithheldAmountTextChanging(newTaxWithheldAmountText); if (!Before()) return false;
            OnTaxWithheldAmountTextChanging(oldTaxWithheldAmountText, newTaxWithheldAmountText); if (!Before()) return false;
            OnPropertyChanging(nameof(TaxWithheldAmountText)); if (!Before()) return false;
        }
        if (!EqualityComparer<FrequencyChoice?>.Default.Equals(oldSelectedIncomeFrequency, newSelectedIncomeFrequency))
        {
            OnSelectedIncomeFrequencyChanging(newSelectedIncomeFrequency); if (!Before()) return false;
            OnSelectedIncomeFrequencyChanging(oldSelectedIncomeFrequency, newSelectedIncomeFrequency); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedIncomeFrequency)); if (!Before()) return false;
        }
        if (!EqualityComparer<FrequencyChoice?>.Default.Equals(oldSelectedScheduleFrequency, newSelectedScheduleFrequency))
        {
            OnSelectedScheduleFrequencyChanging(newSelectedScheduleFrequency); if (!Before()) return false;
            OnSelectedScheduleFrequencyChanging(oldSelectedScheduleFrequency, newSelectedScheduleFrequency); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedScheduleFrequency)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldEveryNMonthsText, newEveryNMonthsText))
        {
            OnEveryNMonthsTextChanging(newEveryNMonthsText); if (!Before()) return false;
            OnEveryNMonthsTextChanging(oldEveryNMonthsText, newEveryNMonthsText); if (!Before()) return false;
            OnPropertyChanging(nameof(EveryNMonthsText)); if (!Before()) return false;
        }
        if (!EqualityComparer<AccountChoice?>.Default.Equals(oldSelectedAccount, newSelectedAccount))
        {
            OnSelectedAccountChanging(newSelectedAccount); if (!Before()) return false;
            OnSelectedAccountChanging(oldSelectedAccount, newSelectedAccount); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedAccount)); if (!Before()) return false;
        }
        if (!EqualityComparer<AccountChoice?>.Default.Equals(oldSelectedSourceAccount, newSelectedSourceAccount))
        {
            OnSelectedSourceAccountChanging(newSelectedSourceAccount); if (!Before()) return false;
            OnSelectedSourceAccountChanging(oldSelectedSourceAccount, newSelectedSourceAccount); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedSourceAccount)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldInstrumentNameText, newInstrumentNameText))
        {
            OnInstrumentNameTextChanging(newInstrumentNameText); if (!Before()) return false;
            OnInstrumentNameTextChanging(oldInstrumentNameText, newInstrumentNameText); if (!Before()) return false;
            OnPropertyChanging(nameof(InstrumentNameText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldExpectedReturnText, newExpectedReturnText))
        {
            OnExpectedReturnTextChanging(newExpectedReturnText); if (!Before()) return false;
            OnExpectedReturnTextChanging(oldExpectedReturnText, newExpectedReturnText); if (!Before()) return false;
            OnPropertyChanging(nameof(ExpectedReturnText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldDueDayText, newDueDayText))
        {
            OnDueDayTextChanging(newDueDayText); if (!Before()) return false;
            OnDueDayTextChanging(oldDueDayText, newDueDayText); if (!Before()) return false;
            OnPropertyChanging(nameof(DueDayText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldOutstandingAmountText, newOutstandingAmountText))
        {
            OnOutstandingAmountTextChanging(newOutstandingAmountText); if (!Before()) return false;
            OnOutstandingAmountTextChanging(oldOutstandingAmountText, newOutstandingAmountText); if (!Before()) return false;
            OnPropertyChanging(nameof(OutstandingAmountText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldRemainingMonthsText, newRemainingMonthsText))
        {
            OnRemainingMonthsTextChanging(newRemainingMonthsText); if (!Before()) return false;
            OnRemainingMonthsTextChanging(oldRemainingMonthsText, newRemainingMonthsText); if (!Before()) return false;
            OnPropertyChanging(nameof(RemainingMonthsText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldAnnualInterestRateText, newAnnualInterestRateText))
        {
            OnAnnualInterestRateTextChanging(newAnnualInterestRateText); if (!Before()) return false;
            OnAnnualInterestRateTextChanging(oldAnnualInterestRateText, newAnnualInterestRateText); if (!Before()) return false;
            OnPropertyChanging(nameof(AnnualInterestRateText)); if (!Before()) return false;
        }
        if (!EqualityComparer<bool>.Default.Equals(oldIsEssential, newIsEssential))
        {
            OnIsEssentialChanging(newIsEssential); if (!Before()) return false;
            OnIsEssentialChanging(oldIsEssential, newIsEssential); if (!Before()) return false;
            OnPropertyChanging(nameof(IsEssential)); if (!Before()) return false;
        }
        if (!EqualityComparer<bool>.Default.Equals(oldIsAutoRenewing, newIsAutoRenewing))
        {
            OnIsAutoRenewingChanging(newIsAutoRenewing); if (!Before()) return false;
            OnIsAutoRenewingChanging(oldIsAutoRenewing, newIsAutoRenewing); if (!Before()) return false;
            OnPropertyChanging(nameof(IsAutoRenewing)); if (!Before()) return false;
        }
        if (!EqualityComparer<bool>.Default.Equals(oldHasTrial, newHasTrial))
        {
            OnHasTrialChanging(newHasTrial); if (!Before()) return false;
            OnHasTrialChanging(oldHasTrial, newHasTrial); if (!Before()) return false;
            OnPropertyChanging(nameof(HasTrial)); if (!Before()) return false;
        }
        if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldTrialEndDate, newTrialEndDate))
        {
            OnTrialEndDateChanging(newTrialEndDate); if (!Before()) return false;
            OnTrialEndDateChanging(oldTrialEndDate, newTrialEndDate); if (!Before()) return false;
            OnPropertyChanging(nameof(TrialEndDate)); if (!Before()) return false;
        }
        if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldPriceChangeEffectiveDate, newPriceChangeEffectiveDate))
        {
            OnPriceChangeEffectiveDateChanging(newPriceChangeEffectiveDate); if (!Before()) return false;
            OnPriceChangeEffectiveDateChanging(oldPriceChangeEffectiveDate, newPriceChangeEffectiveDate); if (!Before()) return false;
            OnPropertyChanging(nameof(PriceChangeEffectiveDate)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldPriceChangeReasonText, newPriceChangeReasonText))
        {
            OnPriceChangeReasonTextChanging(newPriceChangeReasonText); if (!Before()) return false;
            OnPriceChangeReasonTextChanging(oldPriceChangeReasonText, newPriceChangeReasonText); if (!Before()) return false;
            OnPropertyChanging(nameof(PriceChangeReasonText)); if (!Before()) return false;
        }
        if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldStartDate, newStartDate))
        {
            OnStartDateChanging(newStartDate); if (!Before()) return false;
            OnStartDateChanging(oldStartDate, newStartDate); if (!Before()) return false;
            OnPropertyChanging(nameof(StartDate)); if (!Before()) return false;
        }
        if (!EqualityComparer<bool>.Default.Equals(oldHasEndDate, newHasEndDate))
        {
            OnHasEndDateChanging(newHasEndDate); if (!Before()) return false;
            OnHasEndDateChanging(oldHasEndDate, newHasEndDate); if (!Before()) return false;
            OnPropertyChanging(nameof(HasEndDate)); if (!Before()) return false;
        }
        if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldEndDate, newEndDate))
        {
            OnEndDateChanging(newEndDate); if (!Before()) return false;
            OnEndDateChanging(oldEndDate, newEndDate); if (!Before()) return false;
            OnPropertyChanging(nameof(EndDate)); if (!Before()) return false;
        }
        if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldNextBillingDate, newNextBillingDate))
        {
            OnNextBillingDateChanging(newNextBillingDate); if (!Before()) return false;
            OnNextBillingDateChanging(oldNextBillingDate, newNextBillingDate); if (!Before()) return false;
            OnPropertyChanging(nameof(NextBillingDate)); if (!Before()) return false;
        }
        if (!EqualityComparer<InvestmentInstrumentChoice?>.Default.Equals(oldSelectedInvestmentInstrument, newSelectedInvestmentInstrument))
        {
            OnSelectedInvestmentInstrumentChanging(newSelectedInvestmentInstrument); if (!Before()) return false;
            OnSelectedInvestmentInstrumentChanging(oldSelectedInvestmentInstrument, newSelectedInvestmentInstrument); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedInvestmentInstrument)); if (!Before()) return false;
        }
        if (!EqualityComparer<SavingInstrumentChoice?>.Default.Equals(oldSelectedSavingInstrument, newSelectedSavingInstrument))
        {
            OnSelectedSavingInstrumentChanging(newSelectedSavingInstrument); if (!Before()) return false;
            OnSelectedSavingInstrumentChanging(oldSelectedSavingInstrument, newSelectedSavingInstrument); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedSavingInstrument)); if (!Before()) return false;
        }
        if (!EqualityComparer<PlanLinkChoice?>.Default.Equals(oldSelectedGoal, newSelectedGoal))
        {
            OnSelectedGoalChanging(newSelectedGoal); if (!Before()) return false;
            OnSelectedGoalChanging(oldSelectedGoal, newSelectedGoal); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedGoal)); if (!Before()) return false;
        }
        if (!EqualityComparer<PlanLinkChoice?>.Default.Equals(oldSelectedAsset, newSelectedAsset))
        {
            OnSelectedAssetChanging(newSelectedAsset); if (!Before()) return false;
            OnSelectedAssetChanging(oldSelectedAsset, newSelectedAsset); if (!Before()) return false;
            OnPropertyChanging(nameof(SelectedAsset)); if (!Before()) return false;
        }
        if (!EqualityComparer<bool>.Default.Equals(oldIsEditing, newIsEditing))
        {
            OnIsEditingChanging(newIsEditing); if (!Before()) return false;
            OnIsEditingChanging(oldIsEditing, newIsEditing); if (!Before()) return false;
            OnPropertyChanging(nameof(IsEditing)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldFormTitle, newFormTitle))
        {
            OnFormTitleChanging(newFormTitle); if (!Before()) return false;
            OnFormTitleChanging(oldFormTitle, newFormTitle); if (!Before()) return false;
            OnPropertyChanging(nameof(FormTitle)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldActionButtonText, newActionButtonText))
        {
            OnActionButtonTextChanging(newActionButtonText); if (!Before()) return false;
            OnActionButtonTextChanging(oldActionButtonText, newActionButtonText); if (!Before()) return false;
            OnPropertyChanging(nameof(ActionButtonText)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(oldStatus, newStatus))
        {
            OnStatusChanging(newStatus); if (!Before()) return false;
            OnStatusChanging(oldStatus, newStatus); if (!Before()) return false;
            OnPropertyChanging(nameof(Status)); if (!Before()) return false;
        }
        OnPropertyChanging(nameof(SourceAccountChoices)); if (!Before()) return false;
        _editingItemId = raw.EditingItemId; _editingCurrency = raw.EditingCurrency; _editingIncomeFrequency = raw.EditingIncomeFrequency;
        _editingOwnerId = raw.EditingOwnerId; _editingAccountId = raw.EditingAccountId; _editingSourceAccountId = raw.EditingSourceAccountId;
        _editingExpectedDayOfMonth = raw.EditingExpectedDayOfMonth; _editingStartDate = raw.EditingStartDate; _editingEndDate = raw.EditingEndDate;
        _nameText = newNameText;
        _categoryText = newCategoryText;
        _amountText = newAmountText;
        _grossAmountText = newGrossAmountText;
        _taxWithheldAmountText = newTaxWithheldAmountText;
        _selectedIncomeFrequency = newSelectedIncomeFrequency;
        _selectedScheduleFrequency = newSelectedScheduleFrequency;
        _everyNMonthsText = newEveryNMonthsText;
        _selectedAccount = newSelectedAccount;
        _selectedSourceAccount = newSelectedSourceAccount;
        _instrumentNameText = newInstrumentNameText;
        _expectedReturnText = newExpectedReturnText;
        _dueDayText = newDueDayText;
        _outstandingAmountText = newOutstandingAmountText;
        _remainingMonthsText = newRemainingMonthsText;
        _annualInterestRateText = newAnnualInterestRateText;
        _isEssential = newIsEssential;
        _isAutoRenewing = newIsAutoRenewing;
        _hasTrial = newHasTrial;
        _trialEndDate = newTrialEndDate;
        _priceChangeEffectiveDate = newPriceChangeEffectiveDate;
        _priceChangeReasonText = newPriceChangeReasonText;
        _startDate = newStartDate;
        _hasEndDate = newHasEndDate;
        _endDate = newEndDate;
        _nextBillingDate = newNextBillingDate;
        _selectedInvestmentInstrument = newSelectedInvestmentInstrument;
        _selectedSavingInstrument = newSelectedSavingInstrument;
        _selectedGoal = newSelectedGoal;
        _selectedAsset = newSelectedAsset;
        _isEditing = newIsEditing;
        _formTitle = newFormTitle;
        _actionButtonText = newActionButtonText;
        _status = newStatus;
        SourceAccountChoices = sources;
        {
            if (!EqualityComparer<string>.Default.Equals(oldNameText, newNameText))
            {
                OnNameTextChanged(newNameText); if (!Published()) return false;
                OnNameTextChanged(oldNameText, newNameText); if (!Published()) return false;
                OnPropertyChanged(nameof(NameText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldCategoryText, newCategoryText))
            {
                OnCategoryTextChanged(newCategoryText); if (!Published()) return false;
                OnCategoryTextChanged(oldCategoryText, newCategoryText); if (!Published()) return false;
                OnPropertyChanged(nameof(CategoryText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldAmountText, newAmountText))
            {
                OnAmountTextChanged(newAmountText); if (!Published()) return false;
                OnAmountTextChanged(oldAmountText, newAmountText); if (!Published()) return false;
                OnPropertyChanged(nameof(AmountText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldGrossAmountText, newGrossAmountText))
            {
                OnGrossAmountTextChanged(newGrossAmountText); if (!Published()) return false;
                OnGrossAmountTextChanged(oldGrossAmountText, newGrossAmountText); if (!Published()) return false;
                OnPropertyChanged(nameof(GrossAmountText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldTaxWithheldAmountText, newTaxWithheldAmountText))
            {
                OnTaxWithheldAmountTextChanged(newTaxWithheldAmountText); if (!Published()) return false;
                OnTaxWithheldAmountTextChanged(oldTaxWithheldAmountText, newTaxWithheldAmountText); if (!Published()) return false;
                OnPropertyChanged(nameof(TaxWithheldAmountText)); if (!Published()) return false;
            }
            if (!EqualityComparer<FrequencyChoice?>.Default.Equals(oldSelectedIncomeFrequency, newSelectedIncomeFrequency))
            {
                InvokeStagedIncomeHook(newSelectedIncomeFrequency); if (!Published()) return false;
                OnSelectedIncomeFrequencyChanged(oldSelectedIncomeFrequency, newSelectedIncomeFrequency); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedIncomeFrequency)); if (!Published()) return false;
            }
            if (!EqualityComparer<FrequencyChoice?>.Default.Equals(oldSelectedScheduleFrequency, newSelectedScheduleFrequency))
            {
                InvokeStagedScheduleHook(newSelectedScheduleFrequency); if (!Published()) return false;
                OnSelectedScheduleFrequencyChanged(oldSelectedScheduleFrequency, newSelectedScheduleFrequency); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedScheduleFrequency)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldEveryNMonthsText, newEveryNMonthsText))
            {
                OnEveryNMonthsTextChanged(newEveryNMonthsText); if (!Published()) return false;
                OnEveryNMonthsTextChanged(oldEveryNMonthsText, newEveryNMonthsText); if (!Published()) return false;
                OnPropertyChanged(nameof(EveryNMonthsText)); if (!Published()) return false;
            }
            if (!EqualityComparer<AccountChoice?>.Default.Equals(oldSelectedAccount, newSelectedAccount))
            {
                InvokeStagedAccountHook(newSelectedAccount); if (!Published()) return false;
                OnSelectedAccountChanged(oldSelectedAccount, newSelectedAccount); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedAccount)); if (!Published()) return false;
            }
            if (!EqualityComparer<AccountChoice?>.Default.Equals(oldSelectedSourceAccount, newSelectedSourceAccount))
            {
                OnSelectedSourceAccountChanged(newSelectedSourceAccount); if (!Published()) return false;
                OnSelectedSourceAccountChanged(oldSelectedSourceAccount, newSelectedSourceAccount); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedSourceAccount)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldInstrumentNameText, newInstrumentNameText))
            {
                OnInstrumentNameTextChanged(newInstrumentNameText); if (!Published()) return false;
                OnInstrumentNameTextChanged(oldInstrumentNameText, newInstrumentNameText); if (!Published()) return false;
                OnPropertyChanged(nameof(InstrumentNameText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldExpectedReturnText, newExpectedReturnText))
            {
                OnExpectedReturnTextChanged(newExpectedReturnText); if (!Published()) return false;
                OnExpectedReturnTextChanged(oldExpectedReturnText, newExpectedReturnText); if (!Published()) return false;
                OnPropertyChanged(nameof(ExpectedReturnText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldDueDayText, newDueDayText))
            {
                OnDueDayTextChanged(newDueDayText); if (!Published()) return false;
                OnDueDayTextChanged(oldDueDayText, newDueDayText); if (!Published()) return false;
                OnPropertyChanged(nameof(DueDayText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldOutstandingAmountText, newOutstandingAmountText))
            {
                OnOutstandingAmountTextChanged(newOutstandingAmountText); if (!Published()) return false;
                OnOutstandingAmountTextChanged(oldOutstandingAmountText, newOutstandingAmountText); if (!Published()) return false;
                OnPropertyChanged(nameof(OutstandingAmountText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldRemainingMonthsText, newRemainingMonthsText))
            {
                OnRemainingMonthsTextChanged(newRemainingMonthsText); if (!Published()) return false;
                OnRemainingMonthsTextChanged(oldRemainingMonthsText, newRemainingMonthsText); if (!Published()) return false;
                OnPropertyChanged(nameof(RemainingMonthsText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldAnnualInterestRateText, newAnnualInterestRateText))
            {
                OnAnnualInterestRateTextChanged(newAnnualInterestRateText); if (!Published()) return false;
                OnAnnualInterestRateTextChanged(oldAnnualInterestRateText, newAnnualInterestRateText); if (!Published()) return false;
                OnPropertyChanged(nameof(AnnualInterestRateText)); if (!Published()) return false;
            }
            if (!EqualityComparer<bool>.Default.Equals(oldIsEssential, newIsEssential))
            {
                OnIsEssentialChanged(newIsEssential); if (!Published()) return false;
                OnIsEssentialChanged(oldIsEssential, newIsEssential); if (!Published()) return false;
                OnPropertyChanged(nameof(IsEssential)); if (!Published()) return false;
            }
            if (!EqualityComparer<bool>.Default.Equals(oldIsAutoRenewing, newIsAutoRenewing))
            {
                OnIsAutoRenewingChanged(newIsAutoRenewing); if (!Published()) return false;
                OnIsAutoRenewingChanged(oldIsAutoRenewing, newIsAutoRenewing); if (!Published()) return false;
                OnPropertyChanged(nameof(IsAutoRenewing)); if (!Published()) return false;
            }
            if (!EqualityComparer<bool>.Default.Equals(oldHasTrial, newHasTrial))
            {
                OnHasTrialChanged(newHasTrial); if (!Published()) return false;
                OnHasTrialChanged(oldHasTrial, newHasTrial); if (!Published()) return false;
                OnPropertyChanged(nameof(HasTrial)); if (!Published()) return false;
            }
            if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldTrialEndDate, newTrialEndDate))
            {
                OnTrialEndDateChanged(newTrialEndDate); if (!Published()) return false;
                OnTrialEndDateChanged(oldTrialEndDate, newTrialEndDate); if (!Published()) return false;
                OnPropertyChanged(nameof(TrialEndDate)); if (!Published()) return false;
            }
            if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldPriceChangeEffectiveDate, newPriceChangeEffectiveDate))
            {
                OnPriceChangeEffectiveDateChanged(newPriceChangeEffectiveDate); if (!Published()) return false;
                OnPriceChangeEffectiveDateChanged(oldPriceChangeEffectiveDate, newPriceChangeEffectiveDate); if (!Published()) return false;
                OnPropertyChanged(nameof(PriceChangeEffectiveDate)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldPriceChangeReasonText, newPriceChangeReasonText))
            {
                OnPriceChangeReasonTextChanged(newPriceChangeReasonText); if (!Published()) return false;
                OnPriceChangeReasonTextChanged(oldPriceChangeReasonText, newPriceChangeReasonText); if (!Published()) return false;
                OnPropertyChanged(nameof(PriceChangeReasonText)); if (!Published()) return false;
            }
            if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldStartDate, newStartDate))
            {
                OnStartDateChanged(newStartDate); if (!Published()) return false;
                OnStartDateChanged(oldStartDate, newStartDate); if (!Published()) return false;
                OnPropertyChanged(nameof(StartDate)); if (!Published()) return false;
            }
            if (!EqualityComparer<bool>.Default.Equals(oldHasEndDate, newHasEndDate))
            {
                OnHasEndDateChanged(newHasEndDate); if (!Published()) return false;
                OnHasEndDateChanged(oldHasEndDate, newHasEndDate); if (!Published()) return false;
                OnPropertyChanged(nameof(HasEndDate)); if (!Published()) return false;
            }
            if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldEndDate, newEndDate))
            {
                OnEndDateChanged(newEndDate); if (!Published()) return false;
                OnEndDateChanged(oldEndDate, newEndDate); if (!Published()) return false;
                OnPropertyChanged(nameof(EndDate)); if (!Published()) return false;
            }
            if (!EqualityComparer<DateTimeOffset>.Default.Equals(oldNextBillingDate, newNextBillingDate))
            {
                OnNextBillingDateChanged(newNextBillingDate); if (!Published()) return false;
                OnNextBillingDateChanged(oldNextBillingDate, newNextBillingDate); if (!Published()) return false;
                OnPropertyChanged(nameof(NextBillingDate)); if (!Published()) return false;
            }
            if (!EqualityComparer<InvestmentInstrumentChoice?>.Default.Equals(oldSelectedInvestmentInstrument, newSelectedInvestmentInstrument))
            {
                OnSelectedInvestmentInstrumentChanged(newSelectedInvestmentInstrument); if (!Published()) return false;
                OnSelectedInvestmentInstrumentChanged(oldSelectedInvestmentInstrument, newSelectedInvestmentInstrument); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedInvestmentInstrument)); if (!Published()) return false;
            }
            if (!EqualityComparer<SavingInstrumentChoice?>.Default.Equals(oldSelectedSavingInstrument, newSelectedSavingInstrument))
            {
                OnSelectedSavingInstrumentChanged(newSelectedSavingInstrument); if (!Published()) return false;
                OnSelectedSavingInstrumentChanged(oldSelectedSavingInstrument, newSelectedSavingInstrument); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedSavingInstrument)); if (!Published()) return false;
            }
            if (!EqualityComparer<PlanLinkChoice?>.Default.Equals(oldSelectedGoal, newSelectedGoal))
            {
                OnSelectedGoalChanged(newSelectedGoal); if (!Published()) return false;
                OnSelectedGoalChanged(oldSelectedGoal, newSelectedGoal); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedGoal)); if (!Published()) return false;
            }
            if (!EqualityComparer<PlanLinkChoice?>.Default.Equals(oldSelectedAsset, newSelectedAsset))
            {
                OnSelectedAssetChanged(newSelectedAsset); if (!Published()) return false;
                OnSelectedAssetChanged(oldSelectedAsset, newSelectedAsset); if (!Published()) return false;
                OnPropertyChanged(nameof(SelectedAsset)); if (!Published()) return false;
            }
            if (!EqualityComparer<bool>.Default.Equals(oldIsEditing, newIsEditing))
            {
                OnIsEditingChanged(newIsEditing); if (!Published()) return false;
                OnIsEditingChanged(oldIsEditing, newIsEditing); if (!Published()) return false;
                OnPropertyChanged(nameof(IsEditing)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldFormTitle, newFormTitle))
            {
                OnFormTitleChanged(newFormTitle); if (!Published()) return false;
                OnFormTitleChanged(oldFormTitle, newFormTitle); if (!Published()) return false;
                OnPropertyChanged(nameof(FormTitle)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldActionButtonText, newActionButtonText))
            {
                OnActionButtonTextChanged(newActionButtonText); if (!Published()) return false;
                OnActionButtonTextChanged(oldActionButtonText, newActionButtonText); if (!Published()) return false;
                OnPropertyChanged(nameof(ActionButtonText)); if (!Published()) return false;
            }
            if (!EqualityComparer<string>.Default.Equals(oldStatus, newStatus))
            {
                OnStatusChanged(newStatus); if (!Published()) return false;
                OnStatusChanged(oldStatus, newStatus); if (!Published()) return false;
                OnPropertyChanged(nameof(Status)); if (!Published()) return false;
            }
            OnPropertyChanged(nameof(SourceAccountChoices)); if (!Published()) return false;
        }

        previousSources.Clear();
        return Published();
    }

    internal Task? LastOriginalRateLoadTask { get; private set; }
    private void RetireFinanceFormBacking()
    {
        _editingItemId = null; _editingCurrency = Currency.INR; _editingIncomeFrequency = Frequency.Monthly;
        _editingOwnerId = _editingAccountId = _editingSourceAccountId = null; _editingExpectedDayOfMonth = null;
        _editingStartDate = _editingEndDate = null;
        _nameText = _categoryText = _grossAmountText = _taxWithheldAmountText = _instrumentNameText = _expectedReturnText = _priceChangeReasonText = string.Empty;
        _amountText = _outstandingAmountText = _annualInterestRateText = "0"; _everyNMonthsText = _dueDayText = "1"; _remainingMonthsText = "12";
        _selectedAccount = _selectedSourceAccount = null; _selectedGoal = _selectedAsset = null;
        _selectedIncomeFrequency = IncomeFrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
        _selectedScheduleFrequency = ScheduleFrequencyChoices.First(choice => choice.Value == Frequency.Monthly);
        _selectedInvestmentInstrument = InvestmentInstrumentChoices.First(choice => choice.Value == InvestmentInstrumentType.Other);
        _selectedSavingInstrument = SavingInstrumentChoices.First(choice => choice.Value == SavingInstrumentType.SavingsAccount);
        var today = ToDateTimeOffset(DateOnly.FromDateTime(DateTime.Today));
        _startDate = _priceChangeEffectiveDate = today; _endDate = today.AddYears(1); _nextBillingDate = today.AddMonths(1); _trialEndDate = today.AddDays(14);
        _isBusy = _isEditing = _isEssential = _hasTrial = _hasEndDate = _isCurrencyWarningVisible = false; _isAutoRenewing = true;
        _formTitle = "Add local item"; _actionButtonText = "Save locally";
        _status = _currencyWarningText = _exchangeRateProvenanceText = string.Empty;
    }
    private void NotifyRetiredFinance(long ordinal)
    {
        string[] names = [nameof(Rows), nameof(AccountChoices), nameof(SourceAccountChoices), nameof(ExpenseCategoryChoices), nameof(GoalChoices), nameof(AssetChoices),
            nameof(NameText), nameof(CategoryText), nameof(AmountText), nameof(GrossAmountText), nameof(TaxWithheldAmountText), nameof(EveryNMonthsText),
            nameof(InstrumentNameText), nameof(ExpectedReturnText), nameof(DueDayText), nameof(OutstandingAmountText), nameof(RemainingMonthsText), nameof(AnnualInterestRateText),
            nameof(PriceChangeReasonText), nameof(SelectedAccount), nameof(SelectedSourceAccount), nameof(SelectedIncomeFrequency), nameof(SelectedScheduleFrequency),
            nameof(SelectedInvestmentInstrument), nameof(SelectedSavingInstrument), nameof(SelectedGoal), nameof(SelectedAsset), nameof(StartDate), nameof(EndDate),
            nameof(NextBillingDate), nameof(TrialEndDate), nameof(PriceChangeEffectiveDate), nameof(IsEditing), nameof(IsBusy), nameof(IsEssential), nameof(IsAutoRenewing),
            nameof(HasTrial), nameof(HasEndDate), nameof(FormTitle), nameof(ActionButtonText), nameof(Status), nameof(IsCurrencyWarningVisible), nameof(CurrencyWarningText),
            nameof(ExchangeRateProvenanceText), nameof(IsSubscriptionPriceChangeVisible), nameof(IsRecurrenceIntervalVisible), nameof(IsDueDayVisible)];
        foreach (var name in names) { if (ordinal != _navigationVersion) return; OnPropertyChanged(name); }
        if (ordinal == _navigationVersion) AddCommand.NotifyCanExecuteChanged();
    }

    private sealed record FinanceValuationCopy(string Provenance, bool Warning, string Text);
    private bool PublishValuation(PublicationOwner owner, FinanceValuationCopy before, FinanceValuationCopy after)
    {
        bool Before() => IsCurrentPublicationOwner(owner) && _exchangeRateProvenanceText == before.Provenance && _isCurrencyWarningVisible == before.Warning && _currencyWarningText == before.Text;
        bool Published() => IsCurrentPublicationOwner(owner) && _exchangeRateProvenanceText == after.Provenance && _isCurrencyWarningVisible == after.Warning && _currencyWarningText == after.Text;
        if (!Before()) return false;
        if (!EqualityComparer<string>.Default.Equals(before.Provenance, after.Provenance))
        {
            OnExchangeRateProvenanceTextChanging(after.Provenance); if (!Before()) return false;
            OnExchangeRateProvenanceTextChanging(before.Provenance, after.Provenance); if (!Before()) return false;
            OnPropertyChanging(nameof(ExchangeRateProvenanceText)); if (!Before()) return false;
        }
        if (!EqualityComparer<bool>.Default.Equals(before.Warning, after.Warning))
        {
            OnIsCurrencyWarningVisibleChanging(after.Warning); if (!Before()) return false;
            OnIsCurrencyWarningVisibleChanging(before.Warning, after.Warning); if (!Before()) return false;
            OnPropertyChanging(nameof(IsCurrencyWarningVisible)); if (!Before()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(before.Text, after.Text))
        {
            OnCurrencyWarningTextChanging(after.Text); if (!Before()) return false;
            OnCurrencyWarningTextChanging(before.Text, after.Text); if (!Before()) return false;
            OnPropertyChanging(nameof(CurrencyWarningText)); if (!Before()) return false;
        }
        _exchangeRateProvenanceText = after.Provenance; _isCurrencyWarningVisible = after.Warning; _currencyWarningText = after.Text;
        if (!EqualityComparer<string>.Default.Equals(before.Provenance, after.Provenance))
        {
            OnExchangeRateProvenanceTextChanged(after.Provenance); if (!Published()) return false;
            OnExchangeRateProvenanceTextChanged(before.Provenance, after.Provenance); if (!Published()) return false;
            OnPropertyChanged(nameof(ExchangeRateProvenanceText)); if (!Published()) return false;
        }
        if (!EqualityComparer<bool>.Default.Equals(before.Warning, after.Warning))
        {
            OnIsCurrencyWarningVisibleChanged(after.Warning); if (!Published()) return false;
            OnIsCurrencyWarningVisibleChanged(before.Warning, after.Warning); if (!Published()) return false;
            OnPropertyChanged(nameof(IsCurrencyWarningVisible)); if (!Published()) return false;
        }
        if (!EqualityComparer<string>.Default.Equals(before.Text, after.Text))
        {
            OnCurrencyWarningTextChanged(after.Text); if (!Published()) return false;
            OnCurrencyWarningTextChanged(before.Text, after.Text); if (!Published()) return false;
            OnPropertyChanged(nameof(CurrencyWarningText)); if (!Published()) return false;
        }
        return Published();
    }
    partial void OnIsBusyChanged(bool value)
    {
        var owner = CapturePublicationOwner();
        if (IsCurrentPublicationOwner(owner)) AddCommand.NotifyCanExecuteChanged();
    }
    private bool PublishMutationStatus(MutationContext context, string value)
    {
        if (!IsCurrentMutation(context)) return false;
        var expected = CaptureRawRecoveryInput();
        PublishOriginal(context.Publication, () => Status = value, expected, nameof(Status));
        return IsCurrentMutation(context) && _status == value;
    }

}

public sealed partial class FeatureRowViewModel
{
    internal FinanceRowRawInput CaptureRawRecoveryInput()
        => new(
            Id,
            IsActive,
            IsSubscriptionCanceled,
            ContributionOccurrenceDate,
            ScheduleOccurrenceDate,
            SubscriptionRenewalOccurrenceDate,
            SubscriptionCancellationDate,
            LoanPaymentOccurrenceDate,
            IsDeleteConfirmationVisible,
            IsSubscriptionCancellationConfirmationVisible,
            IsSubscriptionRenewalConfirmationVisible,
            IsLoanPaymentConfirmationVisible,
            IsLoanPrepaymentEditorVisible,
            IsLoanRateEditorVisible,
            IsLoanClosureConfirmationVisible,
            IsLoanReopenConfirmationVisible,
            LoanPrepaymentAmountText,
            LoanPrepaymentNoteText,
            LoanNewAnnualRateText,
            LoanRateReasonText,
            LoanClosureReasonText,
            SelectedLoanPrepaymentStrategy?.Value,
            SelectedLoanRateChangeStrategy?.Value,
            LoanActionDate);
    private long _valuationRequest;
    public string Amount
    {
        get => _amount;
        private set
        {
            if (EqualityComparer<string>.Default.Equals(_amount, value)) return;
            var before = _amount; var request = _valuationRequest; var intent = _panelIntent; var owner = _rowPublication;
            bool Current() => request == _valuationRequest && CurrentPanel(intent) && ReferenceEquals(owner, _rowPublication) && (owner?.Invoke() ?? true);
            if (!Current()) return;
            OnPropertyChanging(nameof(Amount));
            if (!Current() || _amount != before) return;
            _amount = value;
            OnPropertyChanged(nameof(Amount));
        }
    }
    public string Subtitle
    {
        get => _subtitle;
        private set
        {
            if (EqualityComparer<string>.Default.Equals(_subtitle, value)) return;
            var before = _subtitle; var request = _valuationRequest; var intent = _panelIntent; var owner = _rowPublication;
            bool Current() => request == _valuationRequest && CurrentPanel(intent) && ReferenceEquals(owner, _rowPublication) && (owner?.Invoke() ?? true);
            if (!Current()) return;
            OnPropertyChanging(nameof(Subtitle));
            if (!Current() || _subtitle != before) return;
            _subtitle = value;
            OnPropertyChanged(nameof(Subtitle));
        }
    }
    private long _panelIntent;
    private Func<bool>? _rowOwner, _rowPublication;
    internal void BindOriginalPresentation(Func<bool> owner) => _rowOwner = owner;
    internal bool HasCurrentPresentation => _rowOwner?.Invoke() ?? true;
    private bool CurrentPanel(long intent) => intent == _panelIntent && (_rowOwner?.Invoke() ?? true);
    public bool IsDeleteConfirmationVisible
    {
        get => _isDeleteConfirmationVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isDeleteConfirmationVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isDeleteConfirmationVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isDeleteConfirmationVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isDeleteConfirmationVisible, value);
            if (!Unchanged()) return;
            OnIsDeleteConfirmationVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsDeleteConfirmationVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsDeleteConfirmationVisible));
            if (!Unchanged()) return;
            _isDeleteConfirmationVisible = value;
            OnIsDeleteConfirmationVisibleChanged(value);
            if (!Published()) return;
            OnIsDeleteConfirmationVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsDeleteConfirmationVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsDeleteConfirmationVisibleChanging(bool value);
    partial void OnIsDeleteConfirmationVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsDeleteConfirmationVisibleChanged(bool value);
    partial void OnIsDeleteConfirmationVisibleChanged(bool oldValue, bool newValue);

    public bool IsSubscriptionCancellationConfirmationVisible
    {
        get => _isSubscriptionCancellationConfirmationVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isSubscriptionCancellationConfirmationVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isSubscriptionCancellationConfirmationVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isSubscriptionCancellationConfirmationVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isSubscriptionCancellationConfirmationVisible, value);
            if (!Unchanged()) return;
            OnIsSubscriptionCancellationConfirmationVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsSubscriptionCancellationConfirmationVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsSubscriptionCancellationConfirmationVisible));
            if (!Unchanged()) return;
            _isSubscriptionCancellationConfirmationVisible = value;
            OnIsSubscriptionCancellationConfirmationVisibleChanged(value);
            if (!Published()) return;
            OnIsSubscriptionCancellationConfirmationVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsSubscriptionCancellationConfirmationVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsSubscriptionCancellationConfirmationVisibleChanging(bool value);
    partial void OnIsSubscriptionCancellationConfirmationVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsSubscriptionCancellationConfirmationVisibleChanged(bool value);
    partial void OnIsSubscriptionCancellationConfirmationVisibleChanged(bool oldValue, bool newValue);

    public bool IsSubscriptionRenewalConfirmationVisible
    {
        get => _isSubscriptionRenewalConfirmationVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isSubscriptionRenewalConfirmationVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isSubscriptionRenewalConfirmationVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isSubscriptionRenewalConfirmationVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isSubscriptionRenewalConfirmationVisible, value);
            if (!Unchanged()) return;
            OnIsSubscriptionRenewalConfirmationVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsSubscriptionRenewalConfirmationVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsSubscriptionRenewalConfirmationVisible));
            if (!Unchanged()) return;
            _isSubscriptionRenewalConfirmationVisible = value;
            OnIsSubscriptionRenewalConfirmationVisibleChanged(value);
            if (!Published()) return;
            OnIsSubscriptionRenewalConfirmationVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsSubscriptionRenewalConfirmationVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsSubscriptionRenewalConfirmationVisibleChanging(bool value);
    partial void OnIsSubscriptionRenewalConfirmationVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsSubscriptionRenewalConfirmationVisibleChanged(bool value);
    partial void OnIsSubscriptionRenewalConfirmationVisibleChanged(bool oldValue, bool newValue);

    public bool IsLoanPaymentConfirmationVisible
    {
        get => _isLoanPaymentConfirmationVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isLoanPaymentConfirmationVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isLoanPaymentConfirmationVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanPaymentConfirmationVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanPaymentConfirmationVisible, value);
            if (!Unchanged()) return;
            OnIsLoanPaymentConfirmationVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsLoanPaymentConfirmationVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsLoanPaymentConfirmationVisible));
            if (!Unchanged()) return;
            _isLoanPaymentConfirmationVisible = value;
            OnIsLoanPaymentConfirmationVisibleChanged(value);
            if (!Published()) return;
            OnIsLoanPaymentConfirmationVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsLoanPaymentConfirmationVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsLoanPaymentConfirmationVisibleChanging(bool value);
    partial void OnIsLoanPaymentConfirmationVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsLoanPaymentConfirmationVisibleChanged(bool value);
    partial void OnIsLoanPaymentConfirmationVisibleChanged(bool oldValue, bool newValue);

    public bool IsLoanPrepaymentEditorVisible
    {
        get => _isLoanPrepaymentEditorVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isLoanPrepaymentEditorVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isLoanPrepaymentEditorVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanPrepaymentEditorVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanPrepaymentEditorVisible, value);
            if (!Unchanged()) return;
            OnIsLoanPrepaymentEditorVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsLoanPrepaymentEditorVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsLoanPrepaymentEditorVisible));
            if (!Unchanged()) return;
            _isLoanPrepaymentEditorVisible = value;
            OnIsLoanPrepaymentEditorVisibleChanged(value);
            if (!Published()) return;
            OnIsLoanPrepaymentEditorVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsLoanPrepaymentEditorVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsLoanPrepaymentEditorVisibleChanging(bool value);
    partial void OnIsLoanPrepaymentEditorVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsLoanPrepaymentEditorVisibleChanged(bool value);
    partial void OnIsLoanPrepaymentEditorVisibleChanged(bool oldValue, bool newValue);

    public bool IsLoanRateEditorVisible
    {
        get => _isLoanRateEditorVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isLoanRateEditorVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isLoanRateEditorVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanRateEditorVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanRateEditorVisible, value);
            if (!Unchanged()) return;
            OnIsLoanRateEditorVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsLoanRateEditorVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsLoanRateEditorVisible));
            if (!Unchanged()) return;
            _isLoanRateEditorVisible = value;
            OnIsLoanRateEditorVisibleChanged(value);
            if (!Published()) return;
            OnIsLoanRateEditorVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsLoanRateEditorVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsLoanRateEditorVisibleChanging(bool value);
    partial void OnIsLoanRateEditorVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsLoanRateEditorVisibleChanged(bool value);
    partial void OnIsLoanRateEditorVisibleChanged(bool oldValue, bool newValue);

    public bool IsLoanClosureConfirmationVisible
    {
        get => _isLoanClosureConfirmationVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isLoanClosureConfirmationVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isLoanClosureConfirmationVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanClosureConfirmationVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanClosureConfirmationVisible, value);
            if (!Unchanged()) return;
            OnIsLoanClosureConfirmationVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsLoanClosureConfirmationVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsLoanClosureConfirmationVisible));
            if (!Unchanged()) return;
            _isLoanClosureConfirmationVisible = value;
            OnIsLoanClosureConfirmationVisibleChanged(value);
            if (!Published()) return;
            OnIsLoanClosureConfirmationVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsLoanClosureConfirmationVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsLoanClosureConfirmationVisibleChanging(bool value);
    partial void OnIsLoanClosureConfirmationVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsLoanClosureConfirmationVisibleChanged(bool value);
    partial void OnIsLoanClosureConfirmationVisibleChanged(bool oldValue, bool newValue);

    public bool IsLoanReopenConfirmationVisible
    {
        get => _isLoanReopenConfirmationVisible;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isLoanReopenConfirmationVisible, value)) return;
            var ordinal = _panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _isLoanReopenConfirmationVisible;
            bool Unchanged() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanReopenConfirmationVisible, before);
            bool Published() => Owns() && EqualityComparer<bool>.Default.Equals(_isLoanReopenConfirmationVisible, value);
            if (!Unchanged()) return;
            OnIsLoanReopenConfirmationVisibleChanging(value);
            if (!Unchanged()) return;
            OnIsLoanReopenConfirmationVisibleChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsLoanReopenConfirmationVisible));
            if (!Unchanged()) return;
            _isLoanReopenConfirmationVisible = value;
            OnIsLoanReopenConfirmationVisibleChanged(value);
            if (!Published()) return;
            OnIsLoanReopenConfirmationVisibleChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsLoanReopenConfirmationVisible));
            if (!Published()) return;
        }
    }
    partial void OnIsLoanReopenConfirmationVisibleChanging(bool value);
    partial void OnIsLoanReopenConfirmationVisibleChanging(bool oldValue, bool newValue);
    partial void OnIsLoanReopenConfirmationVisibleChanged(bool value);
    partial void OnIsLoanReopenConfirmationVisibleChanged(bool oldValue, bool newValue);

    public string LoanPrepaymentAmountText
    {
        get => _loanPrepaymentAmountText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_loanPrepaymentAmountText, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _loanPrepaymentAmountText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_loanPrepaymentAmountText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_loanPrepaymentAmountText, value);
            if (!Unchanged()) return;
            OnLoanPrepaymentAmountTextChanging(value);
            if (!Unchanged()) return;
            OnLoanPrepaymentAmountTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LoanPrepaymentAmountText));
            if (!Unchanged()) return;
            _loanPrepaymentAmountText = value;
            OnLoanPrepaymentAmountTextChanged(value);
            if (!Published()) return;
            OnLoanPrepaymentAmountTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LoanPrepaymentAmountText));
            if (!Published()) return;
        }
    }
    partial void OnLoanPrepaymentAmountTextChanging(string value);
    partial void OnLoanPrepaymentAmountTextChanging(string oldValue, string newValue);
    partial void OnLoanPrepaymentAmountTextChanged(string value);
    partial void OnLoanPrepaymentAmountTextChanged(string oldValue, string newValue);

    public string LoanPrepaymentNoteText
    {
        get => _loanPrepaymentNoteText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_loanPrepaymentNoteText, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _loanPrepaymentNoteText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_loanPrepaymentNoteText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_loanPrepaymentNoteText, value);
            if (!Unchanged()) return;
            OnLoanPrepaymentNoteTextChanging(value);
            if (!Unchanged()) return;
            OnLoanPrepaymentNoteTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LoanPrepaymentNoteText));
            if (!Unchanged()) return;
            _loanPrepaymentNoteText = value;
            OnLoanPrepaymentNoteTextChanged(value);
            if (!Published()) return;
            OnLoanPrepaymentNoteTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LoanPrepaymentNoteText));
            if (!Published()) return;
        }
    }
    partial void OnLoanPrepaymentNoteTextChanging(string value);
    partial void OnLoanPrepaymentNoteTextChanging(string oldValue, string newValue);
    partial void OnLoanPrepaymentNoteTextChanged(string value);
    partial void OnLoanPrepaymentNoteTextChanged(string oldValue, string newValue);

    public LoanPrepaymentStrategyChoice? SelectedLoanPrepaymentStrategy
    {
        get => _selectedLoanPrepaymentStrategy;
        set
        {
            if (EqualityComparer<LoanPrepaymentStrategyChoice?>.Default.Equals(_selectedLoanPrepaymentStrategy, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _selectedLoanPrepaymentStrategy;
            bool Unchanged() => Owns() && EqualityComparer<LoanPrepaymentStrategyChoice?>.Default.Equals(_selectedLoanPrepaymentStrategy, before);
            bool Published() => Owns() && EqualityComparer<LoanPrepaymentStrategyChoice?>.Default.Equals(_selectedLoanPrepaymentStrategy, value);
            if (!Unchanged()) return;
            OnSelectedLoanPrepaymentStrategyChanging(value);
            if (!Unchanged()) return;
            OnSelectedLoanPrepaymentStrategyChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedLoanPrepaymentStrategy));
            if (!Unchanged()) return;
            _selectedLoanPrepaymentStrategy = value;
            OnSelectedLoanPrepaymentStrategyChanged(value);
            if (!Published()) return;
            OnSelectedLoanPrepaymentStrategyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedLoanPrepaymentStrategy));
            if (!Published()) return;
        }
    }
    partial void OnSelectedLoanPrepaymentStrategyChanging(LoanPrepaymentStrategyChoice? value);
    partial void OnSelectedLoanPrepaymentStrategyChanging(LoanPrepaymentStrategyChoice? oldValue, LoanPrepaymentStrategyChoice? newValue);
    partial void OnSelectedLoanPrepaymentStrategyChanged(LoanPrepaymentStrategyChoice? value);
    partial void OnSelectedLoanPrepaymentStrategyChanged(LoanPrepaymentStrategyChoice? oldValue, LoanPrepaymentStrategyChoice? newValue);

    public string LoanNewAnnualRateText
    {
        get => _loanNewAnnualRateText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_loanNewAnnualRateText, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _loanNewAnnualRateText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_loanNewAnnualRateText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_loanNewAnnualRateText, value);
            if (!Unchanged()) return;
            OnLoanNewAnnualRateTextChanging(value);
            if (!Unchanged()) return;
            OnLoanNewAnnualRateTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LoanNewAnnualRateText));
            if (!Unchanged()) return;
            _loanNewAnnualRateText = value;
            OnLoanNewAnnualRateTextChanged(value);
            if (!Published()) return;
            OnLoanNewAnnualRateTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LoanNewAnnualRateText));
            if (!Published()) return;
        }
    }
    partial void OnLoanNewAnnualRateTextChanging(string value);
    partial void OnLoanNewAnnualRateTextChanging(string oldValue, string newValue);
    partial void OnLoanNewAnnualRateTextChanged(string value);
    partial void OnLoanNewAnnualRateTextChanged(string oldValue, string newValue);

    public string LoanRateReasonText
    {
        get => _loanRateReasonText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_loanRateReasonText, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _loanRateReasonText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_loanRateReasonText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_loanRateReasonText, value);
            if (!Unchanged()) return;
            OnLoanRateReasonTextChanging(value);
            if (!Unchanged()) return;
            OnLoanRateReasonTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LoanRateReasonText));
            if (!Unchanged()) return;
            _loanRateReasonText = value;
            OnLoanRateReasonTextChanged(value);
            if (!Published()) return;
            OnLoanRateReasonTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LoanRateReasonText));
            if (!Published()) return;
        }
    }
    partial void OnLoanRateReasonTextChanging(string value);
    partial void OnLoanRateReasonTextChanging(string oldValue, string newValue);
    partial void OnLoanRateReasonTextChanged(string value);
    partial void OnLoanRateReasonTextChanged(string oldValue, string newValue);

    public LoanRateChangeStrategyChoice? SelectedLoanRateChangeStrategy
    {
        get => _selectedLoanRateChangeStrategy;
        set
        {
            if (EqualityComparer<LoanRateChangeStrategyChoice?>.Default.Equals(_selectedLoanRateChangeStrategy, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _selectedLoanRateChangeStrategy;
            bool Unchanged() => Owns() && EqualityComparer<LoanRateChangeStrategyChoice?>.Default.Equals(_selectedLoanRateChangeStrategy, before);
            bool Published() => Owns() && EqualityComparer<LoanRateChangeStrategyChoice?>.Default.Equals(_selectedLoanRateChangeStrategy, value);
            if (!Unchanged()) return;
            OnSelectedLoanRateChangeStrategyChanging(value);
            if (!Unchanged()) return;
            OnSelectedLoanRateChangeStrategyChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(SelectedLoanRateChangeStrategy));
            if (!Unchanged()) return;
            _selectedLoanRateChangeStrategy = value;
            OnSelectedLoanRateChangeStrategyChanged(value);
            if (!Published()) return;
            OnSelectedLoanRateChangeStrategyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(SelectedLoanRateChangeStrategy));
            if (!Published()) return;
        }
    }
    partial void OnSelectedLoanRateChangeStrategyChanging(LoanRateChangeStrategyChoice? value);
    partial void OnSelectedLoanRateChangeStrategyChanging(LoanRateChangeStrategyChoice? oldValue, LoanRateChangeStrategyChoice? newValue);
    partial void OnSelectedLoanRateChangeStrategyChanged(LoanRateChangeStrategyChoice? value);
    partial void OnSelectedLoanRateChangeStrategyChanged(LoanRateChangeStrategyChoice? oldValue, LoanRateChangeStrategyChoice? newValue);

    public string LoanClosureReasonText
    {
        get => _loanClosureReasonText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_loanClosureReasonText, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _loanClosureReasonText;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_loanClosureReasonText, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_loanClosureReasonText, value);
            if (!Unchanged()) return;
            OnLoanClosureReasonTextChanging(value);
            if (!Unchanged()) return;
            OnLoanClosureReasonTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LoanClosureReasonText));
            if (!Unchanged()) return;
            _loanClosureReasonText = value;
            OnLoanClosureReasonTextChanged(value);
            if (!Published()) return;
            OnLoanClosureReasonTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LoanClosureReasonText));
            if (!Published()) return;
        }
    }
    partial void OnLoanClosureReasonTextChanging(string value);
    partial void OnLoanClosureReasonTextChanging(string oldValue, string newValue);
    partial void OnLoanClosureReasonTextChanged(string value);
    partial void OnLoanClosureReasonTextChanged(string oldValue, string newValue);

    public DateTimeOffset LoanActionDate
    {
        get => _loanActionDate;
        set
        {
            if (EqualityComparer<DateTimeOffset>.Default.Equals(_loanActionDate, value)) return;
            var ordinal = ++_panelIntent; var frame = _rowPublication;
            bool Owns() => ordinal == _panelIntent && ReferenceEquals(frame, _rowPublication) && (frame?.Invoke() ?? true) && (_rowOwner?.Invoke() ?? true);
            var before = _loanActionDate;
            bool Unchanged() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_loanActionDate, before);
            bool Published() => Owns() && EqualityComparer<DateTimeOffset>.Default.Equals(_loanActionDate, value);
            if (!Unchanged()) return;
            OnLoanActionDateChanging(value);
            if (!Unchanged()) return;
            OnLoanActionDateChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(LoanActionDate));
            if (!Unchanged()) return;
            _loanActionDate = value;
            OnLoanActionDateChanged(value);
            if (!Published()) return;
            OnLoanActionDateChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(LoanActionDate));
            if (!Published()) return;
        }
    }
    partial void OnLoanActionDateChanging(DateTimeOffset value);
    partial void OnLoanActionDateChanging(DateTimeOffset oldValue, DateTimeOffset newValue);
    partial void OnLoanActionDateChanged(DateTimeOffset value);
    partial void OnLoanActionDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue);

}
