using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ScanPilot.Core.Editing;
using ScanPilot.Core.Scanning;
using Windows.Foundation;
using Windows.System;

namespace ScanPilot.App.Controls;

/// <summary>
/// The scan preview with any number of boxes, drawn like in Paint: drag on empty space to draw,
/// drag inside a box to move it, drag a corner to resize, × or Delete to remove.
/// Each box can keep a shape (passport photo, signature, ...).
/// </summary>
public sealed partial class AreaCanvas : UserControl
{
    private const double HandleHitRadius = 20;
    private const double MinSize = 10;
    private const double DragThreshold = 6;

    private readonly List<Box> _boxes = [];
    private Box? _selected;
    private Box? _active;
    private Mode _mode;
    private Point _anchor;
    private Point _pressPoint;
    private Point _moveOffset;

    public AreaCanvas()
    {
        InitializeComponent();
    }

    private enum Mode
    {
        None,
        Pending, // pressed on empty space; becomes Draw once dragged
        Move,
        Resize,
    }

    /// <summary>Raised whenever boxes are added, removed, moved or resized.</summary>
    public event EventHandler? AreasChanged;

    public ImageSource? Source
    {
        get => PreviewImage.Source;
        set => PreviewImage.Source = value;
    }

    /// <summary>Shape given to newly drawn boxes.</summary>
    public CropAspect NewAreaShape { get; set; } = CropAspect.Free;

    public int Count => _boxes.Count;

    /// <summary>The boxes as areas, numbered and captioned ("Photo", "Signature", "Area 3").</summary>
    public IReadOnlyList<ScanArea> Areas => _boxes
        .Select((b, i) => new ScanArea(b.Rect, CaptionFor(b, i)))
        .ToList();

