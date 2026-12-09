using Avalonia.Controls;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;
using Avalonia.Headless.XUnit;
using GZJam.App.ViewModels;
using GZJam.App.Views;
using GZJam.Library;
using GZJam.Testing;

namespace GZJam.App.Tests;

/// <summary>Settings › Library › iTunes or Music library (#97): turned on, read, kept up to date, turned off.</summary>
public sealed class ITunesAppTests
{
    private static string SaveLibrary(AppHarness app, FakeITunes itunes)
    {
        string folder = Path.Combine(app.WorkDirectory, "iTunes");
        Directory.CreateDirectory(folder);
        return itunes.Save(folder).FullName;
    }

    [AvaloniaFact]
    public void Turned_on_its_stars_and_plays_show_and_turned_off_the_plays_go_and_the_hearts_stay()
    {
        using var app = new AppHarness();
        Track loved = app.Library.Results[0], played = app.Library.Results[1];
        var itunes = new FakeITunes();
        int l = itunes.Song(loved.Path, rating: 100);
        int p = itunes.Song(played.Path, plays: 9, last: DateTime.UtcNow.AddDays(-3));
        itunes.Playlist("P", "Friday", songs: [p, l]);
        string file = SaveLibrary(app, itunes);

        ITunesSync? sync = AppHarness.Await(app.ViewModel.ITunes.TurnOnAsync(file));
        AppHarness.Settle();

        Assert.NotNull(sync);
        Assert.Equal(file, app.Settings.ITunesLibraryFile);
        Assert.Equal(Rating.Loved, app.Library.Results.Single(t => t.Path == loved.Path).Rating);
        Track shown = app.Library.Results.Single(t => t.Path == played.Path);
        Assert.Equal(9, shown.PlayCount);
        Assert.NotNull(shown.LastPlayedUtc);
        Assert.False(shown.IsPlayedTonight);
        Assert.Equal($"2 songs, 1 playlist, from {file}.", app.ViewModel.Settings.ITunes.StatusText);
        Assert.StartsWith($"{app.ViewModel.ITunes.SourceName}: 2 songs and 1 playlist read.", app.ViewModel.Notice);

        // Its playlist, in the panel under an iTunes folder, opens as any playlist does.
        PlaylistFolderRow folder = Assert.Single(app.Library.PlaylistRows.OfType<PlaylistFolderRow>(), r => r.Folder.Name == "iTunes");
        folder.IsExpanded = true;
        PlaylistInfo friday = Assert.Single(app.Library.PlaylistRows.OfType<PlaylistInfo>(), r => r.Name == "Friday");
        Assert.True(friday.FollowsITunes);
        Assert.Contains("From iTunes", friday.Tip);
        app.Library.OpenPlaylist(friday.Id);
        AppHarness.Settle();
        Assert.Equal([played.Path, loved.Path], app.Library.Results.Select(t => t.Path));
        app.Library.OpenPlaylist(null);
        AppHarness.Settle();

        AppHarness.Await(app.ViewModel.ITunes.TurnOffAsync());
        AppHarness.Settle();

        Assert.Null(app.Settings.ITunesLibraryFile);
        Assert.Equal("Off.", app.ViewModel.ITunes.StatusText);
        Assert.Equal(0, app.Library.Results.Single(t => t.Path == played.Path).PlayCount);
        Assert.Equal(Rating.Loved, app.Library.Results.Single(t => t.Path == loved.Path).Rating);
        Assert.DoesNotContain(app.Library.Playlists, x => x.Name == "Friday");
        Assert.DoesNotContain(app.Library.PlaylistRows.OfType<PlaylistFolderRow>(), r => r.Folder.Name == "iTunes");
    }

    [AvaloniaFact]
    public void A_change_in_iTunes_is_read_by_itself_once_the_file_is_left_alone()
    {
        using var app = new AppHarness();
        Track song = app.Library.Results[0];
        app.ViewModel.ITunes.QuietFor = TimeSpan.FromMilliseconds(100);
        var before = new FakeITunes();
        before.Song(song.Path, rating: 100);
        string file = SaveLibrary(app, before);
        AppHarness.Await(app.ViewModel.ITunes.TurnOnAsync(file));
        Assert.Equal(Rating.Loved, app.Database.GetMarks(song.Path).Rating);

        var after = new FakeITunes();
        after.Song(song.Path, rating: 20);
        File.WriteAllText(file, after.Xml());

        for (int i = 0; i < 50 && app.Database.GetMarks(song.Path).Rating != Rating.Rejected; i++)
            AppHarness.Settle(100);
        Assert.Equal(Rating.Rejected, app.Database.GetMarks(song.Path).Rating);
        AppHarness.Settle(300);
        Assert.Equal(Rating.Rejected, app.Library.Results.Single(t => t.Path == song.Path).Rating);
    }

