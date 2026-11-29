using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ScanPilot.Core.Editing;
using Windows.Foundation;

namespace ScanPilot.App.Controls;

/// <summary>
/// Shows an image with a draggable crop frame. Drag a corner to resize, drag inside to move,
/// drag outside to draw a new frame. With an aspect ratio the frame keeps that shape.
/// </summary>
public sealed partial class CropCanvas : UserControl
{
    private const double HandleHitRadius = 22;
    private const double MinSize = 12;

    private readonly Ellipse[] _handles;
    private Mode _mode;
    private Point _anchor;
    private Point _moveOffset;
    private Rect _rect; // display coordinates

    public CropCanvas()
    {
        InitializeComponent();
        _handles = [Handle0, Handle1, Handle2, Handle3];
        Overlay.Visibility = Visibility.Collapsed;
    }

    private enum Mode
    {
        None,
        Move,
        Resize,
    }

    /// <summary>Raised when the user finishes dragging.</summary>
    public event EventHandler<CropRect>? CropChanged;

    public ImageSource? Source
    {
        get => PreviewImage.Source;
        set => PreviewImage.Source = value;
    }

    /// <summary>Current crop in normalized image coordinates.</summary>
    public CropRect Crop { get; private set; } = CropRect.Full;

    /// <summary>Width ÷ height in image pixels; null for free cropping.</summary>
    public double? AspectRatio { get; private set; }

    public bool IsCropEnabled
    {
        get => Overlay.Visibility == Visibility.Visible;
        set => Overlay.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Sets the shape and resets the frame to the largest centered area of that shape.</summary>
    public void SetAspect(double? ratio, int imagePixelWidth, int imagePixelHeight)
    {
        AspectRatio = ratio;
        if (ratio is not { } r || imagePixelWidth <= 0 || imagePixelHeight <= 0)
        {
            SetCrop(new CropRect(0.05, 0.05, 0.9, 0.9));
            return;
        }

        // Fit the shape at 90 % of the image, in pixel space, then normalize.
        double w = imagePixelWidth * 0.9, h = w / r;
        if (h > imagePixelHeight * 0.9)
        {
            h = imagePixelHeight * 0.9;
            w = h * r;
        }

        var nw = w / imagePixelWidth;
        var nh = h / imagePixelHeight;
        SetCrop(new CropRect((1 - nw) / 2, (1 - nh) / 2, nw, nh));
    }

    public void SetCrop(CropRect crop)
    {
        Crop = crop.Clamp();
        LayoutFromCrop();
        CropChanged?.Invoke(this, Crop);
    }

    private void PreviewImage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Overlay.Width = PreviewImage.ActualWidth;
        Overlay.Height = PreviewImage.ActualHeight;
        ShadeOuter.Rect = new Rect(0, 0, Overlay.Width, Overlay.Height);
        LayoutFromCrop();
    }

    private void LayoutFromCrop()
    {
        var w = Overlay.Width;
        var h = Overlay.Height;
        if (double.IsNaN(w) || w <= 0 || double.IsNaN(h) || h <= 0)
        {
            return;
        }

        _rect = new Rect(Crop.X * w, Crop.Y * h, Crop.Width * w, Crop.Height * h);
        Redraw();
    }

    private void Redraw()
    {
        ShadeInner.Rect = _rect;
        foreach (var frame in new[] { Frame, FrameAccent })
        {
            Canvas.SetLeft(frame, _rect.X);
            Canvas.SetTop(frame, _rect.Y);
            frame.Width = _rect.Width;
            frame.Height = _rect.Height;
        }

        SetLine(GuideV1, _rect.X + (_rect.Width / 3), _rect.Y, _rect.X + (_rect.Width / 3), _rect.Bottom);
        SetLine(GuideV2, _rect.X + (_rect.Width * 2 / 3), _rect.Y, _rect.X + (_rect.Width * 2 / 3), _rect.Bottom);
        SetLine(GuideH1, _rect.X, _rect.Y + (_rect.Height / 3), _rect.Right, _rect.Y + (_rect.Height / 3));
        SetLine(GuideH2, _rect.X, _rect.Y + (_rect.Height * 2 / 3), _rect.Right, _rect.Y + (_rect.Height * 2 / 3));

        var corners = Corners(_rect);
        for (var i = 0; i < 4; i++)
        {
            Canvas.SetLeft(_handles[i], corners[i].X - (_handles[i].Width / 2));
            Canvas.SetTop(_handles[i], corners[i].Y - (_handles[i].Height / 2));
        }
    }

