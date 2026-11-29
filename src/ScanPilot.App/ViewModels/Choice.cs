namespace ScanPilot.App.ViewModels;

/// <summary>A value with a friendly label for ComboBoxes (ComboBox shows ToString()).</summary>
public sealed record Choice(object Value, string Label)
{
    public override string ToString() => Label;
}