    public void SetAreas(IEnumerable<CropRect> rects, CropAspect shape)
    {
        RemoveAll();
        foreach (var rect in rects)
        {
            AddBox(rect.Clamp(), shape);
        }

        Select(null);
        Refresh();
        AreasChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearAreas()
    {
        RemoveAll();
        Refresh();
        AreasChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Changes the shape of the selected box (keeps its centre and width).</summary>
    public void ApplyShapeToSelected(CropAspect shape)
    {
        if (_selected is null || Overlay.Width is not > 0)
        {
            return;
        }

        _selected.Shape = shape;
        if (shape.Ratio is { } ratio)
        {
            var r = ToDisplay(_selected.Rect);
            var h = r.Width / ratio;
            var cy = r.Y + (r.Height / 2);
            var y = Math.Clamp(cy - (h / 2), 0, Math.Max(0, Overlay.Height - h));
            _selected.Rect = ToNormalized(new Rect(r.X, y, r.Width, Math.Min(h, Overlay.Height)));
        }

        Refresh();
        AreasChanged?.Invoke(this, EventArgs.Empty);
    }

    // ───────────── pointer handling ─────────────
    private void Overlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        Focus(FocusState.Pointer);
        var p = e.GetCurrentPoint(Overlay).Position;
        _pressPoint = p;

        // Corners first (selected box wins), then insides (topmost wins), else start a new box.
        var candidates = _selected is null ? _boxes.AsEnumerable().Reverse() : new[] { _selected }.Concat(_boxes.AsEnumerable().Reverse());
        foreach (var box in candidates)
        {
            var corners = Corners(ToDisplay(box.Rect));
            var hit = Array.FindIndex(corners, c => Distance(c, p) <= HandleHitRadius);
            if (hit >= 0)
            {
                Begin(box, Mode.Resize, e);
                _anchor = corners[(hit + 2) % 4];
                return;
            }
        }

        var inside = _boxes.LastOrDefault(b => ToDisplay(b.Rect).Contains(p));
        if (inside is not null)
        {
            var r = ToDisplay(inside.Rect);
            _moveOffset = new Point(p.X - r.X, p.Y - r.Y);
            Begin(inside, Mode.Move, e);
            return;
        }

        _mode = Mode.Pending;
        _anchor = Clamp(p);
        Overlay.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Begin(Box box, Mode mode, PointerRoutedEventArgs e)
    {
        _active = box;
        _mode = mode;
        Select(box);
        Overlay.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Overlay_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Overlay).Position;
        switch (_mode)
        {
            case Mode.None:
                UpdateCursor(p);
                return;

            case Mode.Pending:
                if (Distance(p, _pressPoint) < DragThreshold)
                {
                    return;
                }

                // Start drawing a new box with the chosen shape.
                _active = AddBox(CropRect.Full, NewAreaShape);
                Select(_active);
                _mode = Mode.Resize;
                goto case Mode.Resize;

            case Mode.Resize:
                _active!.Rect = ToNormalized(ResizeFromAnchor(_anchor, Clamp(p), _active.Shape.Ratio));
                break;

            case Mode.Move:
                var r = ToDisplay(_active!.Rect);
                var x = Math.Clamp(p.X - _moveOffset.X, 0, Overlay.Width - r.Width);
                var y = Math.Clamp(p.Y - _moveOffset.Y, 0, Overlay.Height - r.Height);
                _active.Rect = ToNormalized(new Rect(x, y, r.Width, r.Height));
                break;
        }

        Refresh();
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
        var changed = _mode is Mode.Move or Mode.Resize;
        if (_mode == Mode.Pending)
        {
            Select(null); // a simple click on empty space deselects
        }

        _mode = Mode.None;
        _active = null;
        if (changed)
        {
            AreasChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UserControl_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Delete or VirtualKey.Back && _selected is not null)
        {
            Remove(_selected);
            e.Handled = true;
        }
    }

    // ───────────── boxes ─────────────
    private Box AddBox(CropRect rect, CropAspect shape)
    {
        var box = new Box(rect, shape, CreateVisual());
        box.Visual.Delete.Click += (_, _) => Remove(box);
        _boxes.Add(box);
        return box;
    }

    private void Remove(Box box)
    {
        box.Visual.RemoveFrom(Overlay);
        _boxes.Remove(box);
        if (_selected == box)
        {
            _selected = null;
        }

        Refresh();
        AreasChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveAll()
    {
        foreach (var box in _boxes)
        {
            box.Visual.RemoveFrom(Overlay);
        }

        _boxes.Clear();
        _selected = null;
    }

    private void Select(Box? box)
    {
        _selected = box;
        Refresh();
    }

    private BoxVisual CreateVisual()
    {
        var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var visual = new BoxVisual(accent);
        visual.AddTo(Overlay);
        return visual;
    }

    private void PreviewImage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Overlay.Width = PreviewImage.ActualWidth;
        Overlay.Height = PreviewImage.ActualHeight;
        Refresh();
    }

    /// <summary>Repositions every visual from the normalized rectangles.</summary>
    private void Refresh()
    {
        var w = Overlay.Width;
        var h = Overlay.Height;
        if (double.IsNaN(w) || w <= 0 || double.IsNaN(h) || h <= 0)
        {
            return;
        }

        ShadeGeometry.Children.Clear();
        if (_boxes.Count > 0)
        {
            ShadeGeometry.Children.Add(new RectangleGeometry { Rect = new Rect(0, 0, w, h) });
        }

        for (var i = 0; i < _boxes.Count; i++)
        {
            var box = _boxes[i];
            var r = ToDisplay(box.Rect);
            ShadeGeometry.Children.Add(new RectangleGeometry { Rect = r });
            var caption = CaptionFor(box, i);
            box.Visual.Layout(r, $"{i + 1} · {caption}", box == _selected);
        }
    }

    private Rect ResizeFromAnchor(Point anchor, Point p, double? ratio)
    {
        var sx = p.X >= anchor.X ? 1 : -1;
        var sy = p.Y >= anchor.Y ? 1 : -1;
        var maxW = sx > 0 ? Overlay.Width - anchor.X : anchor.X;
        var maxH = sy > 0 ? Overlay.Height - anchor.Y : anchor.Y;
        var w = Math.Max(MinSize, Math.Abs(p.X - anchor.X));
        var h = Math.Max(MinSize, Math.Abs(p.Y - anchor.Y));

        // Display scaling is uniform, so a ratio in display pixels equals one in image pixels.
        if (ratio is { } r)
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

        return new Rect(sx > 0 ? anchor.X : anchor.X - w, sy > 0 ? anchor.Y : anchor.Y - h, w, h);
    }

    private void UpdateCursor(Point p)
    {
        var shape = InputSystemCursorShape.Cross;
        foreach (var box in _boxes.AsEnumerable().Reverse())
        {
            var r = ToDisplay(box.Rect);
            var hit = Array.FindIndex(Corners(r), c => Distance(c, p) <= HandleHitRadius);
            if (hit is 0 or 2)
            {
                shape = InputSystemCursorShape.SizeNorthwestSoutheast;
                break;
            }

            if (hit is 1 or 3)
            {
                shape = InputSystemCursorShape.SizeNortheastSouthwest;
                break;
            }

            if (r.Contains(p))
            {
                shape = InputSystemCursorShape.SizeAll;
                break;
            }
        }

        ProtectedCursor = InputSystemCursor.Create(shape);
    }

    /// <summary>Shape name, or a guess from the box proportions for free boxes ("Photo", "Signature").</summary>
    private string CaptionFor(Box box, int index)
    {
        if (box.Shape != CropAspect.Free)
        {
            return box.Shape.ShortName;
        }

        var w = Overlay.Width is > 0 ? Overlay.Width : 1;
        var h = Overlay.Height is > 0 ? Overlay.Height : 1;
        return CropAspect.GuessCaption(box.Rect.Width * w, box.Rect.Height * h, box.Rect.Width * box.Rect.Height) ?? $"Area {index + 1}";
    }

    private Rect ToDisplay(CropRect r) => new(r.X * Overlay.Width, r.Y * Overlay.Height, r.Width * Overlay.Width, r.Height * Overlay.Height);

    private CropRect ToNormalized(Rect r) =>
        new CropRect(r.X / Overlay.Width, r.Y / Overlay.Height, r.Width / Overlay.Width, r.Height / Overlay.Height).Clamp();

    private Point Clamp(Point p) => new(Math.Clamp(p.X, 0, Overlay.Width), Math.Clamp(p.Y, 0, Overlay.Height));

    private static Point[] Corners(Rect r) =>
        [new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom)];

