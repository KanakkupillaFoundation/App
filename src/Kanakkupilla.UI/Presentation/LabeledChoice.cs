namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// A selector's presentation label. Native selection peers must not derive names
/// from record fields that can contain internal identifiers or financial values.
/// </summary>
public abstract record LabeledChoice(string Label)
{
    public sealed override string ToString() => Label;
}
