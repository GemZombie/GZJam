using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Before GZCrate first changes anything, it keeps the copy of GZJam's library GZJam keeps each
/// day (#76), and when it can't, it changes nothing.
/// </summary>
public sealed class LibraryBackupTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-backup-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly string _settings;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public LibraryBackupTests()
    {
        _databasePath = Path.Combine(_folder, "library.db");
        _settings = Path.Combine(_folder, "settings.json");
        _database = new LibraryDatabase(_databasePath);
        _music = Path.Combine(_folder, "Music");
        Directory.CreateDirectory(_music);
        _root = _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Backups => Path.Combine(_folder, LibraryBackupFile.AutomaticFolder);

    private async Task<MainWindow> Opened()
    {
        TestMp3.Write(Path.Combine(_music, "Jump", "Caldonia.mp3"), new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jump"));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        File.WriteAllText(_settings, """{ "Theme": "Dark" }""");
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false) { KeepsBackups = true, SettingsFile = _settings };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;
        return window;
    }

    [AvaloniaFact]
    public async Task The_first_save_keeps_GZJams_daily_copy_of_the_library_first()
    {
        var window = await Opened();
        Assert.False(Directory.Exists(Backups));   // opening changes nothing

        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1945";
        await window.SaveAsync();
        Assert.Equal("Saved 1 file.", window.FindControl<TextBlock>("StatusText")!.Text);
        string backup = Assert.Single(Directory.GetFiles(Backups));
        Assert.Equal($"GZJam automatic backup {DateTime.Now:yyyy-MM-dd}.gzjam", Path.GetFileName(backup));
        using (var zip = ZipFile.OpenRead(backup))
        {
            Assert.NotNull(zip.GetEntry("library.db"));
            using var settings = new StreamReader(zip.GetEntry("settings.json")!.Open());
            Assert.Contains("Dark", settings.ReadToEnd(), StringComparison.Ordinal);
        }
        DateTime made = File.GetLastWriteTimeUtc(backup);

        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";
        await window.SaveAsync();
        Assert.Equal(made, File.GetLastWriteTimeUtc(Assert.Single(Directory.GetFiles(Backups))));   // today's is made
        window.Close();
    }

    [AvaloniaFact]
    public async Task Nothing_changes_when_the_library_cant_be_backed_up()
    {
        var window = await Opened();
        File.WriteAllText(Backups, "");   // a file where the backups folder goes
        string song = Path.Combine(_music, "Jump", "Caldonia.mp3");
        byte[] before = File.ReadAllBytes(song);

        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1945";
        await window.SaveAsync();

        Assert.StartsWith("GZCrate changed nothing: it couldn't back up GZJam's library first (", window.FindControl<TextBlock>("StatusText")!.Text, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(song));
        Assert.True(window.FindControl<Button>("SaveButton")!.IsEnabled);   // the change waits, to save once it can
        window.Close();
    }
}
