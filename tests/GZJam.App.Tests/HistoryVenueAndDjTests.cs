using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.App.ViewModels;
using GZJam.Library;

namespace GZJam.App.Tests;

/// <summary>Where a night was (#457) and who played it (#458), in History.</summary>
public sealed class HistoryVenueAndDjTests
{
    private static readonly DateTime Tonight = DateTime.UtcNow.AddMinutes(-60);

    private static void Record(AppHarness app, string title, int minute) =>
        app.ViewModel.History.Record(app.ToneTrack(title), Tonight.AddMinutes(minute), "1", 0, TimeSpan.FromMinutes(3));

    /// <summary>A past night at a venue, straight into the library.</summary>
    private static void PastNight(AppHarness app, int daysAgo, string venue, string title)
    {
        DateTime when = DateTime.UtcNow.AddDays(-daysAgo);
        PlaySession night = app.Database.StartOrContinueSession(when, HistoryViewModel.ContinueWithin);
        app.Database.AddPlay(night.Id, app.ToneTrack(title), when, "1", 0);
        app.Database.SetSessionVenue(night.Id, venue);
    }

    [AvaloniaFact]
    public void Tonight_is_at_the_venue_loaded_and_choosing_another_puts_it_right()
    {
        using var app = new AppHarness();
        HistoryViewModel history = app.ViewModel.History;
        RoomEqViewModel room = app.ViewModel.RoomEq!;
        Record(app, "No venue yet", 0);
        Assert.Null(history.SelectedVenue);

        room.NewVenue("The Grand Hall");
        Assert.Null(history.SelectedVenue);   // from the next song on: trying a venue's EQ at home moves no night
        Record(app, "First", 4);
        Assert.Equal("The Grand Hall", history.SelectedVenue);
        Assert.True(history.ShowsVenue);

        room.NewVenue("The Barn");            // it was last week's
        Record(app, "Second", 8);
        Assert.Equal("The Barn", history.SelectedVenue);

        room.RenameVenue("The Red Barn");
        Assert.Equal("The Red Barn", history.SelectedVenue);
        Assert.Equal("The Red Barn", app.Library.Venue);

        // Said in History, it stays, until another venue is chosen.
        history.SetSelectedVenue(null);
        Record(app, "Third", 12);
        Assert.Null(history.SelectedVenue);
        room.SelectedVenue = "The Grand Hall";
        Record(app, "Fourth", 16);
        Assert.Equal("The Grand Hall", history.SelectedVenue);
    }

    [AvaloniaFact]
    public void One_venues_nights_can_be_shown_alone()
    {
        using var app = new AppHarness();
        PastNight(app, 21, "The Barn", "Barn song");
        PastNight(app, 14, "The Grand Hall", "Hall song");
        HistoryViewModel history = app.ViewModel.History;
        history.Reload();
        Assert.Equal(3, history.Sessions.Count);

        history.OnlyVenue = "The Barn";
        Assert.Equal(["This session", "The Barn"], history.Sessions.Select(s => s.Session?.Venue ?? s.Label));
        Assert.Equal(["Barn song"], history.Plays.Select(p => p.Title));   // its latest night, straight away
        Assert.Contains(" · The Barn · 1 song", history.SelectedSession!.Label);
        Assert.False(history.ShowsVenue);   // the drop-down says it

        history.OnlyVenue = null;
        Assert.Equal(3, history.Sessions.Count);
        Assert.Equal(["Barn song"], history.Plays.Select(p => p.Title));
    }

    [AvaloniaFact]
    public void A_handover_partway_through_the_night_credits_each_dj_with_their_songs()
    {
        using var app = new AppHarness();
        HistoryViewModel history = app.ViewModel.History;
        Record(app, "Opener", 0);
        Assert.Null(history.Plays[0].DjHeading);   // no names, nothing shown
        Assert.False(history.ShowsDj);

        history.SetDj("Ann");
        Record(app, "Anns first", 4);
        Record(app, "Anns second", 8);
        history.SetDj("Bob");
        Record(app, "Bobs", 12);
        Assert.Equal(["No name", "Ann", null, "Bob"], history.Plays.Select(p => p.DjHeading));

        // The opener was Ann's too; a name typed in other capitals is the same DJ.
        history.SetPlayedBy([history.Plays[0]], "ann ");
        Assert.Equal(["Ann", null, null, "Bob"], history.Plays.Select(p => p.DjHeading));
        Assert.Equal(["Ann", "Bob"], history.Djs);
        Assert.Contains("DJs: Ann, Bob", history.SetListForSelected()!.Value.Text);

        // Remembered, and as saved.
        Assert.Equal("Bob", app.Settings.Dj);
        var reopened = new HistoryViewModel(app.Database, app.Settings);
        Assert.Equal(["Ann", null, null, "Bob"], reopened.Plays.Select(p => p.DjHeading));
        Assert.True(reopened.ShowsDj);
    }

    [AvaloniaFact]
    public void The_menus_offer_the_names_and_the_venues()
    {
        using var app = new AppHarness();
        PastNight(app, 14, "The Barn", "Barn song");
        HistoryViewModel history = app.ViewModel.History;
        history.Reload();
        app.ViewModel.ShowHistory = true;
        AppHarness.Settle(100);
        var button = app.Window.FindControl<Button>("SessionMenuButton")!;
        var djItem = app.Window.FindControl<MenuItem>("SessionDjItem")!;
        var venueItem = app.Window.FindControl<MenuItem>("SessionVenueItem")!;

        // Before tonight's first song: who's playing can be said already.
        button.Flyout!.ShowAt(button);
        AppHarness.Settle(100);
        Assert.Equal("Who's playing now", djItem.Header);
        Assert.False(venueItem.IsEffectivelyEnabled);
        button.Flyout.Hide();

        // A past night: who played it, and where it was.
        history.SelectedSession = history.Sessions[1];
        history.SetPlayedBy([.. history.Plays], "Ann");
        button.Flyout.ShowAt(button);
        AppHarness.Settle(100);
        Assert.Equal("Played by", djItem.Header);
        Assert.Equal(["Ann", "No name"], Names(djItem));
        Assert.Equal(["No venue", "The Barn"], Names(venueItem));
        button.Flyout.Hide();

        static string[] Names(MenuItem menu) => menu.Items.OfType<MenuItem>().Select(i => i.Header).OfType<TextBlock>().Select(t => t.Text!).ToArray();
    }

    [AvaloniaFact]
    public async Task A_search_for_songs_played_here_follows_the_venue()
    {
        using var app = new AppHarness();
        RoomEqViewModel room = app.ViewModel.RoomEq!;
        room.NewVenue("The Barn");
        Track song = app.Library.Results[0];
        int all = app.Library.Results.Count;
        DateTime when = DateTime.UtcNow.AddDays(-14);
        PlaySession night = app.Database.StartOrContinueSession(when, HistoryViewModel.ContinueWithin);
        app.Database.AddPlay(night.Id, song, when, "1", 0);
        app.Database.SetSessionVenue(night.Id, "The Barn");

        app.Library.SearchText = "played-here:30";
        AppHarness.Settle(600);
        Assert.Equal([song.Path], app.Library.Results.Select(t => t.Path));

        room.NewVenue("The Grand Hall");
        AppHarness.Settle(600);
        Assert.Empty(app.Library.Results);

        room.SelectedVenue = RoomEqViewModel.NoVenue;   // there's no "here": the filter leaves nothing out
        AppHarness.Settle(600);
        Assert.Equal(all, app.Library.Results.Count);
    }
}
