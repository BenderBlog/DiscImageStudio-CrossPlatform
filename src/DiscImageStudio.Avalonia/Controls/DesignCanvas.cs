using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DiscImageStudio.Core;
using DiscImageStudio.Avalonia.Services;

namespace DiscImageStudio.Avalonia.Controls;

internal sealed class DesignCanvas : Control
{
    private readonly Dictionary<string, Bitmap> _images = new(StringComparer.Ordinal);
    private IReadOnlyList<ProjectLayer> _layers = [];
    private Point? _dragStart;
    private ProjectLayer? _dragLayer;
    private DragMode _dragMode;
    private enum DragMode { Move, Resize, Rotate }

    public double OuterRadiusMm { get; set; } = 56.8;
    public double InnerRadiusMm { get; set; } = 24.5;
    public string? SelectedId { get; set; }
    public Action<string?>? SelectionChanged { get; set; }
    public Action<ProjectLayer>? LayerChanged { get; set; }

    public void SetLayers(IReadOnlyList<ProjectLayer> layers)
    {
        var paths = layers.Select(layer => layer.ImagePath).ToHashSet(StringComparer.Ordinal);
        foreach (string path in _images.Keys.Where(path => !paths.Contains(path)).ToArray())
        {
            _images[path].Dispose();
            _images.Remove(path);
        }
        _layers = layers;
        foreach (ProjectLayer layer in layers)
        {
            try
            {
                if (!_images.ContainsKey(layer.ImagePath))
                {
                    if (SvgLayer.IsSvg(layer.ImagePath))
                    {
                        using var stream = new MemoryStream(SvgLayer.RenderPreview(layer.ImagePath));
                        _images.Add(layer.ImagePath, new Bitmap(stream));
                    }
                    else _images.Add(layer.ImagePath, new Bitmap(layer.ImagePath));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                                              or NotSupportedException or System.Xml.XmlException)
            {
                continue;
            }
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double diameter = Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) - 32);
        double pixelsPerMm = diameter / (2 * OuterRadiusMm);
        Point center = new(Bounds.Width / 2, Bounds.Height / 2);
        Rect disc = new(center.X - diameter / 2, center.Y - diameter / 2, diameter, diameter);
        context.DrawEllipse(Brushes.White, new Pen(Brushes.Gray, 1), center, diameter / 2, diameter / 2);
        using (context.PushGeometryClip(new EllipseGeometry(disc)))
        {
            for (int index = _layers.Count - 1; index >= 0; index--)
            {
                ProjectLayer layer = _layers[index];
                if (!layer.Visible || !_images.TryGetValue(layer.ImagePath, out Bitmap? image)) continue;
                double fit = 2 * OuterRadiusMm / Math.Max(image.PixelSize.Width, image.PixelSize.Height);
                double width = image.PixelSize.Width * fit * layer.Scale * pixelsPerMm;
                double height = image.PixelSize.Height * fit * layer.Scale * pixelsPerMm;
                double x = center.X + layer.TranslateXMm * pixelsPerMm;
                double y = center.Y + layer.TranslateYMm * pixelsPerMm;
                Matrix transform = Matrix.CreateRotation(layer.RotationDeg * Math.PI / 180) * Matrix.CreateTranslation(x, y);
                using (context.PushTransform(transform))
                {
                    Rect dest = new(-width / 2, -height / 2, width, height);
                    context.DrawImage(image, new Rect(image.Size), dest);
                }
            }
        }
        context.DrawEllipse(null, new Pen(Brushes.Gray, 1), center, InnerRadiusMm * pixelsPerMm, InnerRadiusMm * pixelsPerMm);
        ProjectLayer? selected = _layers.FirstOrDefault(layer => layer.Id == SelectedId);
        if (selected is not null && selected.Visible && _images.TryGetValue(selected.ImagePath, out Bitmap? selectedImage))
        {
            (double width, double height) = LayerSize(selected, selectedImage, pixelsPerMm);
            Matrix transform = Matrix.CreateRotation(selected.RotationDeg * Math.PI / 180)
                * Matrix.CreateTranslation(center.X + selected.TranslateXMm * pixelsPerMm, center.Y + selected.TranslateYMm * pixelsPerMm);
            using (context.PushTransform(transform))
            {
                Rect bounds = new(-width / 2, -height / 2, width, height);
                context.DrawRectangle(null, new Pen(Brushes.DodgerBlue, 2), bounds);
                foreach (Point handle in Corners(width, height))
                    context.DrawRectangle(Brushes.White, new Pen(Brushes.DodgerBlue, 1), new Rect(handle.X - 4, handle.Y - 4, 8, 8));
                context.DrawLine(new Pen(Brushes.DodgerBlue, 1), new Point(0, -height / 2), new Point(0, -height / 2 - 18));
                context.DrawEllipse(Brushes.White, new Pen(Brushes.DodgerBlue, 1), new Point(0, -height / 2 - 18), 5, 5);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Point point = e.GetPosition(this);
        double pixelsPerMm = Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) - 32) / (2 * OuterRadiusMm);
        double px = (point.X - Bounds.Width / 2) / pixelsPerMm;
        double py = (point.Y - Bounds.Height / 2) / pixelsPerMm;
        ProjectLayer? selected = _layers.FirstOrDefault(layer => layer.Id == SelectedId);
        DragMode? handleMode = selected is null ? null : HitHandle(selected, px, py, pixelsPerMm);
        if (handleMode is null) selected = _layers.FirstOrDefault(layer => Contains(layer, px, py));
        _dragMode = handleMode ?? DragMode.Move;
        SelectedId = selected?.Id;
        SelectionChanged?.Invoke(SelectedId);
        _dragStart = point;
        _dragLayer = selected;
        if (selected is not null) e.Pointer.Capture(this);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragStart is not { } start || _dragLayer is not { } layer) return;
        Point point = e.GetPosition(this);
        double pixelsPerMm = Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) - 32) / (2 * OuterRadiusMm);
        double centerX = Bounds.Width / 2 + layer.TranslateXMm * pixelsPerMm;
        double centerY = Bounds.Height / 2 + layer.TranslateYMm * pixelsPerMm;
        if (_dragMode == DragMode.Resize)
        {
            double initial = Math.Sqrt(Math.Pow(start.X - centerX, 2) + Math.Pow(start.Y - centerY, 2));
            double current = Math.Sqrt(Math.Pow(point.X - centerX, 2) + Math.Pow(point.Y - centerY, 2));
            if (initial > 1) LayerChanged?.Invoke(layer with { Scale = Math.Clamp(layer.Scale * current / initial, 0.05, 20) });
        }
        else if (_dragMode == DragMode.Rotate)
        {
            double initial = Math.Atan2(start.Y - centerY, start.X - centerX);
            double current = Math.Atan2(point.Y - centerY, point.X - centerX);
            LayerChanged?.Invoke(layer with { RotationDeg = (layer.RotationDeg + (current - initial) * 180 / Math.PI) % 360 });
        }
        else LayerChanged?.Invoke(layer with
        {
            TranslateXMm = layer.TranslateXMm + (point.X - start.X) / pixelsPerMm,
            TranslateYMm = layer.TranslateYMm + (point.Y - start.Y) / pixelsPerMm
        });
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragStart = null;
        _dragLayer = null;
        e.Pointer.Capture(null);
    }

    private bool Contains(ProjectLayer layer, double x, double y)
    {
        if (!layer.Visible || !_images.TryGetValue(layer.ImagePath, out Bitmap? image)) return false;
        double angle = -layer.RotationDeg * Math.PI / 180;
        double dx = x - layer.TranslateXMm;
        double dy = y - layer.TranslateYMm;
        double localX = dx * Math.Cos(angle) - dy * Math.Sin(angle);
        double localY = dx * Math.Sin(angle) + dy * Math.Cos(angle);
        double fit = 2 * OuterRadiusMm / Math.Max(image.PixelSize.Width, image.PixelSize.Height);
        return Math.Abs(localX) <= image.PixelSize.Width * fit * layer.Scale / 2
            && Math.Abs(localY) <= image.PixelSize.Height * fit * layer.Scale / 2;
    }

    private DragMode? HitHandle(ProjectLayer layer, double x, double y, double pixelsPerMm)
    {
        if (!layer.Visible || !_images.TryGetValue(layer.ImagePath, out Bitmap? image)) return null;
        (double width, double height) = LayerSize(layer, image, 1);
        double angle = -layer.RotationDeg * Math.PI / 180;
        double dx = x - layer.TranslateXMm, dy = y - layer.TranslateYMm;
        double localX = dx * Math.Cos(angle) - dy * Math.Sin(angle);
        double localY = dx * Math.Sin(angle) + dy * Math.Cos(angle);
        double tolerance = 10 / pixelsPerMm;
        if (Math.Abs(localX) <= tolerance && Math.Abs(localY - (-height / 2 - 18 / pixelsPerMm)) <= tolerance)
            return DragMode.Rotate;
        foreach (Point corner in Corners(width, height))
            if (Math.Abs(localX - corner.X) <= tolerance && Math.Abs(localY - corner.Y) <= tolerance) return DragMode.Resize;
        return null;
    }

    private (double Width, double Height) LayerSize(ProjectLayer layer, Bitmap image, double pixelsPerMm)
    {
        double fit = 2 * OuterRadiusMm / Math.Max(image.PixelSize.Width, image.PixelSize.Height);
        return (image.PixelSize.Width * fit * layer.Scale * pixelsPerMm, image.PixelSize.Height * fit * layer.Scale * pixelsPerMm);
    }

    private static Point[] Corners(double width, double height) =>
        [new(-width / 2, -height / 2), new(width / 2, -height / 2), new(width / 2, height / 2), new(-width / 2, height / 2)];
}
