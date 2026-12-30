using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using GZJam.Library;
using Microsoft.Data.Sqlite;

[assembly: AvaloniaTestApplication(typeof(GZCrate.App.Tests.TestAppBuilder))]

namespace GZCrate.App.Tests;

public static class TestAppBuilder
{
    /// <summary>GZJAM_TEST_FONT tries the layouts in another font: Verdana is about as wide as Linux's.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .With(new FontManagerOptions { DefaultFamilyName = Environment.GetEnvironmentVariable("GZJAM_TEST_FONT") is { Length: > 0 } font ? font : null })
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>GZCrate opens GZJam's library only at exactly the version it knows (#76), and says why not otherwise.</summary>
public sealed class LibraryStatusTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-tests-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Library(long? userVersion = null)
    {
        string path = Path.Combine(_folder, $"library-{userVersion}.db");
        var database = new LibraryDatabase(path);
        database.AddRoot(_folder);
        if (userVersion is { } version)
        {
            using var c = new SqliteConnection($"Data Source={path};Pooling=False");
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"PRAGMA user_version = {version};";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        return path;
    }

    private static long UserVersion(string path)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return (long)cmd.ExecuteScalar()!;
    }

    [Fact]
    public void A_library_at_this_version_is_opened_and_counted()
    {
        var status = LibraryStatus.Of(Library());
        Assert.True(status.CanUse);
        Assert.Contains("0 songs in 1 music folder", status.Detail);
    }

    [Fact]
    public void No_library_yet_sends_you_to_GZJam_and_makes_none()
    {
        string path = Path.Combine(_folder, "none.db");
        var status = LibraryStatus.Of(path);
        Assert.False(status.CanUse);
        Assert.Equal(LibraryVersionMatch.Missing, status.Match);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(5L, LibraryVersionMatch.Older)]       // GZJam upgrades it, not GZCrate
    [InlineData(1000L, LibraryVersionMatch.Newer)]    // a newer GZJam's: never written
    public void Another_version_is_refused_and_left_as_it_was(long version, LibraryVersionMatch match)
    {
        string path = Library(version);
        var status = LibraryStatus.Of(path);
        Assert.False(status.CanUse);
        Assert.Equal(match, status.Match);
        SqliteConnection.ClearAllPools();
        Assert.Equal(version, UserVersion(path));
    }

    [AvaloniaFact]
    public void The_window_says_what_it_found_in_its_own_look()
    {
        var status = LibraryStatus.Of(Path.Combine(_folder, "none.db"));
        var window = new MainWindow(status);
        window.Show();
        Assert.Equal("No library yet", window.FindControl<TextBlock>("Headline")!.Text);
        // GZCrate's own in-between look, not GZJam's black gig screen.
        Assert.True(window.TryFindResource("GroundBrush", window.ActualThemeVariant, out var bar));
        Assert.Equal(bar, window.Background);
        window.Close();
    }
}
