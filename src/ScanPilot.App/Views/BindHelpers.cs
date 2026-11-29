using Microsoft.UI.Xaml;

namespace ScanPilot.App.Views;

/// <summary>Small functions used from x:Bind expressions.</summary>
public static class BindHelpers
{
    public static bool Not(bool value) => !value;

    public static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility CollapsedWhen(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
}
