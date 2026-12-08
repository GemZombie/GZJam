using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using GZJam.App.ViewModels;
using GZJam.App.Views;
using GZJam.Library;
using GZJam.Testing;

namespace GZJam.App.Tests;

/// <summary>
/// The now-playing screen (#464): what the room hears, large, on a second monitor facing the
/// dancers, with the last few songs and, if the DJ wants, what's next.
/// </summary>
public sealed class NowPlayingTests
{
    private static readonly PixelRect Laptop = new(0, 0, 2880, 1800), Portable = new(2880, 0, 1920, 1080);

    [Fact]
    public void It_goes_on_the_screen_GZJams_window_isnt_on_and_never_on_the_only_one()
    {
        // GZJam on the laptop: the portable monitor; moved to the portable: the laptop.
        Assert.Equal(1, MainWindow.ChooseNowPlayingScreen([Laptop, Portable], new PixelRect(100, 100, 1600, 1000)));
        Assert.Equal(0, MainWindow.ChooseNowPlayingScreen([Laptop, Portable], new PixelRect(3000, 50, 1600, 900)));
        // Straddling both, it's on the one it's mostly on.
        Assert.Equal(1, MainWindow.ChooseNowPlayingScreen([Laptop, Portable], new PixelRect(2000, 0, 1400, 900)));
        // Three: the biggest of the others.
        var projector = new PixelRect(-3840, 0, 3840, 2160);
        Assert.Equal(2, MainWindow.ChooseNowPlayingScreen([Laptop, Portable, projector], new PixelRect(100, 100, 1600, 1000)));
        // One screen: nowhere.
        Assert.Equal(-1, MainWindow.ChooseNowPlayingScreen([Laptop], new PixelRect(100, 100, 1600, 1000)));
        Assert.Equal(-1, MainWindow.ChooseNowPlayingScreen([], new PixelRect(100, 100, 1600, 1000)));
    }

    private static Track Song(AppHarness app, string title, double seconds = 20)
    {
        Track track = app.ToneTrack(title, seconds);
        track.Album = "The Original American Decca Recordings";
        track.Year = 1938;
        return track;
    }

    [AvaloniaFact]
    public void It_shows_the_song_the_room_hears_the_last_few_and_what_is_next_only_if_asked()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        NowPlayingViewModel screen = vm.NowPlaying;
        screen.IsShown = true;
        screen.Refresh();
        Assert.True(screen.IsIdle);   // nothing played yet tonight: only the name