    [AvaloniaFact]
    public void An_unchanged_file_isnt_read_again_and_a_missing_one_says_how_to_share_it()
    {
        using var app = new AppHarness();
        var itunes = new FakeITunes();
        itunes.Song(app.Library.Results[0].Path);
        string file = SaveLibrary(app, itunes);
        AppHarness.Await(app.ViewModel.ITunes.TurnOnAsync(file));

        Assert.Null(AppHarness.Await(app.ViewModel.ITunes.ReadAsync(force: false)));   // as it was: not read again

        File.Delete(file);
        Assert.Null(AppHarness.Await(app.ViewModel.ITunes.ReadAsync(force: true)));
        Assert.Contains(OperatingSystem.IsMacOS() ? "isn't there. To read the Music app's library itself"
            : "isn't there. In iTunes, turn on Edit › Preferences › Advanced › Share iTunes Library XML", app.ViewModel.ITunes.StatusText);
    }

    [AvaloniaFact]
    public void The_Music_apps_library_off_a_Mac_says_to_choose_a_file()
    {
        if (OperatingSystem.IsMacOS())
            return;
        using var app = new AppHarness();
        Assert.Null(AppHarness.Await(app.ViewModel.ITunes.TurnOnAsync(ViewModels.ITunesViewModel.MusicAppSource)));

        Assert.True(app.ViewModel.ITunes.FromMusicApp);
        Assert.Equal("The Music app's library can only be read on a Mac. Choose a library file with FILE… instead.", app.ViewModel.ITunes.StatusText);
        AppHarness.Await(app.ViewModel.ITunes.TurnOffAsync());
        Assert.False(app.ViewModel.ITunes.IsOn);
    }

    [AvaloniaFact]
    public void Its_own_Media_folder_comes_in_by_itself_and_songs_elsewhere_can_be_added()
    {
        using var app = new AppHarness();
        string media = Path.Combine(app.WorkDirectory, "iTunes Media");
        string own = Path.Combine(media, "Music", "Basie", "Live", "own.mp3");
        string elsewhere = Path.Combine(app.WorkDirectory, "Elsewhere", "Webb", "elsewhere.mp3");
        foreach (string path in new[] { own, elsewhere })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(app.Library.Results[0].Path, path);
        }
        var itunes = new FakeITunes { MusicFolder = media };
        itunes.Song(app.Library.Results[0].Path);
        itunes.Song(own, rating: 100);
        itunes.Song(elsewhere, rating: 20);
        string file = SaveLibrary(app, itunes);
        AppHarness.Await(app.ViewModel.ITunes.TurnOnAsync(file));
        AppHarness.Settle();

        // Its Media folder's songs: in, with no asking, as its own (not its podcasts).
        Assert.Contains(app.Database.GetRoots(), r => r.Path == Path.Combine(media, "Music"));
        Assert.Equal(Rating.Loved, app.Database.FindTrack(own)!.Rating);

        // A song somewhere else: Settings offers to add its folder.
        Assert.True(app.ViewModel.ITunes.HasOutside);
        Assert.Equal($"1 song isn't in your music folders: {Path.Combine(app.WorkDirectory, "Elsewhere")}. Add them to play them.", app.ViewModel.ITunes.OutsideText);
        app.Window.OpenSettings(SettingsSection.Library);
        AppHarness.Settle();
        Assert.True(app.Window.FindControl<SettingsPanel>("SettingsPanel")!.FindControl<Button>("ITunesAddFoldersButton")!.IsEffectivelyVisible);
        Assert.True(app.Window.FindControl<SettingsPanel>("SettingsPanel")!.FindControl<ToggleButton>("ITunesSwitch")!.IsChecked);
        app.Screenshot("itunes-settings");

        AppHarness.Await(app.ViewModel.ITunes.AddOutsideFoldersAsync());
        AppHarness.Settle();

