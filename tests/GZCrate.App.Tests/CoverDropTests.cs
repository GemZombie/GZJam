using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace GZCrate.App.Tests;

/// <summary>
/// A picture dropped on the cover (#568), chosen or pasted: it's the selected songs' new cover, it
/// goes into their files with Save, and Undo puts the old ones back.
/// </summary>
public sealed class CoverDropTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-drop-").FullName;
    private readonly string _music, _pictures;
    private readonly LibraryDatabase _database;
    private readonly string _apollo, _mason, _savoy;
    private bool _gzjamOpen;

    private static readonly byte[] Red = Picture(300, 300, SKColors.Firebrick), Blue = Picture(300, 300, SKColors.SteelBlue);

    public CoverDropTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _pictures = Directory.CreateDirectory(Path.Combine(_folder, "Pictures")).FullName;
        _database.AddRoot(_music);
        _apollo = Song("Incoming/apollo.mp3", "Apollo Jump");
        _mason = Song("Incoming/mason.mp3", "Mason Flyer");
        _savoy = Song("Incoming/savoy.mp3", "Savoy");
        Directory.CreateDirectory(Path.Combine(_music, "West Coast"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static byte[] Picture(int width, int height, SKColor color, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        using var paint = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height), [color, SKColors.Gold], SKShaderTileMode.Clamp) };
        surface.Canvas.DrawRect(0, 0, width, height, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(format, 95);
        return data.ToArray();
    }

    private string Song(string relative, string title)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, new(Title: title, Artist: "Lucky Millinder"));
        return path;
    }

    private static void Put(string song, byte[] cover)
    {
        using var file = TagLib.File.Create(song);
        SongCovers.Put(file, cover);
        file.Save();
    }

    private string PictureFile(string name, byte[] data)
    {
        string path = Path.Combine(_pictures, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static byte[]? CoverOf(string song)
    {
        using var file = TagLib.File.Create(song);
        return SongCovers.Pictures(file).FirstOrDefault()?.Data.Data;
    }

    private async Task<MainWindow> WindowAsync(HttpMessageHandler? web = null)
    {
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            MoveSettingsFile = Path.Combine(_folder, "move.json"),
            SaveSettingsFile = Path.Combine(_folder, "save.json"),
            AskMove = _ => Task.FromResult(new MoveAnswer(true, false)),
            WebClient = () => new HttpClient(web ?? throw new InvalidOperationException("the web asked"), disposeHandler: false),
        };
        window.Tree.Places = () => [];
        window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        await window.OpenFolderAsync(Path.Combine(_music, "Incoming"));
        await window.Tree.Looked;
        Settle(window);
        return window;
    }

    private static void Settle(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Part<T>(Control window, string name) where T : Control => window.FindControl<T>(name)!;
    private static string Status(MainWindow window) => Part<TextBlock>(window, "StatusText").Text ?? "";
    private static string Said(MainWindow window) => Part<TextBlock>(window, "CoverText").Text ?? "";
    private static bool Outlined(MainWindow window) => Part<Border>(window, "CoverDrop").IsVisible;

    private static void Select(MainWindow window, params string[] titles)
    {
        Dispatcher.UIThread.RunJobs();
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.SelectedItems.Clear();
        foreach (var row in window.Songs.Where(r => titles.Contains(r.Title)))
            grid.SelectedItems.Add(row);
        Settle(window);
    }

    private static DataTransfer Held<T>(DataFormat<T> format, T value) where T : class
    {
        var held = new DataTransfer();
        held.Add(DataTransferItem.Create(format, value));
        return held;
    }

    private static async Task<DataTransfer> FileHeld(MainWindow window, string path)
    {
        var held = new DataTransfer();
        held.Add(DataTransferItem.CreateFile((await window.StorageProvider.TryGetFileFromPathAsync(path))!));
        return held;
    }

    private static readonly DataFormat<byte[]> Html = DataFormat.CreateBytesPlatformFormat(
        OperatingSystem.IsWindows() ? "HTML Format" : OperatingSystem.IsMacOS() ? "public.html" : "text/html");

    /// <summary>Over the cover, then let go there.</summary>
    private static async Task Drop(MainWindow window, DataTransfer held, bool takes = true)
    {
        var cover = Part<Button>(window, "CoverButton");
        var at = cover.TranslatePoint(new Point(50, 50), window)!.Value;
        window.DragDrop(at, RawDragEventType.DragEnter, held, DragDropEffects.Copy | DragDropEffects.Link);
        window.DragDrop(at, RawDragEventType.DragOver, held, DragDropEffects.Copy | DragDropEffects.Link);
        Assert.Equal(takes, Outlined(window));
        window.DragDrop(at, RawDragEventType.Drop, held, DragDropEffects.Copy | DragDropEffects.Link);
        Dispatcher.UIThread.RunJobs();
        await window.Working;
        Settle(window);
        Assert.False(Outlined(window));
    }

    [AvaloniaFact]
    public async Task A_picture_dropped_on_the_cover_goes_into_the_selected_songs_with_Save_and_Undo_takes_it_back()
    {
        Put(_mason, Blue);
        var window = await WindowAsync();
        Select(window, "Apollo Jump", "Mason Flyer");
        Assert.Equal("Drop a picture here, or press the cover to choose one.", Said(window));

        await Drop(window, await FileHeld(window, PictureFile("sleeve.jpg", Red)));
        Assert.Equal($"sleeve.jpg, {CoverImages.Describe(Red)}. Save puts it into 2 songs.", Said(window));
        Assert.Equal("A new cover for 2 songs. Not saved yet.", Status(window));
        Assert.True(Part<Image>(window, "NewCover").IsVisible);
        Assert.Equal(["Apollo Jump", "Mason Flyer"], window.Songs.Where(s => s.IsChanged).Select(s => s.Title).Order());
        Assert.Null(CoverOf(_apollo));   // nothing written yet
        Select(window, "Savoy");
        Assert.False(Part<Image>(window, "NewCover").IsVisible);

        await window.SaveAsync();
        Assert.Equal("Saved 2 files. New cover in 2 songs.", Status(window));
        Assert.Equal((Red, Red, null), (CoverOf(_apollo), CoverOf(_mason), CoverOf(_savoy)), CoversSame);
        Assert.Empty(Directory.GetFiles(Path.Combine(_music, "Incoming"), "*.jpg"));   // no file beside the songs
        Assert.DoesNotContain(window.Songs, s => s.IsChanged);
        Assert.Equal("Apollo Jump", _database.FindTrack(_apollo)!.Title);

        await window.UndoAsync();
        Assert.Equal((null, Blue, null), (CoverOf(_apollo), CoverOf(_mason), CoverOf(_savoy)), CoversSame);
        window.Close();
    }

    private static bool CoversSame((byte[]? A, byte[]? B, byte[]? C) x, (byte[]? A, byte[]? B, byte[]? C) y)
    {
        static bool Same(byte[]? p, byte[]? q) => p is null ? q is null : q is not null && p.AsSpan().SequenceEqual(q);
        return Same(x.A, y.A) && Same(x.B, y.B) && Same(x.C, y.C);
    }

    [AvaloniaFact]
    public async Task The_folder_s_picture_changes_only_when_all_its_songs_have_the_new_cover()
    {
        string beside = Path.Combine(_music, "Incoming", "folder.jpg");
        File.WriteAllBytes(beside, Blue);
        string red = PictureFile("red.jpg", Red);
        var window = await WindowAsync();
        Select(window, "Savoy");
        await Drop(window, await FileHeld(window, red));
        await window.SaveAsync();
        Assert.Equal(Blue, File.ReadAllBytes(beside));   // the other two show it

        Select(window, "Apollo Jump", "Mason Flyer", "Savoy");
        await Drop(window, await FileHeld(window, red));
        Assert.Equal("A new cover for 2 songs. Not saved yet.", Status(window));   // Savoy has it
        await window.SaveAsync();
        Assert.Equal(Red, File.ReadAllBytes(beside));   // now all three have it
        window.Close();
    }

    [AvaloniaFact]
    public async Task Given_to_every_song_it_takes_the_place_of_the_folder_s_picture_too()
    {
        string beside = Path.Combine(_music, "Incoming", "folder.jpg");
        File.WriteAllBytes(beside, Blue);
        var window = await WindowAsync();
        Select(window, "Apollo Jump", "Mason Flyer", "Savoy");
        await Drop(window, await FileHeld(window, PictureFile("red.jpg", Red)));
        await window.SaveAsync();
        Assert.Equal("Saved 3 files. New cover in 3 songs, and in place of folder.jpg.", Status(window));
        Assert.Equal(Red, File.ReadAllBytes(beside));
        await window.UndoAsync();
        Assert.Equal(Blue, File.ReadAllBytes(beside));
        Assert.Null(CoverOf(_savoy));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_picture_dragged_from_a_web_page_is_fetched()
    {
        var web = new Web(Red);
        var window = await WindowAsync(web);
        Select(window, "Savoy");
        string page = "Version:0.9\r\nSourceURL:https://records.example/lp/42\r\n<html><body><!--StartFragment--><a href=\"/big\"><img alt=\"x\" src=\"/covers/42.jpg?a=1&amp;b=2\"></a></body></html>";
        await Drop(window, Held(Html, Encoding.UTF8.GetBytes(page)));
        Assert.Equal("https://records.example/covers/42.jpg?a=1&b=2", Assert.Single(web.Asked));
        Assert.StartsWith("From records.example, 300×300", Said(window), StringComparison.Ordinal);

        await window.TakeCoverAsync(DroppedPicture.In(Held(DataFormat.Text, "https://records.example/covers/43.jpg")), "");
        Assert.Equal(2, web.Asked.Count);

        web.Answer = HttpStatusCode.Forbidden;
        await window.TakeCoverAsync(DroppedPicture.In(Held(DataFormat.Text, "https://records.example/covers/44.jpg")), "");
        Assert.Equal("Couldn't take the picture: records.example didn't give it.", Status(window));
        (web.Answer, web.Kind) = (HttpStatusCode.OK, "text/html");
        await window.TakeCoverAsync(DroppedPicture.In(Held(DataFormat.Text, "https://records.example/lp/42")), "");
        Assert.Equal("Couldn't take the picture: that's a web page, not a picture.", Status(window));
        Assert.NotNull(window.Songs.Single(s => s.Title == "Savoy").Cover);   // the one before still waits
        window.Close();
    }

    [Theory]
    [InlineData("<IMG SRC='//img.example/a.png'>", "https://img.example/a.png")]
    [InlineData("<img data-src=\"no.jpg\" src=https://img.example/b.jpg>", "https://img.example/b.jpg")]
    [InlineData("<p>no picture</p>", null)]
    public void A_web_page_s_picture_is_found(string html, string? address) => Assert.Equal(address, DroppedPicture.PictureIn(html));

    [AvaloniaFact]
    public async Task What_isn_t_a_picture_isn_t_taken()
    {
        var window = await WindowAsync();
        Select(window, "Savoy");
        await Drop(window, Held(DataFormat.Text, "just some words"), takes: false);
        string notes = Path.Combine(_pictures, "notes.txt");
        await File.WriteAllTextAsync(notes, "words", Token);
        Assert.False(DroppedPicture.MayHold(await FileHeld(window, notes)));
        await Drop(window, await FileHeld(window, PictureFile("broken.jpg", [1, 2, 3])));
        Assert.Equal("Couldn't take the picture: GZCrate can't read it.", Status(window));
        Assert.DoesNotContain(window.Songs, s => s.IsChanged);

        // Nobody to give it to.
        Part<DataGrid>(window, "SongGrid").SelectedItems.Clear();
        Settle(window);
        Assert.False(Part<Button>(window, "CoverButton").IsEnabled);
        Assert.Equal("", Said(window));
        await Drop(window, Held(Html, Encoding.UTF8.GetBytes("<img src='https://a.example/b.jpg'>")), takes: false);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_cover_s_menu_chooses_pastes_keeps_the_full_size_and_forgets()
    {
        byte[] scan = Picture(1600, 1200, SKColors.SeaGreen);
        var window = await WindowAsync();
        Select(window, "Savoy");
        window.AskPicture = () => Task.FromResult<string?>(PictureFile("scan.jpg", scan));
        await window.ChooseCoverAsync();
        var savoy = window.Songs.Single(s => s.Title == "Savoy");
        Assert.Equal((CoverImages.Limit, CoverImages.Limit * 3 / 4), CoverImages.Size(savoy.Cover!.Picture));
        Assert.Contains("made smaller from 1600×1200", Said(window));

        var menu = (MenuFlyout)Part<Button>(window, "CoverButton").Flyout!;
        menu.ShowAt(Part<Button>(window, "CoverButton"));
        Assert.Equal(["Choose a picture…", "Paste a picture", $"Keep it full size ({CoverImages.Describe(scan)})", "Forget the new cover"],
            menu.Items.OfType<MenuItem>().Where(i => i.IsVisible).Select(i => i.Header));
        menu.Hide();
        window.CoverAtFullSize();
        Assert.Equal(scan, savoy.Cover!.Picture);
        window.ForgetCover();
        Assert.False(savoy.IsChanged);
        Assert.False(Part<Image>(window, "NewCover").IsVisible);
        menu.ShowAt(Part<Button>(window, "CoverButton"));
        Assert.Equal(["Choose a picture…", "Paste a picture"], menu.Items.OfType<MenuItem>().Where(i => i.IsVisible).Select(i => i.Header));
        menu.Hide();

        await window.Clipboard!.SetTextAsync("words");
        await window.PasteCoverAsync();
        Assert.Equal("There's no picture to paste. Copy one first, then paste it here.", Status(window));
        await window.Clipboard!.SetFileAsync((await window.StorageProvider.TryGetFileFromPathAsync(PictureFile("copied.jpg", Red)))!);
        await window.PasteCoverAsync();
        Assert.Equal(Red, savoy.Cover!.Picture);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_new_cover_goes_along_when_its_song_is_moved_and_waits_while_GZJam_is_open()
    {
        var window = await WindowAsync();
        Select(window, "Savoy");
        await Drop(window, await FileHeld(window, PictureFile("red.jpg", Red)));
        await window.MoveSongsAsync([window.Songs.Single(s => s.Title == "Savoy")], Path.Combine(_music, "West Coast"));
        await window.OpenFolderAsync(Path.Combine(_music, "West Coast"));
        Settle(window);
        Assert.NotNull(Assert.Single(window.Songs).Cover);

        _gzjamOpen = true;
        window.Tick();
        Assert.True(Assert.Single(window.Songs).Waits);
        Assert.False(Part<Button>(window, "SaveButton").IsEnabled);
        _gzjamOpen = false;
        window.Tick();
        await window.SaveAsync();
        Assert.Equal(Red, CoverOf(Path.Combine(_music, "West Coast", "savoy.mp3")));
        window.Close();
    }

    private static async Task LookedAsync(MainWindow window)
    {
        await window.CoversLooked;
        Settle(window);
    }

    /// <summary>A press on the cover, and what its menu lists: "✓" marks the choice.</summary>
    private static List<string> Listed(MainWindow window)
    {
        var button = Part<Button>(window, "CoverButton");
        var at = button.TranslatePoint(new Point(90, 90), window)!.Value;   // on the arrow
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);
        return ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().Where(i => i.IsVisible)
            .Select(i => (Avalonia.Automation.AutomationProperties.GetName(i) ?? (string)i.Header!) + (i.IsChecked ? " ✓" : "")).ToList();
    }

    private static async Task ChooseAsync(MainWindow window, string name)
    {
        var menu = (MenuFlyout)Part<Button>(window, "CoverButton").Flyout!;
        var item = menu.Items.OfType<MenuItem>().Single(i => Avalonia.Automation.AutomationProperties.GetName(i) == name);
        Assert.True(item.Bounds.Height > 20, $"{name}: {item.Bounds}");
        var at = item.TranslatePoint(new Point(30, item.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);
        await window.Working;
        await LookedAsync(window);
    }

    /// <summary>The selected songs' covers are listed (#609): one of them goes to all, is swapped for another, and taken back.</summary>
    [AvaloniaFact]
    public async Task One_song_s_cover_is_given_to_all_the_selected_ones()
    {
        byte[] big = Picture(1400, 1400, SKColors.SeaGreen);   // bigger than a new cover is kept: it's borrowed as it is
        Put(_apollo, Red);
        Put(_mason, big);
        DateTime masons = File.GetLastWriteTimeUtc(_mason);
        string red = $"Apollo Jump, {CoverImages.Describe(Red)}", green = $"Mason Flyer, {CoverImages.Describe(big)}", keep = "< keep >, each song's own";
        string[] rest = ["Choose a picture…", "Paste a picture"];
        var window = await WindowAsync();
        Select(window, "Apollo Jump", "Mason Flyer", "Savoy");
        await LookedAsync(window);
        Assert.True(Part<Border>(window, "CoverArrow").IsVisible);
        Assert.Equal("2 different covers, and 1 song with none. Press the cover to give one of them to all.", Said(window));
        Assert.Equal([keep + " ✓", red, green, .. rest], Listed(window));

        // The first song's: it has it, so what's said is about the other two.
        await ChooseAsync(window, red);
        Assert.Equal("A new cover for 2 songs. Not saved yet.", Status(window));
        Assert.Equal($"From “Apollo Jump”, {CoverImages.Describe(Red)}. Save puts it into 2 songs.", Said(window));
        Assert.Equal([keep, red + " ✓", green, .. rest], Listed(window));
        await ChooseAsync(window, green);
        Assert.Equal(["Apollo Jump", "Savoy"], window.Songs.Where(s => s.IsChanged).Select(s => s.Title).Order());
        Assert.True(Part<Image>(window, "NewCover").IsVisible);
        Assert.Equal([keep, red, green + " ✓", .. rest], Listed(window));
        await ChooseAsync(window, keep);
        Assert.DoesNotContain(window.Songs, s => s.IsChanged);
        Assert.Equal([keep + " ✓", red, green, .. rest], Listed(window));
        await ChooseAsync(window, green);
        Assert.Equal((Red, big, null), (CoverOf(_apollo), CoverOf(_mason), CoverOf(_savoy)), CoversSame);   // nothing written yet

        await window.SaveAsync();
        await LookedAsync(window);
        Assert.Equal((big, big, big), (CoverOf(_apollo), CoverOf(_mason), CoverOf(_savoy)), CoversSame);
        Assert.Equal(masons, File.GetLastWriteTimeUtc(_mason));
        Assert.False(Part<Border>(window, "CoverArrow").IsVisible);   // they share it now
        Assert.Equal(rest, Listed(window));
        Part<Button>(window, "CoverButton").Flyout!.Hide();
        await window.UndoAsync();
        await LookedAsync(window);
        Assert.Equal((Red, big, null), (CoverOf(_apollo), CoverOf(_mason), CoverOf(_savoy)), CoversSame);
        Assert.True(Part<Border>(window, "CoverArrow").IsVisible);

        Select(window, "Mason Flyer");
        await LookedAsync(window);
        Assert.False(Part<Border>(window, "CoverArrow").IsVisible);   // one song has nobody to borrow from
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_new_cover_one_song_waits_with_and_the_folder_s_picture_can_be_borrowed_too()
    {
        var window = await WindowAsync();
        Select(window, "Savoy");
        await Drop(window, await FileHeld(window, PictureFile("red.jpg", Red)));
        Select(window, "Apollo Jump", "Mason Flyer", "Savoy");
        await LookedAsync(window);
        string dropped = $"New, not saved yet, {CoverImages.Describe(Red)}";
        Assert.Equal(["< keep >, each song's own", dropped, "Choose a picture…", "Paste a picture"], Listed(window));
        await ChooseAsync(window, dropped);
        Assert.All(window.Songs, s => Assert.Equal(Red, s.Cover?.Picture));
        window.ForgetCover();

        File.WriteAllBytes(Path.Combine(_music, "Incoming", "folder.jpg"), Blue);
        Put(_savoy, Red);
        Select(window, "Apollo Jump", "Savoy");
        await LookedAsync(window);
        Assert.Equal("2 different covers. Press the cover to give one of them to all.", Said(window));
        await window.BorrowCoverAsync(_apollo);
        Assert.Equal(Blue, window.Songs.Single(s => s.Title == "Savoy").Cover?.Picture);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1360, 820)]
    [InlineData("Light", 1360, 820)]
    [InlineData("Dark", 900, 560)]
    public async Task How_the_songs_covers_are_listed(string theme, int width, int height)
    {
        Put(_apollo, Red);
        Put(_mason, Blue);
        Put(Song("Incoming/shout.mp3", "Shout, Sister, Shout"), Blue);
        var window = await WindowAsync();
        window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        (window.Width, window.Height) = (width, height);
        Select(window, "Apollo Jump", "Mason Flyer", "Savoy", "Shout, Sister, Shout");
        await LookedAsync(window);
        Assert.Equal(["< keep >, each song's own ✓", $"2 songs, {CoverImages.Describe(Blue)}", $"Apollo Jump, {CoverImages.Describe(Red)}"], Listed(window).Take(3));
        var words = Part<TextBlock>(window, "CoverText");
        Assert.True(words.Bounds.Height < Part<Button>(window, "CoverButton").Bounds.Height, $"the words {words.Bounds}");
        using var frame = window.CaptureRenderedFrame()!;
        string shots = Path.Combine(Path.GetTempPath(), "gzjam-screenshots");
        Directory.CreateDirectory(shots);
        frame.Save(Path.Combine(shots, $"gzcrate-covers-{theme}-{width}.png"), new PngBitmapEncoderOptions());
        window.Close();
    }

    /// <summary>What the cover shows, once the art thread is done: red, blue, or no picture.</summary>
    private static async Task<string> ShownAsync(MainWindow window, string expected)
    {
        var art = Part<GZJam.UI.Controls.AlbumArt>(window, "Cover");
        string shown = "";
        for (int i = 0; i < 60 && shown != expected; i++)
        {
            await Task.Delay(50, Token);
            Settle(window);
            using var frame = window.CaptureRenderedFrame()!;
            using var stream = new MemoryStream();
            frame.Save(stream, new PngBitmapEncoderOptions());
            using var picture = SKBitmap.Decode(stream.ToArray());
            var at = art.TranslatePoint(new Point(15, 15), window)!.Value;
            var color = picture.GetPixel((int)at.X, (int)at.Y);
            shown = !art.HasPicture && !Part<Image>(window, "NewCover").IsVisible ? "none" : color.Red > color.Blue ? "red" : "blue";
        }
        return shown;
    }

    /// <summary>The picture on screen follows the files (#580), for songs in GZJam's library and outside it.</summary>
    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task A_new_cover_still_shows_once_it_s_saved(bool inLibrary, bool hadOne)
    {
        string elsewhere = Directory.CreateDirectory(Path.Combine(_folder, "Elsewhere")).FullName;
        string song = inLibrary ? _apollo : Path.Combine(elsewhere, "apollo.mp3");
        if (!inLibrary)
            File.Copy(_apollo, song);
        if (hadOne)
            Put(song, Blue);
        string before = hadOne ? "blue" : "none";
        var window = await WindowAsync();
        if (!inLibrary)
        {
            await window.OpenFolderAsync(elsewhere);
            Settle(window);
        }
        Select(window, "Apollo Jump");
        Assert.Equal(before, await ShownAsync(window, before));
        await window.TakeCoverAsync(DroppedPicture.OfFile(PictureFile("red.bmp", Bmp(200, SKColors.Firebrick))), "");
        Assert.Equal("red", await ShownAsync(window, "red"));
        await window.SaveAsync();
        Assert.NotEqual(Blue, CoverOf(song));
        Assert.False(Part<Image>(window, "NewCover").IsVisible);   // what shows is the file's
        Assert.Equal("red", await ShownAsync(window, "red"));
        await window.UndoAsync();
        Assert.Equal(before, await ShownAsync(window, before));
        window.Close();
    }

    /// <summary>A folder's picture is every song's in it that has none of its own.</summary>
    [AvaloniaFact]
    public async Task Another_song_shows_the_folder_s_new_picture_too()
    {
        File.WriteAllBytes(Path.Combine(_music, "Incoming", "folder.jpg"), Blue);
        var window = await WindowAsync();
        Select(window, "Mason Flyer");
        Assert.Equal("blue", await ShownAsync(window, "blue"));
        File.WriteAllBytes(Path.Combine(_music, "Incoming", "folder.new"), Red);
        File.Move(Path.Combine(_music, "Incoming", "folder.new"), Path.Combine(_music, "Incoming", "folder.jpg"), overwrite: true);
        Select(window, "Savoy");
        window.Fields.Single(f => f.Field == SongFields.Genre).Text = "Swing";
        await window.SaveAsync();
        Select(window, "Mason Flyer");
        Assert.Equal("red", await ShownAsync(window, "red"));
        window.Close();
    }

    /// <summary>A Windows bitmap: 24 bits a pixel, one color.</summary>
    private static byte[] Bmp(int side, SKColor color)
    {
        int row = (side * 3 + 3) / 4 * 4;
        using var stream = new MemoryStream();
        using var to = new BinaryWriter(stream);
        to.Write("BM"u8);
        to.Write(54 + row * side);
        to.Write(0);
        to.Write(54);
        to.Write(40);
        to.Write(side);
        to.Write(side);
        to.Write((short)1);
        to.Write((short)24);
        for (int i = 0; i < 6; i++)
            to.Write(0);
        byte[] line = new byte[row];
        for (int x = 0; x < side; x++)
            (line[x * 3], line[x * 3 + 1], line[x * 3 + 2]) = (color.Blue, color.Green, color.Red);
        for (int y = 0; y < side; y++)
            to.Write(line);
        return stream.ToArray();
    }

    [AvaloniaFact]
    public async Task Library_only_saves_the_tags_and_the_cover_waits_for_the_files()
    {
        var window = await WindowAsync();
        window.GoToLibrary();
        Settle(window);
        await window.Listed;
        Part<ListBox>(window, "AlbumList").SelectedIndex = 0;
        Settle(window);
        Select(window, "Savoy");
        window.SaveInto(libraryOnly: true);
        await Drop(window, await FileHeld(window, PictureFile("red.jpg", Red)));
        await window.SaveAsync();
        Assert.Equal("A cover goes into the files: choose Into the files to save it.", Status(window));
        window.Fields.Single(f => f.Field == SongFields.Genre).Text = "Swing";
        await window.SaveAsync();
        Assert.Contains("The new cover isn't saved: covers go into the files.", Status(window));
        Assert.Null(CoverOf(_savoy));
        window.SaveInto(libraryOnly: false);
        await window.SaveAsync();
        Assert.Equal(Red, CoverOf(_savoy));
        window.Close();
    }

    [Fact]
    public void Pictures_are_made_ready_for_songs()
    {
        Assert.Same(Red, CoverImages.ForSongs(Red, 1000));
        byte[] webp = Picture(400, 400, SKColors.Firebrick, SKEncodedImageFormat.Webp);
        Assert.Equal("image/jpeg", SongCovers.MimeType(CoverImages.ForSongs(webp, 1000)!));   // few players show WebP
        Assert.Null(CoverImages.ForSongs([1, 2, 3], 1000));

        // A photo taken with the phone on its side: turned the right way up.
        byte[] photo = Picture(400, 200, SKColors.Firebrick);
        byte[] turned = [.. photo[..2], 0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0, .. photo[2..]];
        Assert.Equal((200, 400), CoverImages.Size(CoverImages.ForSongs(turned, 1000)!));
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task Pictures_of_it(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        try
        {
            Put(_apollo, Blue);
            var window = await WindowAsync();
            (window.Width, window.Height) = (1280, 760);
            Select(window, "Apollo Jump", "Mason Flyer");
            Shot(window, $"cover-1-before-{theme}");
            var held = await FileHeld(window, PictureFile("Lucky Days sleeve.jpg", Picture(1600, 1600, SKColors.Firebrick)));
            var at = Part<Button>(window, "CoverButton").TranslatePoint(new Point(50, 50), window)!.Value;
            window.DragDrop(at, RawDragEventType.DragEnter, held, DragDropEffects.Copy);
            window.DragDrop(at, RawDragEventType.DragOver, held, DragDropEffects.Copy);
            Shot(window, $"cover-2-over-{theme}");
            await Drop(window, held);
            Shot(window, $"cover-3-dropped-{theme}");
            Part<Button>(window, "CoverButton").Flyout!.ShowAt(Part<Button>(window, "CoverButton"));
            Shot(window, $"cover-4-menu-{theme}");
            window.Close();
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new PngBitmapEncoderOptions());
    }

    /// <summary>A web server that gives the same picture for every address.</summary>
    private sealed class Web(byte[] picture) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        public HttpStatusCode Answer { get; set; } = HttpStatusCode.OK;
        public string Kind { get; set; } = "image/jpeg";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            var content = new ByteArrayContent(picture);
            content.Headers.ContentType = new(Kind);
            return Task.FromResult(new HttpResponseMessage(Answer) { Content = content });
        }
    }
}
