using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.App.ViewModels;
using GZJam.App.Views;
using GZJam.Library;

namespace GZJam.App.Tests;

/// <summary>
/// One deck (#462): the song the room hears, with what's next atop the queue, for DJs who play
/// from a list. Two players underneath, so the next song is ready and auto-play's gap works as with two.
/// </summary>
public sealed class SingleDeckTests
{
    private static AppHarness OneDeck(double gap = 0.3)
    {
        var app = new AppHarness();
        app.Settings.GapSeconds = gap;
        Assert.True(app.ViewModel.SetDeckCount(1));
        AppHarness.Settle(100);
        return app;
    }

    private static T Find<T>(AppHarness app, string name) where T : Control => app.Window.FindControl<T>(name)!;

    private static void PlayUntil(AppHarness app, Func<bool> condition, double timeoutSeconds = 10)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed.TotalSeconds > timeoutSeconds)
                throw new TimeoutException("It didn't get there in time.");
            app.Play(0.033);
            Thread.Sleep(15);
        }
    }

    [AvaloniaFact]
    public void One_deck_shows_one_player_with_the_mixer_beside_it_and_the_next_song_atop_the_queue()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;

        Assert.True(vm.SingleDeck);
        Assert.Equal(1, app.Settings.DeckCount);   // remembered
        Assert.Equal(2, vm.ActiveDecks.Count);     // two players underneath
        Assert.True(Find<DeckView>(app, "Deck1View").IsEffectivelyVisible);
        Assert.False(Find<DeckView>(app, "Deck2View").IsEffectivelyVisible);
        Assert.True(Find<DeckView>(app, "Deck1View").IsSingle);
        Assert.False(Find<Control>(app, "Crossfader").IsVisible);
        Assert.Same(vm.Deck2, vm.AirLine!.Waiting);

        // The deck across to the mixer, both one height, compact too: no box for what's next.
        DeckView deck = Find<DeckView>(app, "Deck1View");
        Control mixer = Find<Control>(app, "MixerPanel");
        double deckRight = deck.TranslatePoint(new Point(deck.Bounds.Width, 0), app.Window)!.Value.X;
        double mixerX = mixer.TranslatePoint(default, app.Window)!.Value.X;
        Assert.InRange(mixerX - deckRight, 0, 20);
        Assert.Null(app.Window.FindControl<Border>("NextStrip"));
        vm.DeckSize = DeckSize.Compact;
        AppHarness.Settle(100);
        Assert.Equal(DeckView.CompactHeight, deck.Bounds.Height, 1);
        vm.DeckSize = DeckSize.Full;
        AppHarness.Settle(100);

        // Nothing on the other player: no NEXT row, the queue's first song is next. Once one's
        // on it, it's atop the queue, with its 🎧 and EQ and no play key.
        Border next = Find<Border>(app, "QueueNext");
        Assert.False(next.IsEffectivelyVisible);
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, app.ToneTrack("Up next", 20)));
        AppHarness.Settle(100);
        Assert.True(next.IsEffectivelyVisible);
        Assert.Same(vm.Deck2, next.DataContext);
        Assert.Equal("Up next", Find<TextBlock>(app, "QueueNextTitle").Text);
        Assert.True(Find<Control>(app, "QueueNextPreviewButton").IsEffectivelyVisible);
        Assert.True(Find<Control>(app, "QueueNextEqButton").IsEffectivelyVisible);
        Assert.DoesNotContain(next.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("play"));
        Assert.True(next.TranslatePoint(default, app.Window)!.Value.Y
            < Find<Control>(app, "QueueList").TranslatePoint(default, app.Window)!.Value.Y);

        // No CUE, headphones key, Eject or tempo fader on the deck; ⏭ instead.
        Assert.True(Find<Control>(deck, "NextSongButton").IsEffectivelyVisible);
        Assert.False(Find<Control>(deck, "CueButton").IsEffectivelyVisible);
        Assert.False(Find<Control>(deck, "PreviewButton").IsEffectivelyVisible);
        Assert.False(Find<Control>(deck, "TempoFader").IsEffectivelyVisible);
        Assert.False(Find<Control>(deck, "DeckName").IsEffectivelyVisible);
        Assert.False(Find<Control>(deck, "DeckMeter").IsEffectivelyVisible);   // MAIN's meter says it all

        // Hidden decks have their own rows atop the queue, the next among them.
        vm.DeckSize = DeckSize.Hidden;
        AppHarness.Settle(100);
        Assert.False(next.IsEffectivelyVisible);
        Assert.True(Find<Control>(app, "QueueDecks").IsEffectivelyVisible);
        vm.DeckSize = DeckSize.Full;
        AppHarness.Settle(100);

        vm.SetDeckCount(2);
        AppHarness.Settle(100);
        Assert.False(vm.SingleDeck);
        Assert.True(Find<DeckView>(app, "Deck2View").IsEffectivelyVisible);
        Assert.True(Find<Control>(app, "Crossfader").IsVisible);
        Assert.False(next.IsEffectivelyVisible);
        Assert.True(Find<Control>(deck, "CueButton").IsEffectivelyVisible);
        Assert.True(Find<Control>(deck, "DeckMeter").IsEffectivelyVisible);
        Assert.False(Find<Control>(deck, "NextSongButton").IsEffectivelyVisible);
        Assert.Null(vm.AirLine.Waiting);
    }

    private static T Find<T>(Control parent, string name) where T : Control =>
        parent.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    [AvaloniaFact]
    public void Playing_the_next_song_puts_it_in_the_room_and_it_takes_the_deck()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        Track first = app.ToneTrack("First", 1), second = app.ToneTrack("Second", 20);
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, first));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, second));

        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        Assert.True(vm.Deck1.IsOnAir);

        // While a song is playing to the room, the next one can't start over it.
        vm.Deck2!.TogglePlayCommand.Execute(null);
        app.Play(0.05);
        Assert.False(vm.Deck2.IsPlaying);
        Assert.NotNull(vm.Deck2.Hint);

        // Once it's over, with auto-play off, the next song takes the deck, ready (#472), and play
        // plays it to the room. With nothing queued, the song that ended makes way.
        PlayUntil(app, () => !vm.Deck1.IsPlaying);
        AppHarness.Settle(50);
        Assert.Same(vm.Deck2, vm.AirLine!.Now);
        Assert.True(vm.Deck2.IsReady);
        Assert.False(vm.Deck1.HasTrack);
        Assert.True(Find<DeckView>(app, "Deck2View").IsEffectivelyVisible);
        vm.Deck2.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        Assert.True(vm.Deck2.IsOnAir);
        AppHarness.Settle(50);
        Assert.Same(vm.Deck2, vm.AirLine.Now);
        Assert.Same(vm.Deck1, vm.AirLine.Waiting);
        Assert.True(Find<DeckView>(app, "Deck2View").IsEffectivelyVisible);
        Assert.False(Find<DeckView>(app, "Deck1View").IsEffectivelyVisible);
        Assert.Equal("NOW PLAYING", vm.Deck2.RowName);
        Assert.Equal("NEXT", vm.Deck1.RowName);
    }

    /// <summary>
    /// Auto-play off (#472): when the song ends, the next takes the deck ready to play, the song
    /// that ended goes to tonight's played songs and the queue's next becomes NEXT.
    /// </summary>
    [AvaloniaFact]
    public void With_auto_play_off_the_next_song_takes_the_deck_when_one_ends_and_play_starts_it()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        Track first = app.ToneTrack("First", 1), second = app.ToneTrack("Second", 20), third = app.ToneTrack("Third", 20);
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, first));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, second));
        vm.Queue.Add([third]);
        Assert.False(vm.AutoPlay!.IsOn);
        vm.Deck1!.TogglePlayCommand.Execute(null);

        PlayUntil(app, () => !vm.Deck1.IsPlaying && vm.AirLine!.Now == vm.Deck2);
        app.Play(0.3);   // nothing starts by itself
        AppHarness.Settle(50);
        Assert.False(vm.Deck2!.IsPlaying);
        Assert.Same(vm.Deck2, vm.AirLine!.Now);
        Assert.Equal("Second", Find<TextBlock>(app, "QueueNowTitle").Text);
        Assert.Equal(third, vm.Deck1.Track);
        Assert.Same(vm.Deck1, vm.AirLine.NextInQueue);
        Assert.Empty(vm.Queue.Items);

        vm.Deck2.TogglePlayCommand.Execute(null);   // play on the deck: the next song
        app.Play(0.1);
        Assert.True(vm.Deck2.IsOnAir);
        Assert.False(vm.Deck1.IsPlaying);
    }

    /// <summary>
    /// Auto-play's Wait after each song, with one deck (#472): the next song waits on screen, so
    /// play on the deck starts it, and auto-play carries on from there.
    /// </summary>
    [AvaloniaFact]
    public void Waiting_after_each_song_puts_the_next_on_screen_for_play()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        var tracks = Enumerable.Range(1, 3).Select(i => app.ToneTrack($"Song {i}", 1)).ToList();
        vm.Queue.Add(tracks);
        vm.AutoPlay!.WaitAfterEach = true;
        vm.AutoPlay.IsOn = true;
        app.Play(0.1);
        Assert.Same(vm.Deck1, vm.AirLine!.Now);

        PlayUntil(app, () => !vm.Deck1!.IsPlaying && vm.AirLine.Now == vm.Deck2);
        app.Play(0.3);
        Assert.False(vm.Deck2!.IsPlaying);
        Assert.Equal(tracks[1], vm.Deck2.Track);
        Assert.Equal("The next song is ready: press play", vm.AutoPlay.Status);

        vm.Deck2.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        Assert.True(vm.Deck2.IsOnAir);
        Assert.True(vm.AutoPlay.IsOn);
    }

    /// <summary>One deck names no decks (#473): auto-play's line says what it does in songs.</summary>
    [AvaloniaFact]
    public void Auto_plays_line_names_no_decks()
    {
        using var app = OneDeck(gap: 2);
        var vm = app.ViewModel;
        vm.Queue.Add(Enumerable.Range(1, 3).Select(i => app.ToneTrack($"Song {i}", 1)).ToList());
        vm.AutoPlay!.IsOn = true;
        app.Play(0.1);
        Assert.True(vm.Deck2!.IsReady);
        Assert.Equal("", vm.AutoPlay.Status);   // NEXT atop the queue says it

        PlayUntil(app, () => vm.Deck2.IsStarting);
        Assert.StartsWith("Next song in ", vm.AutoPlay.Status);
        Assert.DoesNotContain("Deck", vm.AutoPlay.Status);

        // Two decks say which, as before.
        vm.AutoPlay.IsOn = false;
        PlayUntil(app, () => !vm.Deck1!.IsPlaying);
        vm.SetDeckCount(2);
        vm.AutoPlay.IsOn = true;
        app.Play(0.1);
        Assert.StartsWith("Next: Deck ", vm.AutoPlay.Status);
    }

    /// <summary>
    /// The song on the deck is in the list too (#470), as NOW PLAYING between tonight's played
    /// songs and NEXT; not with two decks, nor with the decks hidden (they have their own rows).
    /// </summary>
    [AvaloniaFact]
    public void The_song_playing_is_in_the_list_as_now_playing()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        Border now = Find<Border>(app, "QueueNow");
        Assert.False(now.IsEffectivelyVisible);   // nothing on the deck

        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, app.ToneTrack("Playing", 20)));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, app.ToneTrack("Up next", 20)));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        AppHarness.Settle(50);
        Assert.True(now.IsEffectivelyVisible);
        Assert.Same(vm.Deck1, now.DataContext);
        Assert.Equal("NOW PLAYING", Find<TextBlock>(app, "QueueNowName").Text);
        Assert.Equal("Playing", Find<TextBlock>(app, "QueueNowTitle").Text);
        Assert.Equal("ON AIR", Find<TextBlock>(app, "QueueNowStatus").Text);
        Assert.Equal(vm.Deck1.TimeLeftText, Find<TextBlock>(app, "QueueNowTimeLeft").Text);
        double y(string name) => Find<Control>(app, name).TranslatePoint(default, app.Window)!.Value.Y;
        Assert.True(y("QueueNow") < y("QueueNext"));
        Assert.True(y("QueueNext") < y("QueueList"));

        vm.DeckSize = DeckSize.Hidden;
        AppHarness.Settle(100);
        Assert.False(now.IsEffectivelyVisible);
        vm.DeckSize = DeckSize.Full;
        AppHarness.Settle(100);
        Assert.True(now.IsEffectivelyVisible);

        vm.Deck1.TogglePlayCommand.Execute(null);   // pause (one tap twice, by default)
        vm.Deck1.TogglePlayCommand.Execute(null);
        app.Play(0.05);
        vm.SetDeckCount(2);
        AppHarness.Settle(100);
        Assert.False(now.IsEffectivelyVisible);
    }

    /// <summary>
    /// A song dropped on NEXT with auto-play off goes in ahead: the song that was next moves down
    /// to the top of the queue, not lost (#468).
    /// </summary>
    [AvaloniaFact]
    public void A_song_dropped_on_next_with_auto_play_off_moves_the_next_down()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        Track playing = app.ToneTrack("Playing", 20), next = app.ToneTrack("Next", 20), later = app.ToneTrack("Later", 20),
            dropped = app.ToneTrack("Dropped", 20);
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, playing));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, next));
        vm.Queue.Add([later]);
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        Assert.False(vm.AutoPlay!.IsOn);

        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, dropped));
        app.Play(0.05);
        Assert.Equal(dropped, vm.Deck2!.Track);
        Assert.Equal([next, later], vm.Queue.Items.Select(i => i.Track));
    }

    [AvaloniaFact]
    public void Next_song_while_one_plays_fades_it_out_and_starts_the_next_after_the_gap_with_auto_play_off()
    {
        using var app = OneDeck(gap: 0.5);
        var vm = app.ViewModel;
        app.Settings.FadeOutSeconds = 0.3;
        Track first = app.ToneTrack("First", 20), second = app.ToneTrack("Second", 20);
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, first));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, second));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        Assert.False(vm.AutoPlay!.IsOn);

        vm.Deck1.PlayNextCommand.Execute(null);
        PlayUntil(app, () => !vm.Deck1.IsPlaying);
        Assert.Same(vm.Deck1, vm.AirLine!.Now);              // the song that faded stays on screen
        PlayUntil(app, () => vm.Deck2!.IsStarting);
        Assert.StartsWith("STARTS IN", vm.Deck2!.Status);   // counting down the gap
        PlayUntil(app, () => vm.Deck2.IsOnAir);
        app.Play(0.05);
        Assert.Same(vm.Deck2, vm.AirLine.Now);
        Assert.False(vm.Deck1.HasTrack);                     // had its turn: not shown as next
    }

    [AvaloniaFact]
    public void Next_song_with_the_song_paused_starts_the_next_at_once_and_the_queue_gives_the_one_after()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        Track first = app.ToneTrack("First", 20), second = app.ToneTrack("Second", 20), third = app.ToneTrack("Third", 20);
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, first));
        vm.Queue.Add([second, third]);
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.2);
        vm.Deck1.TogglePlayCommand.Execute(null);   // paused
        app.Play(0.05);
        AppHarness.Settle(50);
        Assert.Null(vm.AirLine!.NextInQueue);   // nothing read ahead: the queue's first is next

        // Nothing on the other player: ⏭ takes the top of the queue, and the paused song makes way
        // for the one after it.
        vm.Deck1.PlayNextCommand.Execute(null);
        app.Play(0.1);
        Assert.True(vm.Deck2!.IsOnAir);
        Assert.Equal(second, vm.Deck2.Track);
        AppHarness.Settle(50);
        Assert.Same(vm.Deck2, vm.AirLine.Now);
        Assert.Equal(third, vm.Deck1.Track);
        Assert.Same(vm.Deck1, vm.AirLine.Waiting);
        Assert.Same(vm.Deck1, vm.AirLine.NextInQueue);
        Assert.Equal("Third", Find<TextBlock>(app, "QueueNextTitle").Text);
        Assert.Empty(vm.Queue.Items);
    }

    [AvaloniaFact]
    public void Next_song_with_nothing_next_says_so()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, app.ToneTrack("Only", 20)));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        vm.Deck1.PlayNextCommand.Execute(null);
        app.Play(0.1);
        Assert.True(vm.Deck1.IsPlaying);
        Assert.StartsWith("Nothing's next", vm.Deck1.Hint);
    }

    [AvaloniaFact]
    public void Through_auto_plays_gap_the_song_that_ended_stays_on_screen_counting_down_to_the_next()
    {
        using var app = OneDeck(gap: 1);
        var vm = app.ViewModel;
        var tracks = Enumerable.Range(1, 3).Select(i => app.ToneTrack($"Song {i}", 1)).ToList();
        vm.Queue.Add(tracks);
        vm.AutoPlay!.IsOn = true;
        app.Play(0.1);
        Assert.Same(vm.Deck1, vm.AirLine!.Now);
        Assert.Equal(tracks[1], vm.AirLine.Waiting?.Track);   // read ahead onto the other player

        PlayUntil(app, () => vm.Deck2!.IsStarting);
        PlayUntil(app, () => vm.Mixer!.Crossfader > 0.6);   // the crossfader is across, out of sight
        Assert.Same(vm.Deck1, vm.AirLine.Now);
        Assert.StartsWith("STARTS IN", vm.Deck2!.Status);

        // The deck says the song ended and counts down large, a bar along its top draining.
        AppHarness.Settle(20);
        DeckView deck = Find<DeckView>(app, "Deck1View");
        Assert.Equal("ENDED", vm.Deck1!.Status);
        Assert.True(vm.Deck1.ShowsStatus);
        Assert.True(vm.Deck1.IsCountingDown);
        Assert.Equal("1", vm.Deck1.NextStartsInText);
        Assert.InRange(vm.Deck1.GapLeft, 0.01, 0.6);
        Assert.True(Find<Control>(deck, "Countdown").IsEffectivelyVisible);
        Assert.True(Find<Control>(deck, "GapBar").IsEffectivelyVisible);
        Assert.False(vm.Deck2.IsCountingDown);               // only the deck on screen
        Assert.Equal(vm.Deck2.Status, Find<TextBlock>(app, "QueueNextStatus").Text);

        PlayUntil(app, () => vm.Deck2.IsOnAir);
        app.Play(0.05);
        AppHarness.Settle(20);
        Assert.Same(vm.Deck2, vm.AirLine.Now);
        Assert.False(vm.Deck1.IsCountingDown);
        Assert.False(vm.Deck2.IsCountingDown);
        Assert.Equal("ON AIR", vm.Deck2.Status);
        Assert.False(Find<Control>(Find<DeckView>(app, "Deck2View"), "Countdown").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Hidden_the_line_counts_down_through_the_gap()
    {
        using var app = OneDeck(gap: 2);
        var vm = app.ViewModel;
        vm.Queue.Add(Enumerable.Range(1, 3).Select(i => app.ToneTrack($"Song {i}", 1)).ToList());
        vm.QueuePanelOpen = false;   // the line under the top bar, not rows atop the queue
        vm.DeckSize = DeckSize.Hidden;
        vm.AutoPlay!.IsOn = true;
        PlayUntil(app, () => vm.Deck2!.IsStarting);
        app.Play(0.05);
        Assert.StartsWith("STARTS IN", vm.AirLine!.NextFrom);
        PlayUntil(app, () => vm.Deck2!.IsOnAir);
        app.Play(0.05);
        Assert.Equal("NEXT", vm.AirLine.NextFrom);
    }

    [AvaloniaFact]
    public void A_song_dropped_on_the_next_row_loads_the_waiting_player()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        Track playing = app.ToneTrack("Playing"), next = app.ToneTrack("Next");
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, playing));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.1);

        Assert.Same(vm.Deck2, vm.AirLine!.Waiting);
        Assert.True(vm.CanLoad(vm.Deck2!));
        Assert.False(vm.CanLoad(vm.Deck1));   // the one playing is protected, as on a deck
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, next));
        app.Play(0.05);
        AppHarness.Settle(50);
        Assert.Same(vm.Deck2, Find<Border>(app, "QueueNext").DataContext);
        Assert.Equal("Next", Find<TextBlock>(app, "QueueNextTitle").Text);
    }

    [AvaloniaFact]
    public void Tonights_played_songs_sit_above_the_queue_folded_to_the_last_few()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        var played = Enumerable.Range(1, 5).Select(i => app.ToneTrack($"Played {i}", 5)).ToList();
        for (int i = 0; i < played.Count; i++)
            vm.History.Record(played[i], DateTime.UtcNow.AddMinutes(i - 10), "1", 0, TimeSpan.FromMinutes(3));
        app.Play(0.05);
        AppHarness.Settle(50);

        // The last three, oldest first, so the latest is next to NEXT; all five on asking.
        Assert.True(Find<Control>(app, "PlayedPanel").IsEffectivelyVisible);
        Assert.Equal(["Played 3", "Played 4", "Played 5"], vm.AirLine!.Played.Select(p => p.Title));
        Assert.Equal("PLAYED TONIGHT · 5", Find<TextBlock>(app, "PlayedHeader").Text);
        Button toggle = Find<Button>(app, "PlayedToggle");
        Assert.True(toggle.IsEffectivelyVisible);
        Assert.Equal("Show all 5", toggle.Content);
        toggle.Command!.Execute(null);
        AppHarness.Settle(50);
        Assert.Equal(5, Find<ListBox>(app, "PlayedList").ItemCount);
        Assert.Equal("Show fewer", toggle.Content);
        toggle.Command.Execute(null);
        AppHarness.Settle(50);
        Assert.Equal(3, vm.AirLine.Played.Count);

        // Above the queue (and NEXT), below the column names.
        double playedY = Find<Control>(app, "PlayedPanel").TranslatePoint(default, app.Window)!.Value.Y;
        Assert.True(playedY < Find<Control>(app, "QueueArea").TranslatePoint(default, app.Window)!.Value.Y);

        // The song on the deck, recorded once the room has heard 30 seconds: not played yet, as
        // far as the list goes, till another takes its place.
        Track playing = app.ToneTrack("Playing", 20);
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, playing));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        vm.History.Record(playing, DateTime.UtcNow, "1", 0, TimeSpan.FromSeconds(20));
        app.Play(0.05);
        Assert.Equal(5, vm.AirLine.PlayedCount);
        Assert.DoesNotContain(vm.AirLine.Played, p => p.Title == "Playing");
        vm.Deck1.TogglePlayCommand.Execute(null);   // paused: still on the deck
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, app.ToneTrack("Next", 20)));
        vm.Deck1.PlayNextCommand.Execute(null);
        app.Play(0.1);
        AppHarness.Settle(50);
        Assert.Same(vm.Deck2, vm.AirLine.Now);
        Assert.Equal(6, vm.AirLine.PlayedCount);
        Assert.Equal("Playing", vm.AirLine.Played[^1].Title);

        // With two decks, History has them; nothing above the queue.
        vm.SetDeckCount(2);
        app.Play(0.05);
        AppHarness.Settle(50);
        Assert.False(Find<Control>(app, "PlayedPanel").IsEffectivelyVisible);
        Assert.Empty(vm.AirLine.Played);
    }

    [AvaloniaFact]
    public void The_first_run_asks_one_deck_or_two_beside_adding_music()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        foreach (var root in app.Database.GetRoots())
            vm.Library.RemoveRoot(root.Id);
        AppHarness.Settle(100);
        Assert.True(vm.Library.HasNoRoots);   // as on the first day

        Control choice = Find<Control>(app, "FirstRunDecks");
        Button one = Find<Button>(app, "ChooseOneDeck"), two = Find<Button>(app, "ChooseTwoDecks");
        Assert.True(choice.IsEffectivelyVisible);
        Assert.Contains("on", two.Classes);   // two to start with
        Assert.DoesNotContain("on", one.Classes);
        app.Screenshot("first-run-decks");

        one.Command!.Execute(one.CommandParameter);
        AppHarness.Settle(50);
        Assert.True(vm.SingleDeck);
        Assert.Equal(1, app.Settings.DeckCount);
        Assert.Contains("on", one.Classes);
        Assert.DoesNotContain("on", two.Classes);
        two.Command!.Execute(two.CommandParameter);
        AppHarness.Settle(50);
        Assert.False(vm.SingleDeck);
        Assert.Equal(2, app.Settings.DeckCount);
    }

    [AvaloniaFact]
    public void Going_to_one_deck_turns_cue_off_and_the_setting_offers_one_two_and_four()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        vm.Deck2!.IsCueOn = true;
        Assert.Equal([1, 2, 4], vm.Settings.DeckCountChoices.Select(c => c.Value));
        Assert.Equal(2, vm.Settings.DeckCountChoice.Value);

        vm.Settings.DeckCountChoice = vm.Settings.DeckCountChoices[0];
        AppHarness.Settle(50);

        Assert.True(vm.SingleDeck);
        Assert.False(vm.Deck2.IsCueOn);
        Assert.Equal(1, vm.Settings.DeckCountChoice.Value);
        Assert.False(vm.Settings.FourDecks);
    }

    [AvaloniaFact]
    public void Screenshot_one_deck()
    {
        using var app = OneDeck();
        var vm = app.ViewModel;
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck1!, app.ToneTrack("I Found My Yellow Basket", 160)));
        AppHarness.Await(vm.LoadToDeckAsync(vm.Deck2!, app.ToneTrack("Tain't What You Do", 187)));
        vm.Queue.Add(new[] { ("One O'Clock Jump", 188), ("Jumpin' at the Woodside", 190), ("Swingin' the Blues", 250), ("Every Tub", 260) }
            .Select(s => { Track t = app.ToneTrack(s.Item1, 5); t.Duration = TimeSpan.FromSeconds(s.Item2); return t; }));
        var played = new[] { ("Moten Swing", 192), ("Lester Leaps In", 191), ("Shiny Stockings", 206), ("Corner Pocket", 238), ("Topsy", 254) };
        for (int i = 0; i < played.Length; i++)
            vm.History.Record(app.ToneTrack(played[i].Item1, 5), DateTime.UtcNow.AddMinutes(4 * (i - played.Length)), "1", 0,
                TimeSpan.FromSeconds(played[i].Item2));
        vm.Deck1!.TogglePlayCommand.Execute(null);
        app.Play(0.5);
        app.Screenshot("single-deck");
        vm.DeckSize = DeckSize.Compact;
        app.Screenshot("single-deck-compact");
        vm.DeckSize = DeckSize.Hidden;
        app.Screenshot("single-deck-hidden");
    }

    [AvaloniaFact]
    public void Screenshot_one_deck_through_the_gap()
    {
        using var app = OneDeck(gap: 6);
        var vm = app.ViewModel;
        vm.Queue.Add(new[] { "Moten Swing", "Tain't What You Do", "One O'Clock Jump" }.Select(t => app.ToneTrack(t, 1)).ToList());
        vm.AutoPlay!.IsOn = true;
        PlayUntil(app, () => vm.Deck2!.IsStarting);
        PlayUntil(app, () => vm.Deck2!.StartsIn < 3.5);
        app.Screenshot("single-deck-gap");
        vm.DeckSize = DeckSize.Compact;
        app.Screenshot("single-deck-gap-compact");
    }
}
