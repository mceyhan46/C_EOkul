using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using EOkulStudio.Core.Cropping;
using EOkulStudio.Desktop.ViewModels;

namespace EOkulStudio.Desktop.Views;

/// <summary>
/// Asıl fotoğraf üzerinde oranı kilitli kırpma çerçevesi: sürükleme, tekerlekle yakınlaştırma, döndürme tutamacı,
/// kılavuz çizgileri ve yüz seçimi. DataContext: <see cref="EditorViewModel"/>.
/// </summary>
public sealed class CropCanvas : FrameworkElement
{
    private const double Padding = 16;
    private const double HandleDistance = 28;
    private const double HandleHit = 18;
    private const double ClickSlack = 4;

    private static readonly Brush Back = Frozen(Color.FromRgb(0x2B, 0x2B, 0x2B));
    private static readonly Brush Shade = Frozen(Color.FromArgb(0x8C, 0, 0, 0));
    private static readonly Brush Handle = Frozen(Color.FromRgb(0x00, 0x5F, 0xB8));
    private static readonly Brush EyeBrush = Frozen(Color.FromRgb(0x7F, 0xD4, 0xFF));
    private static readonly Pen FramePen = FrozenPen(Brushes.White, 1.6);
    private static readonly Pen GuidePen = FrozenPen(Brushes.White, 1, dashed: true);
    private static readonly Pen EyePen = FrozenPen(EyeBrush, 1, dashed: true);

    private enum Drag
    {
        None,
        Move,
        Rotate,
    }

    private EditorViewModel? _editor;
    private Drag _drag;
    private Point _pressed;
    private Point _last;
    private double _angleOffset;
    private bool _moved;

    public CropCanvas()
    {
        ClipToBounds = true;
        DataContextChanged += (_, e) => Watch(e.NewValue as EditorViewModel);
        Loaded += (_, _) => Watch(DataContext as EditorViewModel);
        Unloaded += (_, _) => Watch(null);
    }

    private void Watch(EditorViewModel? editor)
    {
        if (_editor is not null) _editor.PropertyChanged -= OnChanged;
        _editor = editor;
        if (_editor is not null) _editor.PropertyChanged += OnChanged;
        InvalidateVisual();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    /// <summary>Kaynak koordinatından ekrana: ölçek ve sol üst köşe.</summary>
    private (double Scale, double X, double Y)? Mapping()
    {
        if (_editor is not { SourceWidth: > 0, SourceHeight: > 0, Display: not null } editor) return null;
        var width = Math.Max(1, ActualWidth - 2 * Padding);
        var height = Math.Max(1, ActualHeight - 2 * Padding);
        var scale = Math.Min(width / editor.SourceWidth, height / editor.SourceHeight);
        return (scale, (ActualWidth - editor.SourceWidth * scale) / 2, (ActualHeight - editor.SourceHeight * scale) / 2);
    }

    private Point ToScreen(PointD p, (double Scale, double X, double Y) map) =>
        new(map.X + p.X * map.Scale, map.Y + p.Y * map.Scale);

    private static PointD ToSource(Point p, (double Scale, double X, double Y) map) =>
        new((p.X - map.X) / map.Scale, (p.Y - map.Y) / map.Scale);

    /// <summary>Döndürme tutamacı çerçevenin üstünde durur; ekrana sığmazsa içine alınır.</summary>
    private (Point Anchor, Point Knob, bool Inside) HandleAt(RotatedCrop crop, (double Scale, double X, double Y) map)
    {
        var anchor = ToScreen(crop.ToSource(0.5, 0), map);
        var (sin, cos) = Math.SinCos(crop.AngleDegrees * Math.PI / 180);
        var up = new Vector(sin, -cos);
        var knob = anchor + up * HandleDistance;
        var visible = knob.X >= 8 && knob.Y >= 8 && knob.X <= ActualWidth - 8 && knob.Y <= ActualHeight - 8;
        return visible ? (anchor, knob, false) : (anchor, anchor - up * HandleDistance, true);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        drawing.DrawRoundedRectangle(Back, null, bounds, 8, 8);
        if (Mapping() is not { } map || _editor is not { Display: { } display } editor) return;

        var picture = new Rect(map.X, map.Y, editor.SourceWidth * map.Scale, editor.SourceHeight * map.Scale);
        drawing.DrawImage(PictureConverter.ToBitmap(display), picture);

        if (editor.Crop is { } crop)
        {
            var corners = crop.Corners().Select(c => ToScreen(c, map)).ToArray();
            var frame = Polygon(corners);
            drawing.DrawGeometry(Shade, null,
                new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(bounds, 8, 8), frame));
            drawing.DrawGeometry(null, FramePen, frame);
            DrawGuides(drawing, editor, crop, map);
            foreach (var corner in corners)
                drawing.DrawRectangle(Brushes.White, null, new Rect(corner.X - 4, corner.Y - 4, 8, 8));
            var (anchor, knob, _) = HandleAt(crop, map);
            drawing.DrawLine(FramePen, anchor, knob);
            drawing.DrawEllipse(Handle, FramePen, knob, 7, 7);
        }

        if (editor.HasSeveralFaces) DrawFaces(drawing, editor, map);
    }