    private static void SetLine(Line line, double x1, double y1, double x2, double y2)
    {
        line.X1 = x1;
        line.Y1 = y1;
        line.X2 = x2;
        line.Y2 = y2;
    }

    /// <summary>Top-left, top-right, bottom-right, bottom-left.</summary>
    private static Point[] Corners(Rect r) =>
        [new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom)];

    private void Overlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Overlay).Position;
        var corners = Corners(_rect);
        var hit = Array.FindIndex(corners, c => Distance(c, p) <= HandleHitRadius);

        if (hit >= 0)
        {
            _mode = Mode.Resize;
            _anchor = corners[(hit + 2) % 4]; // opposite corner stays put
        }
        else if (_rect.Contains(p))
        {
            _mode = Mode.Move;
            _moveOffset = new Point(p.X - _rect.X, p.Y - _rect.Y);
        }
        else
        {
            _mode = Mode.Resize;
            _anchor = Clamp(p);
        }

        Overlay.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Overlay_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Overlay).Position;
        if (_mode == Mode.None)
        {
            UpdateCursor(p);
            return;
        }

        if (_mode == Mode.Move)
        {
            var x = Math.Clamp(p.X - _moveOffset.X, 0, Overlay.Width - _rect.Width);
            var y = Math.Clamp(p.Y - _moveOffset.Y, 0, Overlay.Height - _rect.Height);
            _rect = new Rect(x, y, _rect.Width, _rect.Height);
        }
        else
        {
            _rect = ResizeFromAnchor(_anchor, Clamp(p));
        }

        Redraw();
        e.Handled = true;
    }

    private void Overlay_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        Overlay.ReleasePointerCapture(e.Pointer);
        EndDrag();
    }

    private void Overlay_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndDrag();

    private void EndDrag()
    {
        if (_mode == Mode.None)
        {
            return;
        }

        _mode = Mode.None;
        Crop = new CropRect(_rect.X / Overlay.Width, _rect.Y / Overlay.Height, _rect.Width / Overlay.Width, _rect.Height / Overlay.Height).Clamp();
        CropChanged?.Invoke(this, Crop);
    }

    private Rect ResizeFromAnchor(Point anchor, Point p)
    {
        var sx = p.X >= anchor.X ? 1 : -1;
        var sy = p.Y >= anchor.Y ? 1 : -1;
        var maxW = sx > 0 ? Overlay.Width - anchor.X : anchor.X;
        var maxH = sy > 0 ? Overlay.Height - anchor.Y : anchor.Y;
        var w = Math.Max(MinSize, Math.Abs(p.X - anchor.X));
        var h = Math.Max(MinSize, Math.Abs(p.Y - anchor.Y));

        // The image is shown with uniform scaling, so a ratio in display pixels equals one in image pixels.
        if (AspectRatio is { } r)
        {
            if (w / h > r)
            {
                w = h * r;
            }
            else
            {
                h = w / r;
            }

            if (w > maxW)
            {
                w = maxW;
                h = w / r;
            }

            if (h > maxH)
            {
                h = maxH;
                w = h * r;
            }
        }
        else
        {
            w = Math.Min(w, maxW);
            h = Math.Min(h, maxH);
        }

        var x = sx > 0 ? anchor.X : anchor.X - w;
        var y = sy > 0 ? anchor.Y : anchor.Y - h;
        return new Rect(x, y, w, h);
    }

    private void UpdateCursor(Point p)
    {
        var corners = Corners(_rect);
        var hit = Array.FindIndex(corners, c => Distance(c, p) <= HandleHitRadius);
        var shape = hit switch
        {
            0 or 2 => InputSystemCursorShape.SizeNorthwestSoutheast,
            1 or 3 => InputSystemCursorShape.SizeNortheastSouthwest,
            _ when _rect.Contains(p) => InputSystemCursorShape.SizeAll,
            _ => InputSystemCursorShape.Cross,
        };
        ProtectedCursor = InputSystemCursor.Create(shape);
    }

    private Point Clamp(Point p) => new(Math.Clamp(p.X, 0, Overlay.Width), Math.Clamp(p.Y, 0, Overlay.Height));

    private static double Distance(Point a, Point b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
