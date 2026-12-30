using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.ViewModels;

public sealed record FrequencyChoice(Frequency Value, string Label) : LabeledChoice(Label);