        Assert.False(app.ViewModel.ITunes.HasOutside);
        Assert.Equal(Rating.Rejected, app.Database.FindTrack(elsewhere)!.Rating);
    }

    [AvaloniaFact]
    public void At_startup_its_Media_folder_comes_in_even_if_the_library_is_unchanged()
    {
        using var app = new AppHarness();
        string media = Path.Combine(app.WorkDirectory, "iTunes Media");
        string own = Path.Combine(media, "Music", "Basie", "own.mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.Copy(app.Library.Results[0].Path, own);
        var itunes = new FakeITunes { MusicFolder = media };
        itunes.Song(own);
        string file = SaveLibrary(app, itunes);
        AppHarness.Await(app.ViewModel.ITunes.TurnOnAsync(file));
        // As 1.12.0-beta.1 left it: read, but its Media folder not a music folder.
        app.Database.RemoveRoot(app.Database.GetRoots().Single(r => r.Path == Path.Combine(media, "Music")).Id);

        AppHarness.Await(app.ViewModel.ITunes.StartAsync());
        AppHarness.Settle();

        Assert.Contains(app.Database.GetRoots(), r => r.Path == Path.Combine(media, "Music"));
        Assert.NotNull(app.Database.FindTrack(own));
    }

    [AvaloniaFact]
    public void It_is_a_source_of_its_own_with_its_songs_its_playlists_and_its_Media_folder_apart_from_My_music()
    {
        using var app = new AppHarness();
        LibraryViewModel library = app.Library;
        int mine = library.Results.Count;
        Track inMine = library.Results[0], alsoMine = library.Results[1];
        string media = Path.Combine(app.WorkDirectory, "iTunes Media");
        string own = Path.Combine(media, "Music", "Basie", "Live", "own.mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.Copy(inMine.Path, own);
        var itunes = new FakeITunes { MusicFolder = media };
        int a = itunes.Song(inMine.Path);
        int b = itunes.Song(own);
        itunes.Playlist("F", "Swing Sets", folder: true);
        itunes.Playlist("P", "Friday", songs: [b, a], parent: "F");
        string file = SaveLibrary(app, itunes);
        Assert.DoesNotContain(library.Sources, s => s.Kind == LibrarySource.ITunes);

        AppHarness.Await(app.ViewModel.ITunes.TurnOnAsync(file));
        AppHarness.Settle();
        string name = app.ViewModel.ITunes.SourceName;

        // Beside My music, with its count: its songs here, wherever they are.
        SourceViewModel source = Assert.Single(library.Sources, s => s.Kind == LibrarySource.ITunes);
        Assert.Equal(name, source.Name);
        Assert.Equal(1, library.Sources.IndexOf(source));
        Assert.Equal("2", source.CountText);

        // My music: as it was, its Media folder not in it.
        library.ChooseSource(LibrarySource.MyMusic);
        AppHarness.Settle();
        Assert.Equal(mine, library.Results.Count);
        Assert.DoesNotContain(library.Results, t => t.Path == own);
        Assert.DoesNotContain(library.FolderRows, r => r.IsITunes);

        // Chosen: all its songs, and in the tree its playlists, then its Media folder.
        library.ChooseSource(LibrarySource.ITunes);
        AppHarness.Settle();
        Assert.Equal(new[] { inMine.Path, own }.Order(), library.Results.Select(t => t.Path).Order());
        Assert.DoesNotContain(library.Results, t => t.Path == alsoMine.Path);
        Assert.Equal($"All of {name}", library.ScopeText);
        Assert.Equal(["Playlists", "Swing Sets", "Music"], library.FolderRows.Select(r => r.Name));   // its playlists open the first time
        Assert.True(library.FolderRows[0].IsITunesList);
        FolderNodeViewModel folder = library.FolderRows.Single(r => r.Name == "Swing Sets");
        folder.IsExpanded = true;
        AppHarness.Settle();

        // One of its playlists: its songs in its order, still under its source.
        FolderNodeViewModel friday = library.FolderRows.Single(r => r.Name == "Friday");
        Assert.True(friday.IsITunesPlaylist);
        Assert.True(friday.HasPlaylistIcon);
        Assert.False(friday.HasFolderIcon);
        library.SelectedFolder = friday;
        AppHarness.Settle();
        Assert.Equal(LibrarySource.ITunes, library.Source);
        Assert.Equal([own, inMine.Path], library.Results.Select(t => t.Path));

        // Its Media folder: a folder as any other, not one to remove (it would come back).
        FolderNodeViewModel music = library.FolderRows.Single(r => r.IsRoot && r.IsFolder);
        Assert.Equal("Music", music.Name);
        Assert.False(music.IsRemovableRoot);
        library.SelectedFolder = music;
        AppHarness.Settle();
        Assert.Equal([own], library.Results.Select(t => t.Path));
        app.Screenshot("itunes-source");

        // Turned off: the source goes, and its folder is My music's again.
        AppHarness.Await(app.ViewModel.ITunes.TurnOffAsync());
        AppHarness.Settle();
        Assert.DoesNotContain(library.Sources, s => s.Kind == LibrarySource.ITunes);
        Assert.Equal(LibrarySource.MyMusic, library.Source);
        Assert.Contains(library.FolderRows, r => r.IsRoot && r.Node.FullPath == Path.Combine(media, "Music"));
    }
}
