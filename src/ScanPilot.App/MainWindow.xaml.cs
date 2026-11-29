using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using ScanPilot.App.Views;
using ScanPilot.Core.Settings;
using Windows.Graphics;

namespace ScanPilot.App;

public sealed partial class MainWindow : Window
{
    private readonly ISettingsService _settings;

    public MainWindow()
    {
        InitializeComponent();
        _settings = App.GetService<ISettingsService>();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        SizeAndCenter(1200, 800);
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "ScanPilot.ico");
        if (File.Exists(icon))
        {
            AppWindow.SetIcon(icon);
        }
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 820;
            presenter.PreferredMinimumHeight = 560;
        }

        ApplyTheme(_settings.Current.Theme);
        _settings.Changed += (_, s) => DispatcherQueue.TryEnqueue(() => ApplyTheme(s.Theme));

        NavView.SelectedItem = ScanNavItem;
    }

    public nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    /// <summary>Selects a navigation item by its tag ("scan", "editor", ...).</summary>
    public void NavigateTo(string tag)
    {
        NavView.SelectedItem = tag switch
        {
            "editor" => EditorNavItem,
            _ => ScanNavItem,
        };
    }

    private void ApplyTheme(AppTheme theme)
    {
        RootGrid.RequestedTheme = theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var transition = args.RecommendedNavigationTransitionInfo ?? new EntranceNavigationTransitionInfo();

        if (args.IsSettingsSelected)
        {
            ContentFrame.Navigate(typeof(SettingsPage), null, transition);
            return;
        }

        switch (args.SelectedItemContainer?.Tag as string)
        {
            case "scan":
                ContentFrame.Navigate(typeof(ScanPage), null, transition);
                break;
            case "editor":
                ContentFrame.Navigate(typeof(EditorPage), null, transition);
                break;
            case "library":
                ContentFrame.Navigate(typeof(LibraryPage), null, transition);
                break;
            case "presets":
                ContentFrame.Navigate(typeof(PresetsPage), null, transition);
                break;
        }
    }

    private void SizeAndCenter(int widthDip, int heightDip)
    {
        var scale = GetDpiForWindow(Handle) / 96.0;
        var width = (int)(widthDip * scale);
        var height = (int)(heightDip * scale);

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + ((area.Width - width) / 2),
            area.Y + ((area.Height - height) / 2),
            width,
            height));
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
