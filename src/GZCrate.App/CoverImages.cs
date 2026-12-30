using SkiaSharp;

namespace GZCrate.App;

/// <summary>
/// Cover pictures' sizes, and smaller copies of big ones (#76): a 3000-pixel, 5 MB scan in each of
/// 14 songs makes every song bigger and slower to look through, for nothing a screen shows. Uses
/// SkiaSharp, which Avalonia draws with already.
/// </summary>
internal static class CoverImages
{
    /// <summary>The sizes offered to shrink covers to, in pixels on the longer side.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [500, 800, 1000, 1500];

    /// <summary>
    /// The size covers are kept to, one of <see cref="Sizes"/>: what Covers last made big ones
    /// smaller to, and the most a cover from MusicBrainz is. Kept while GZCrate is open.
    /// </summary>
    public static int Limit { get; set; } = 1000;

    /// <summary>A picture's width and height, read from its header; null if it isn't a picture GZCrate can read.</summary>
    public static (int Width, int Height)? Size(byte[] data)
    {
        try
        {
            using var codec = SKCodec.Create(new SKMemoryStream(data));
            return codec is null ? null : (codec.Info.Width, codec.Info.Height);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// A copy no bigger than <paramref name="longest"/> pixels on its longer side, as a JPEG of
    /// good quality (on white, if the picture had see-through parts). Null when it's that small
    /// already, can't be read, or the copy wouldn't be smaller.
    /// </summary>
    public static byte[]? Shrink(byte[] data, int longest)
    {
        if (Size(data) is not var (width, height) || Math.Max(width, height) <= longest)
            return null;
        double scale = (double)longest / Math.Max(width, height);
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        try
        {
            using var image = SKImage.FromEncodedData(data);
            if (image is null)
                return null;
            using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            surface.Canvas.Clear(SKColors.White);
            surface.Canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var snapshot = surface.Snapshot();
            using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, 90);
            byte[] smaller = encoded.ToArray();
            return smaller.Length < data.Length ? smaller : null;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// A picture ready to go into songs: as it is when it's a JPEG or PNG no bigger than
    /// <paramref name="longest"/> pixels, else a JPEG of good quality (a WebP or a photo lying on
    /// its side shows in few players). Null when it isn't a picture GZCrate can read, or it's far
    /// too big to be a cover.
    /// </summary>
    public static byte[]? ForSongs(byte[] data, int longest)
    {
        try
        {
            using (var codec = SKCodec.Create(new SKMemoryStream(data)))
            {
                if (codec is null || (long)codec.Info.Width * codec.Info.Height > MostPixels)
                    return null;
                if (codec.EncodedFormat is SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png && codec.EncodedOrigin == SKEncodedOrigin.TopLeft
                    && Math.Max(codec.Info.Width, codec.Info.Height) <= longest)
                    return data;
            }
            using var image = SKImage.FromEncodedData(data);   // the right way up
            if (image is null)
                return null;
            double scale = Math.Min(1, (double)longest / Math.Max(image.Width, image.Height));
            int w = Math.Max(1, (int)Math.Round(image.Width * scale)), h = Math.Max(1, (int)Math.Round(image.Height * scale));
            using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            surface.Canvas.Clear(SKColors.White);
            surface.Canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var snapshot = surface.Snapshot();
            using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, 90);
            return encoded.ToArray();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The biggest picture opened: 100 megapixels, more than any scan of a sleeve.</summary>
    private const long MostPixels = 100_000_000;

    /// <summary>"3000×3000, 5.1 MB".</summary>
    public static string Describe(byte[] data) =>
        (Size(data) is var (w, h) ? $"{w}×{h}, " : "") + Bytes(data.Length);

    /// <summary>"84 KB", "5.1 MB".</summary>
    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{Math.Max(1, (int)Math.Round(bytes / 1024.0))} KB",
        _ => $"{bytes / (1024.0 * 1024):0.0} MB",
    };
}