        var earlier = new[] { "Moten Swing", "Lester Leaps In", "Shiny Stockings", "Corner Pocket" };
        for (int i = 0; i < earlier.Length; i++)
            vm.History.Record(app.ToneTrack(earlier[i], 5), DateTime.UtcNow.AddMinutes(i - 20), "1", 0, TimeSpan.FromMinutes(3));
        Track playing = Song(app, "Jumpin' at the Woodside");
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, playing));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, app.ToneTrack("Every Tub", 20)));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(1);
        screen.Refresh();

        Assert.False(screen.IsIdle);
        Assert.Equal("Jumpin' at the Woodside", screen.Title);
        Assert.Equal("Test Band", screen.Artist);
        Assert.Equal("The Original American Decca Recordings · 1938", screen.Details);
        Assert.Equal("NOW PLAYING", screen.Heading);
        Assert.True(screen.IsPlaying);
        Assert.InRange(screen.Progress, 0.01, 0.2);
        // The last three, latest first.
        Assert.Equal(["Corner Pocket", "Shiny Stockings", "Lester Leaps In"], screen.Earlier.Select(e => e.Title));
        // Once the room's heard 30 seconds, the song's in History: still not "earlier".
        vm.History.Record(playing, DateTime.UtcNow, "1", 0, TimeSpan.FromSeconds(20));
        screen.Refresh();
        Assert.Equal("Corner Pocket", screen.Earlier[0].Title);

        // What's next: not unless the DJ shows it.
        Assert.False(screen.HasNext);
        vm.Settings.NowPlayingShowsNext = true;
        Assert.StartsWith("Every Tub", screen.NextText);
        vm.Settings.NowPlayingShowsNext = false;
        Assert.False(screen.HasNext);

        // Paused: still the song (a gap, an announcement), its bar gone.
        vm.Deck1.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        screen.Refresh();
        Assert.Equal("Jumpin' at the Woodside", screen.Title);
        Assert.False(screen.IsPlaying);
        Assert.Equal("NOW PLAYING", screen.Heading);
    }

    [AvaloniaFact]
    public void Sharing_the_night_it_steps_back_to_the_logo_once_the_music_has_stopped_past_the_gap()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        var clock = new ManualTime();
        NowPlayingViewModel screen = vm.NowPlaying;
        screen.Clock = clock;
        screen.IsShown = true;
        screen.Refresh();
        Assert.True(screen.ShowsLogo);   // nothing played yet: the logo

        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, Song(app, "Jumpin' at the Woodside")));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(1);
        screen.Refresh();
        Assert.False(screen.ShowsLogo);

        // Stopped: alone (the setting off), still the song, then LAST PLAYED; never the logo.
        vm.Deck1.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        screen.Refresh();
        clock.Advance(TimeSpan.FromMinutes(2));
        screen.Refresh();
        Assert.Equal("LAST PLAYED", screen.Heading);
        Assert.False(screen.SteppedBack);
        Assert.False(screen.ShowsLogo);

        // Sharing the night: the logo, at once now it's been stopped that long.
        vm.Settings.NowPlayingStepsBack = true;
        Assert.True(app.Settings.NowPlayingStepsBack);
        Assert.True(screen.ShowsLogo);

        // GZJam plays again: the song, straight back.
        vm.Deck1.TogglePlayCommand.Execute(null);
        app.Play(0.5);
        screen.Refresh();
        Assert.False(screen.ShowsLogo);
        Assert.Equal("NOW PLAYING", screen.Heading);

        // A gap between songs, and a few seconds more, never blinks it; past that, the logo.
        vm.Deck1.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        screen.Refresh();
        clock.Advance(TimeSpan.FromSeconds(app.Settings.GapSeconds) + NowPlayingViewModel.StepBackAfterGap - TimeSpan.FromSeconds(1));
        screen.Refresh();
        Assert.False(screen.ShowsLogo);
        Assert.Equal("Jumpin' at the Woodside", screen.Title);
        clock.Advance(TimeSpan.FromSeconds(1));
        screen.Refresh();
        Assert.True(screen.ShowsLogo);
    }

    [AvaloniaFact]
    public void Screenshot_now_playing_logo()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        var window = new NowPlayingWindow { DataContext = vm.NowPlaying, Width = 1920 / 2.0, Height = 1080 / 2.0 };
        vm.NowPlaying.IsShown = true;
        vm.NowPlaying.Refresh();
        window.Show();
        try
        {
            AppHarness.Settle(200);
            Assert.True(window.FindControl<Control>("IdleName")!.IsEffectivelyVisible);
            using var frame = window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppHarness.ScreenshotDirectory, "now-playing-logo.png"), new PngBitmapEncoderOptions());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Turned_on_with_one_screen_it_waits_for_a_second_and_says_so()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        Assert.SkipUnless(app.Window.Screens.All.Count <= 1, "The headless platform has one screen, or none.");
        vm.Settings.NowPlayingScreen = true;
        AppHarness.Settle(50);
        Assert.False(vm.NowPlaying.IsShown);   // never on the DJ's screen
        Assert.Contains("second screen", vm.Notice);
        Assert.True(app.Settings.NowPlayingScreen);   // remembered: it shows once one's plugged in
    }

    [AvaloniaFact]
    public void Screenshot_now_playing()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        var earlier = new[] { ("Moten Swing", 0), ("Lester Leaps In", 4), ("Shiny Stockings", 8) };
        foreach (var (title, minutes) in earlier)
            vm.History.Record(app.ToneTrack(title, 5), DateTime.UtcNow.AddMinutes(minutes - 15), "1", 0, TimeSpan.FromMinutes(3));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, Song(app, "Jumpin' at the Woodside", 60)));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, app.ToneTrack("Every Tub", 20)));
        vm.Settings.NowPlayingShowsNext = true;
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(20);

        var window = new NowPlayingWindow { DataContext = vm.NowPlaying, Width = 1920 / 2.0, Height = 1080 / 2.0 };
        window.SetValue(GZJam.App.Controls.AlbumArt.CacheProperty, vm.Art);
        vm.NowPlaying.IsShown = true;
        vm.NowPlaying.Refresh();
        window.Show();
        try
        {
            AppHarness.Settle(200);
            Assert.True(window.FindControl<TextBlock>("TitleText")!.IsEffectivelyVisible);
            Assert.False(window.FindControl<Control>("IdleName")!.IsEffectivelyVisible);
            Assert.Equal(3, window.FindControl<ItemsControl>("EarlierList")!.ItemCount);
            Assert.True(window.FindControl<TextBlock>("NextLine")!.IsEffectivelyVisible);
            using var frame = window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(AppHarness.ScreenshotDirectory, "now-playing.png"), new PngBitmapEncoderOptions());
        }
        finally
        {
            window.Close();
        }
    }
}