    private void DrawGuides(
        DrawingContext drawing, EditorViewModel editor, RotatedCrop crop, (double Scale, double X, double Y) map)
    {
        var (headTop, eyes, chin) = FrameEditor.Guides(editor.Rules);
        foreach (var (at, text, pen, brush) in new (double, string, Pen, Brush)[]
                 {
                     (headTop, "Saç üstü", GuidePen, Brushes.White),
                     (eyes, "Göz hizası", EyePen, EyeBrush),
                     (chin, "Çene", GuidePen, Brushes.White),
                 })
        {
            var left = ToScreen(crop.ToSource(0, at), map);
            var right = ToScreen(crop.ToSource(1, at), map);
            drawing.DrawLine(pen, left, right);
            var label = Text(text, 12, brush);
            var x = Math.Min(right.X + 6, ActualWidth - label.Width - 4);
            var y = Math.Clamp(right.Y - label.Height / 2, 2, Math.Max(2, ActualHeight - label.Height - 2));
            drawing.DrawRectangle(Shade, null, new Rect(x - 2, y, label.Width + 4, label.Height));
            drawing.DrawText(label, new Point(x, y));
        }
    }

    private void DrawFaces(DrawingContext drawing, EditorViewModel editor, (double Scale, double X, double Y) map)
    {
        for (var i = 0; i < editor.Faces.Count; i++)
        {
            var face = editor.Faces[i];
            var topLeft = ToScreen(new PointD(face.Left, face.Top), map);
            var area = new Rect(topLeft, new Size(face.Width * map.Scale, face.Height * map.Scale));
            if (editor.Crop is null) drawing.DrawRectangle(null, FramePen, area);
            var box = new Rect(area.X, Math.Max(0, area.Y - 24), 24, 24);
            drawing.DrawRectangle(Handle, null, box);
            var number = Text((i + 1).ToString(CultureInfo.InvariantCulture), 15, Brushes.White);
            drawing.DrawText(number, new Point(box.X + (24 - number.Width) / 2, box.Y + (24 - number.Height) / 2));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Mapping() is not { } map || _editor is not { IsBusy: false } editor) return;
        _pressed = _last = e.GetPosition(this);
        _moved = false;
        _drag = Drag.None;
        if (editor.Crop is { } crop)
        {
            var (_, knob, inside) = HandleAt(crop, map);
            if ((_pressed - knob).Length <= HandleHit)
            {
                _drag = Drag.Rotate;
                _angleOffset = inside ? 180 : 0;
            }
            else if (FrameEditor.Contains(crop, ToSource(_pressed, map)))
            {
                _drag = Drag.Move;
            }
        }
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Mapping() is not { } map || _editor is not { } editor) return;
        var position = e.GetPosition(this);
        if (!IsMouseCaptured)
        {
            Cursor = editor.Crop is not { } hover ? Cursors.Arrow
                : (position - HandleAt(hover, map).Knob).Length <= HandleHit ? Cursors.Hand
                : FrameEditor.Contains(hover, ToSource(position, map)) ? Cursors.SizeAll
                : Cursors.Arrow;
            return;
        }

        if (!_moved && (position - _pressed).Length < ClickSlack) return;
        _moved = true;
        if (_drag == Drag.Move)
        {
            editor.MoveBy((position.X - _last.X) / map.Scale, (position.Y - _last.Y) / map.Scale);
        }
        else if (_drag == Drag.Rotate && editor.Crop is { } crop)
        {
            var direction = position - ToScreen(crop.Center, map);
            var angle = Math.Atan2(direction.X, -direction.Y) * 180 / Math.PI + _angleOffset;
            if (angle > 180) angle -= 360;
            editor.SetAngle(angle);
        }
        _last = position;
    }

    protected override async void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        _drag = Drag.None;
        if (_moved || Mapping() is not { } map || _editor is not { HasSeveralFaces: true } editor) return;

        // Sürüklemeden tıklama: seçili olmayan bir yüze tıklandıysa o yüz seçilir.
        var point = ToSource(_pressed, map);
        var current = editor.Crop;
        for (var i = 0; i < editor.Faces.Count; i++)
        {
            var face = editor.Faces[i];
            if (point.X < face.Left || point.X > face.Right || point.Y < face.Top || point.Y > face.Bottom) continue;
            if (current is { } crop && FrameEditor.Contains(crop, face.Center)) return;
            await editor.ChooseFaceAsync(i);
            return;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Mapping() is not { } map || _editor is null) return;
        _editor.ZoomBy(e.Delta / 120.0, ToSource(e.GetPosition(this), map));
        e.Handled = true;
    }

    private static StreamGeometry Polygon(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], isFilled: true, isClosed: true);
            context.PolyLineTo(points.Skip(1).ToList(), isStroked: true, isSmoothJoin: false);
        }
        geometry.Freeze();
        return geometry;
    }

    private FormattedText Text(string text, double size, Brush brush) => new(
        text, CultureInfo.GetCultureInfo("tr-TR"), FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double thickness, bool dashed = false)
    {
        var pen = new Pen(brush, thickness);
        if (dashed) pen.DashStyle = new DashStyle([4, 3], 0);
        pen.Freeze();
        return pen;
    }
}
