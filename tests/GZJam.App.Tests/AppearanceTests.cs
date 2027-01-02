using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using GZJam.App.ViewModels;
using GZJam.App.Views;

namespace GZJam.App.Tests;

/// <summary>Colors (#616): dark, light (day mode) or as the computer is, in Settings › Screen.</summary>
public sealed class AppearanceTests
{
    private static Color Text(AppHarness app) =>
        (app.Window.TryFindResource("TextBrush", app.Window.ActualThemeVariant, out object? brush) ? ((ISolidColorBrush)brush!).Color : default);

    [AvaloniaFact]
    public void Dark_is_the_default_and_light_turns_the_text_dark()
    {
        using var app = new AppHarness();
        var settings = app.ViewModel.Settings;
        Assert.Equal(Appearance.Dark, settings.AppearanceChoice.Value);
        Assert.Equal(ThemeVariant.Dark, app.Window.ActualThemeVariant);
        double darkText = Text(app).R;

        settings.AppearanceChoice = settings.AppearanceChoices.Single(c => c.Value == Appearance.Light);
        AppHarness.SettleIdle();
        Assert.Equal(ThemeVariant.Light, app.Window.ActualThemeVariant);
        Assert.Equal(Appearance.Light, app.Settings.Appearance);
        Assert.True(Text(app).R < darkText, "the text is darker in light mode");

        settings.AppearanceChoice = settings.AppearanceChoices.Single(c => c.Value == Appearance.FollowComputer);
        Assert.Equal(ThemeVariant.Default, Application.Current!.RequestedThemeVariant);
        settings.AppearanceChoice = settings.AppearanceChoices.Single(c => c.Value == Appearance.Dark);
        Assert.Equal(ThemeVariant.Dark, app.Window.ActualThemeVariant);
    }

    [AvaloniaFact]
    public void The_now_playing_display_stays_dark_in_light_mode()
    {
        using var app = new AppHarness(settings: new AppSettings { MatchLoudness = false, Appearance = Appearance.Light });
        var window = new Views.NowPlayingWindow { DataContext = app.ViewModel.NowPlaying };
        window.Show();
        try
        {
            Assert.Equal(ThemeVariant.Light, app.Window.ActualThemeVariant);
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The set in progress, in both, to look over (%TEMP%\gzjam-screenshots).</summary>
    [AvaloniaTheory]
    [InlineData(Appearance.Dark)]
    [InlineData(Appearance.Light)]
    public void Screenshot_a_set_in_progress(Appearance appearance)
    {
        using var app = new AppHarness(settings: new AppSettings { MatchLoudness = false, OnAirPause = OnAirPause.Tap, Appearance = appearance });
        var vm = app.ViewModel;
        var songs = app.Library.Results;
        vm.SetRating([songs[0], songs[2]], GZJam.Library.Rating.Loved);
        vm.SetEnergy([songs[0], songs[1]], GZJam.Library.Energy.High);
        vm.SetLabel([songs[0], songs[2]], "Lindy", on: true);
        vm.Queue.Add(songs.Skip(3).Take(4));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, app.ToneTrack("Jumpin' at the Woodside", seconds: 60)));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, app.ToneTrack("Every Tub", seconds: 40)));
        AppHarness.WaitFor(() => vm.Deck1!.Waveform is not null && vm.Deck2!.Waveform is not null, TimeSpan.FromSeconds(30));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        vm.Deck2!.IsCueOn = true;
        app.Play(12);
        app.Window.FindControl<DataGrid>("TrackGrid")!.SelectedIndex = 2;
        AppHarness.Settle(200);
        app.Screenshot($"appearance-{appearance.ToString().ToLowerInvariant()}");

        string name = $"appearance-{appearance.ToString().ToLowerInvariant()}";
        app.Window.OpenSettings(SettingsSection.Screen);
        AppHarness.Settle(200);
        app.Screenshot($"{name}-settings");
        app.Window.OpenSettings(SettingsSection.Sound);
        AppHarness.Settle(200);
        app.Screenshot($"{name}-settings-sound");
        app.Window.CloseSettings();
        AppHarness.Settle(200);

        // The room EQ rolled down, with a curve
        app.Window.FindControl<ToggleButton>("RoomEqKey")!.IsChecked = true;
        vm.RoomEq!.NewVenue("DC");
        vm.RoomEq.PresetCommand.Execute("boomy2");
        AppHarness.Settle(200);
        app.Screenshot($"{name}-room-eq");
        app.Window.FindControl<ToggleButton>("RoomEqKey")!.IsChecked = false;

        // A deck's EQ
        var eq = app.Window.FindControl<DeckView>("Deck2View")!.FindControl<Button>("EqButton")!;
        eq.Flyout!.ShowAt(eq);
        AppHarness.Settle(200);
        app.Screenshot($"{name}-deck-eq");
        eq.Flyout.Hide();

        // Compact and hidden decks
        vm.DeckSize = DeckSize.Compact;
        AppHarness.Settle(200);
        app.Screenshot($"{name}-compact");
        vm.DeckSize = DeckSize.Hidden;
        AppHarness.Settle(200);
        app.Screenshot($"{name}-hidden");
        vm.DeckSize = DeckSize.Full;
        AppHarness.Settle(200);
    }
}