    private static double Distance(Point a, Point b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private sealed class Box(CropRect rect, CropAspect shape, BoxVisual visual)
    {
        public CropRect Rect { get; set; } = rect;

        public CropAspect Shape { get; set; } = shape;

        public BoxVisual Visual { get; } = visual;
    }

    /// <summary>Frame, corner handles and a numbered label with a × button.</summary>
    private sealed class BoxVisual
    {
        private readonly Rectangle _frame;
        private readonly Ellipse[] _handles;
        private readonly Border _label;
        private readonly TextBlock _text;

        public BoxVisual(Brush accent)
        {
            _frame = new Rectangle { Stroke = accent, StrokeThickness = 2, IsHitTestVisible = false };
            _handles = Enumerable.Range(0, 4)
                .Select(_ => new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(Colors.White), Stroke = accent, StrokeThickness = 2, IsHitTestVisible = false })
                .ToArray();
            _text = new TextBlock { Foreground = new SolidColorBrush(Colors.White), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 0) };
            Delete = new Button
            {
                Content = new FontIcon { Glyph = "", FontSize = 10 },
                Padding = new Thickness(6, 2, 6, 2),
                MinWidth = 0,
                MinHeight = 0,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(Colors.White),
            };
            ToolTipService.SetToolTip(Delete, "Remove this box");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_text);
            row.Children.Add(Delete);
            _label = new Border { Background = accent, CornerRadius = new CornerRadius(4), Child = row };
        }

        public Button Delete { get; }

        public void AddTo(Canvas canvas)
        {
            canvas.Children.Add(_frame);
            foreach (var h in _handles)
            {
                canvas.Children.Add(h);
            }

            canvas.Children.Add(_label);
        }

        public void RemoveFrom(Canvas canvas)
        {
            canvas.Children.Remove(_frame);
            foreach (var h in _handles)
            {
                canvas.Children.Remove(h);
            }

            canvas.Children.Remove(_label);
        }

        public void Layout(Rect r, string caption, bool selected)
        {
            Canvas.SetLeft(_frame, r.X);
            Canvas.SetTop(_frame, r.Y);
            _frame.Width = r.Width;
            _frame.Height = r.Height;
            _frame.StrokeThickness = selected ? 3 : 2;
            _frame.StrokeDashArray = selected ? null : new DoubleCollection { 4, 3 };

            var corners = Corners(r);
            for (var i = 0; i < 4; i++)
            {
                _handles[i].Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                Canvas.SetLeft(_handles[i], corners[i].X - 7);
                Canvas.SetTop(_handles[i], corners[i].Y - 7);
            }

            _text.Text = caption;
            AutomationProperties.SetName(Delete, $"Remove {caption}");
            Canvas.SetLeft(_label, r.X);
            Canvas.SetTop(_label, Math.Max(0, r.Y - 26));
        }
    }
}
