using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using ScanPilot.Core;
using ScanPilot.Import;

namespace ScanPilot.App.Views;

/// <summary>Shows a QR code; while open, photos taken on the phone arrive as pages.</summary>
public static class PhoneDialog
{
    public static async Task ShowAsync(XamlRoot root, Func<string, Task> onFile)
    {
        var paths = App.GetService<AppPaths>();
        await using var server = new PhoneUploadServer(paths.PhoneInboxFolder);
        server.Start();

        var counter = new TextBlock { Text = "Waiting for photos…", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] };
        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        server.FileReceived += (_, path) => dispatcher.TryEnqueue(async () =>
        {
            counter.Text = server.Received == 1 ? "1 photo received" : $"{server.Received} photos received";
            await onFile(path);
        });

        var qr = new Image { Width = 240, Height = 240, Source = await QrImageAsync(server.Url.ToString()) };
        var panel = new StackPanel { Spacing = 12, MaxWidth = 420 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "1. Connect the phone to the same Wi-Fi as this PC.\n2. Scan this code with the phone camera.\n3. Take photos: each one arrives here as a page.",
        });
        panel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
            Padding = new Thickness(8),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = qr,
        });
        panel.Children.Add(new TextBlock { Text = server.Url.ToString(), IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] });
        panel.Children.Add(counter);
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            Text = "If Windows asks about network access, allow ScanPilot on private networks. The link stops working when you close this window.",
        });

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Scan with your phone",
            Content = panel,
            CloseButtonText = "Done",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
        };
        await dialog.ShowAsync();
    }

    private static async Task<BitmapImage> QrImageAsync(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(10);
        var image = new BitmapImage();
        using var stream = new MemoryStream(png);
        await image.SetSourceAsync(stream.AsRandomAccessStream());
        return image;
    }
}
