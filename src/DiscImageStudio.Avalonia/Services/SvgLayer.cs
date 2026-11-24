using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;
using Svg.Skia;

namespace DiscImageStudio.Avalonia.Services;

internal static class SvgLayer
{
    private const long MaxBytes = 32L * 1024 * 1024;
    private static readonly Regex UrlReference = new(@"url\(([^)]*)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsSvg(string path) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    public static SKSvg Load(string path)
    {
        using FileStream input = File.OpenRead(path);
        if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException("SVG 文件大小超出限制。");
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes };
        using XmlReader reader = XmlReader.Create(input, settings);
        XDocument document = XDocument.Load(reader);
        XElement root = document.Root ?? throw new InvalidDataException("SVG 内容为空。");
        if (!root.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("文件不是 SVG。");
        int count = 0;
        foreach (XElement element in root.DescendantsAndSelf().ToArray())
        {
            if (++count > 100_000 || element.Ancestors().Take(130).Count() > 128)
                throw new InvalidDataException("SVG 结构超出限制。");
            if (element.Name.LocalName is "script" or "foreignObject") { element.Remove(); continue; }
            if (element.Name.LocalName == "style" && (element.Value.Contains("@import", StringComparison.OrdinalIgnoreCase)
                || HasExternalUrl(element.Value))) { element.Remove(); continue; }
            foreach (XAttribute attribute in element.Attributes().ToArray())
            {
                string name = attribute.Name.LocalName;
                if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                    || (name.Equals("href", StringComparison.OrdinalIgnoreCase) && !attribute.Value.TrimStart().StartsWith('#'))
                    || HasExternalUrl(attribute.Value))
                    attribute.Remove();
            }
        }
        using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)));
        var svg = new SKSvg();
        if (svg.Load(bytes) is not { } picture || picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
            throw new InvalidDataException("无法读取 SVG 图片。");
        return svg;
    }

    private static bool HasExternalUrl(string value)
        => UrlReference.Matches(value).Any(match => !match.Groups[1].Value.Trim().Trim('\'', '"').StartsWith('#'));

    public static byte[] RenderPreview(string path)
    {
        using SKSvg svg = Load(path);
        SKPicture picture = svg.Picture!;
        SKRect bounds = picture.CullRect;
        float scale = 1024f / Math.Max(bounds.Width, bounds.Height);
        int width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Scale(scale);
        surface.Canvas.Translate(-bounds.Left, -bounds.Top);
        surface.Canvas.DrawPicture(picture);
        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
