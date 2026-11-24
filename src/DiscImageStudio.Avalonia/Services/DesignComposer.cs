using DiscImageStudio.Core;
using SkiaSharp;
using Svg.Skia;

namespace DiscImageStudio.Avalonia.Services;

internal static class DesignComposer
{
    public const int GenerationSize = 8192;

    public static void Render(IReadOnlyList<ProjectLayer> layers, double outerRadiusMm,
        int size, string outputPath, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        if (!double.IsFinite(outerRadiusMm) || outerRadiusMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(outerRadiusMm));
        var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using SKSurface surface = SKSurface.Create(info) ?? throw new InvalidOperationException("无法创建合成图。");
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        float pixelsPerMm = (float)(size / (2 * outerRadiusMm));
        for (int index = layers.Count - 1; index >= 0; index--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ProjectLayer layer = layers[index];
            if (!layer.Visible) continue;
            bool vector = SvgLayer.IsSvg(layer.ImagePath);
            using SKBitmap? bitmap = vector ? null : SKBitmap.Decode(layer.ImagePath)
                ?? throw new InvalidDataException($"无法读取图片：{layer.ImagePath}");
            using SKSvg? svg = vector ? SvgLayer.Load(layer.ImagePath) : null;
            SKRect source = svg?.Picture?.CullRect ?? new SKRect(0, 0, bitmap!.Width, bitmap.Height);
            double fit = 2 * outerRadiusMm / Math.Max(source.Width, source.Height);
            float width = (float)(source.Width * fit * layer.Scale * pixelsPerMm);
            float height = (float)(source.Height * fit * layer.Scale * pixelsPerMm);
            canvas.Save();
            canvas.Translate(size / 2f + (float)layer.TranslateXMm * pixelsPerMm,
                size / 2f + (float)layer.TranslateYMm * pixelsPerMm);
            canvas.RotateDegrees((float)layer.RotationDeg);
            using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
            if (svg?.Picture is { } picture)
            {
                canvas.Translate(-width / 2, -height / 2);
                canvas.Scale(width / source.Width, height / source.Height);
                canvas.Translate(-source.Left, -source.Top);
                canvas.DrawPicture(picture, paint);
            }
            else canvas.DrawBitmap(bitmap!, new SKRect(-width / 2, -height / 2, width / 2, height / 2), paint);
            canvas.Restore();
        }
        cancellationToken.ThrowIfCancellationRequested();
        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("无法编码合成图。");
        using FileStream output = new(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        data.SaveTo(output);
    }
}
