namespace DiscImageStudio.Avalonia.Services;

internal static class GrayscaleDither
{
    private static readonly double[] LinearLevels = Enumerable.Range(0, 256).Select(value =>
    {
        double encoded = value / 255.0;
        return 255.0 * (encoded <= 0.04045
            ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4));
    }).ToArray();

    public static byte[] Process(ReadOnlySpan<byte> bgra, int width, int height,
        bool linearizeSrgb, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (bgra.Length != checked(width * height * 4))
            throw new ArgumentException("Pixel buffer length does not match the image size.", nameof(bgra));

        byte[] output = new byte[checked(width * height)];
        double[] currentErrors = new double[checked(width + 2)];
        double[] nextErrors = new double[currentErrors.Length];
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int direction = (y & 1) == 0 ? 1 : -1;
            int x = direction > 0 ? 0 : width - 1;
            for (int column = 0; column < width; column++, x += direction)
            {
                int pixel = y * width + x;
                int offset = pixel * 4;
                double luminance = linearizeSrgb
                    ? 0.2126 * LinearLevels[bgra[offset + 2]] + 0.7152 * LinearLevels[bgra[offset + 1]] + 0.0722 * LinearLevels[bgra[offset]]
                    : (2126 * bgra[offset + 2] + 7152 * bgra[offset + 1] + 722 * bgra[offset]) / 10000.0;
                double onWhite = 255.0 - (255.0 - luminance) * bgra[offset + 3] / 255.0;
                int slot = x + 1;
                double adjusted = onWhite + currentErrors[slot];
                byte level = adjusted < 127.5 ? (byte)0 : (byte)255;
                output[pixel] = level;
                double error = adjusted - level;
                currentErrors[slot + direction] += error * (7.0 / 16.0);
                nextErrors[slot - direction] += error * (3.0 / 16.0);
                nextErrors[slot] += error * (5.0 / 16.0);
                nextErrors[slot + direction] += error * (1.0 / 16.0);
            }
            (currentErrors, nextErrors) = (nextErrors, currentErrors);
            Array.Clear(nextErrors);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return output;
    }
}
