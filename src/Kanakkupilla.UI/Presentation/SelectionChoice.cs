namespace Kanakkupilla.UI.ViewModels;

/// <summary>A typed selection value with a presentation and accessibility label.</summary>
public sealed record SelectionChoice<T>(T Value, string Label) : LabeledChoice(Label);
