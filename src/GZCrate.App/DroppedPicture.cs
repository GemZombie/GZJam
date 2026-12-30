using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace GZCrate.App;

/// <summary>
/// The picture in a drop or on the clipboard (#568): a picture file, a picture itself, or one
/// dragged from a web page, which a browser hands over as the page's code or its address.
/// Read while the drop lasts; what's on the web is fetched after it.
/// </summary>
internal sealed partial record DroppedPicture(byte[]? Data, string? File, Uri? Web, string From)
{
    /// <summary>The kinds of picture file taken.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"];

    /// <summary>The most read from a file or the web: a cover is never this big.</summary>
    private const int MostBytes = 60 * 1024 * 1024;

    // A piece of a web page, as each system calls it.
    private static readonly DataFormat<byte[]> Html = DataFormat.CreateBytesPlatformFormat(
        OperatingSystem.IsWindows() ? "HTML Format" : OperatingSystem.IsMacOS() ? "public.html" : "text/html");

    public static bool IsPicture(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static DroppedPicture OfFile(string path) => new(null, path, null, Path.GetFileName(path));

    /// <summary>Whether a drop may hold a picture, asked while it's still over the cover.</summary>
    public static bool MayHold(IDataTransfer dropped)
    {
        if (dropped.Contains(DataFormat.File) && dropped.TryGetFiles() is { Length: > 0 } files)
            return files.Any(f => IsPicture(f.TryGetLocalPath() ?? f.Name));
        if (dropped.Contains(DataFormat.Bitmap) || dropped.Contains(Html))
            return true;
        return dropped.Contains(DataFormat.Text) && (dropped.TryGetText() is not { } text || Address(text) is not null);
    }

    public static DroppedPicture? In(IDataTransfer dropped) =>
        Choose(dropped.TryGetFiles()?.Select(f => f.TryGetLocalPath()), dropped.TryGetBitmap(), dropped.TryGetValue(Html), dropped.TryGetText());

    /// <summary>What's on the clipboard: read bit by bit, as it's another program's.</summary>
    public static async Task<DroppedPicture?> InAsync(IAsyncDataTransfer copied) =>
        Choose((await copied.TryGetFilesAsync())?.Select(f => f.TryGetLocalPath()), await copied.TryGetBitmapAsync(), await copied.TryGetValueAsync(Html), await copied.TryGetTextAsync());

    private static DroppedPicture? Choose(IEnumerable<string?>? files, Bitmap? bitmap, byte[]? html, string? text)
    {
        using (bitmap)
        {
            if (files?.FirstOrDefault(f => f is not null && IsPicture(f)) is { } file)
                return OfFile(file);
            if (bitmap is not null)
            {
                using var stream = new MemoryStream();
                bitmap.Save(stream, new PngBitmapEncoderOptions());
                return new DroppedPicture(stream.ToArray(), null, null, "Pasted");
            }
        }
        if (html is not null && PictureIn(PageText(html)) is { } inPage)
            return OfAddress(inPage);
        return text is not null && Address(text) is { } address ? OfAddress(address) : null;
    }

    private static DroppedPicture? OfAddress(string address)
    {
        if (address.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            // A small picture written into the page itself.
            int comma = address.IndexOf(',');
            if (comma < 0 || !address[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                return null;
            try
            {
                return new DroppedPicture(Convert.FromBase64String(Uri.UnescapeDataString(address[(comma + 1)..])), null, null, "From a web page");
            }
            catch (FormatException)
            {
                return null;
            }
        }
        return Uri.TryCreate(address, UriKind.Absolute, out var web) && web.Scheme is "http" or "https"
            ? new DroppedPicture(null, null, web, "From " + web.Host) : null;
    }

    /// <summary>A web address on its own, or null for any other text.</summary>
    private static string? Address(string text)
    {
        text = text.Trim();
        return !text.Any(char.IsWhiteSpace) && (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) ? text : null;
    }

    /// <summary>The address of the first picture in a piece of a web page.</summary>
    internal static string? PictureIn(string html)
    {
        if (ImageTag().Match(html) is not { Success: true } image)
            return null;
        string address = WebUtility.HtmlDecode(image.Groups["src"].Value).Trim();
        if (address.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return address;
        // Windows says which page it's from, for an address that starts there.
        if (Uri.TryCreate(SourceLine().Match(html).Groups["page"].Value.Trim(), UriKind.Absolute, out var page) && Uri.TryCreate(page, address, out var whole))
            return whole.AbsoluteUri;
        return address.StartsWith("//", StringComparison.Ordinal) ? "https:" + address : address;
    }

    /// <summary>UTF-8 but for some Linux browsers, which hand over UTF-16.</summary>
    private static string PageText(byte[] html) =>
        html is [0xFF, 0xFE, ..] || html.Length > 1 && html[1] == 0 ? Encoding.Unicode.GetString(html) : Encoding.UTF8.GetString(html);

    [GeneratedRegex("""<img\b[^>]*?\ssrc\s*=\s*(?:"(?<src>[^"]*)"|'(?<src>[^']*)'|(?<src>[^\s>]+))""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ImageTag();

    [GeneratedRegex(@"^SourceURL:(?<page>.*)$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SourceLine();

    /// <summary>The picture's bytes, and why not when there are none. Reads the file or the web: run off the window's thread.</summary>
    public async Task<(byte[]? Data, string? Why)> ReadAsync(Func<HttpClient> client, CancellationToken stop = default)
    {
        if (Data is not null)
            return (Data, null);
        try
        {
            if (File is not null)
                return new FileInfo(File).Length > MostBytes ? (null, "the file is too big for a cover") : (await System.IO.File.ReadAllBytesAsync(File, stop), null);
            using var http = client();
            using var answer = await http.GetAsync(Web, HttpCompletionOption.ResponseHeadersRead, stop);
            if (!answer.IsSuccessStatusCode)
                return (null, $"{Web!.Host} didn't give it");
            if (answer.Content.Headers.ContentLength > MostBytes)
                return (null, "it's too big for a cover");
            if (answer.Content.Headers.ContentType?.MediaType is "text/html")
                return (null, "that's a web page, not a picture");
            await using var stream = await answer.Content.ReadAsStreamAsync(stop);
            using var data = new MemoryStream();
            byte[] piece = new byte[81920];
            for (int read; (read = await stream.ReadAsync(piece, stop)) > 0;)
            {
                data.Write(piece, 0, read);
                if (data.Length > MostBytes)
                    return (null, "it's too big for a cover");
            }
            return (data.ToArray(), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, "the file couldn't be read");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return (null, $"{Web?.Host} didn't answer");
        }
    }

    public static HttpClient NewClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GZCrate", "2"));
        http.DefaultRequestHeaders.Accept.ParseAdd("image/jpeg, image/png, image/webp;q=0.9, image/*;q=0.8");
        return http;
    }
}
