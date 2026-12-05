using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GZJam.App.ViewModels;
using GZJam.App.Views;

namespace GZJam.App.Tests;

/// <summary>Settings › Keys (#135): click an action's key, press a new one, and it's that action's.</summary>
public sealed class KeysSettingsTests
{
    private static readonly RawInputModifiers Command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
    private static readonly string CommandName = OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl";

    private static void Press(AppHarness app, Key key, PhysicalKey physical, RawInputModifiers modifiers)
    {
        app.Window.KeyPress(key, modifiers, physical, null);
        app.Window.KeyRelease(key, modifiers, physical, null);
    }

    /// <summary>Opens Settings › Keys and clicks the key of <paramref name="action"/>.</summary>
    private static KeyRowViewModel Choose(AppHarness app, KeyAction action)
    {
        app.Window.OpenSettings(SettingsSection.Keys);
        AppHarness.Settle();
        var panel = app.Window.FindControl<SettingsPanel>("SettingsPanel")!;
        var button = panel.GetVisualDescendants().OfType<Button>()
            .First(b => b.Classes.Contains("key-choice") && b.DataContext is KeyRowViewModel row && row.Action == action);
        button.Focus();
        button.Command!.Execute(button.CommandParameter);
        return (KeyRowViewModel)button.DataContext!;
    }

    [AvaloniaFact]
    public async Task A_new_key_does_its_action_and_the_action_it_was_taken_from_no_longer_has_it()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        await vm.LoadToDeckAsync(vm.Deck1!, app.ToneTrack("One", 60));
        var keys = vm.Settings.Keys;

        KeyRowViewModel row = Choose(app, new(KeyCommand.FadeOut, 1));
        Assert.Equal("PRESS A KEY…", row.ButtonText);
        Assert.True(app.Window.FindControl<SettingsPanel>("SettingsPanel")!.IsChoosingKey);
        app.Screenshot("settings-keys-choosing");

        Press(app, Key.P, PhysicalKey.P, Command);

        Assert.False(keys.IsChoosing);
        Assert.Equal($"{CommandName}+P", row.ButtonText);
        Assert.Equal($"{CommandName}+P was for Auto-play on or off, which has no key now.", keys.Notice);
        Assert.Equal(["Cmd+P"], app.Settings.Keys["Deck1.FadeOut"]);
        Assert.DoesNotContain("key:", vm.AutoPlay!.SwitchTip);
        Assert.EndsWith($"key: {CommandName}+P", vm.Deck1!.FadeOutTip);
        Assert.True(app.Window.IsSettingsOpen);   // the key went to the page, nothing else
        Assert.False(vm.AutoPlay.IsOn);
        app.Screenshot("settings-keys");

        app.Window.CloseSettings();
        app.Settings.OnAirPause = OnAirPause.Tap;
        vm.Deck1.TogglePlayCommand.Execute(null);
        app.Play(0.1);
        app.Window.FindControl<DataGrid>("TrackGrid")!.Focus();
        Press(app, Key.P, PhysicalKey.P, Command);
        Assert.True(vm.Deck1.Deck.IsFading);
        Assert.False(vm.AutoPlay.IsOn);
    }

    [AvaloniaFact]
    public async Task While_a_key_is_wanted_no_other_key_acts_and_Escape_keeps_the_old_one()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        await vm.LoadToDeckAsync(vm.Deck1!, app.ToneTrack("One", 60));
        var keys = vm.Settings.Keys;

        KeyRowViewModel row = Choose(app, new(KeyCommand.AutoPlay));
        Press(app, Key.C, PhysicalKey.C, Command);   // for editing text
        Assert.True(keys.IsChoosing);
        Assert.Equal($"{CommandName}+C is for editing text: choose another.", keys.Notice);
        Press(app, Key.Space, PhysicalKey.Space, RawInputModifiers.None);   // the lists'
        Assert.True(keys.IsChoosing);
        Assert.Equal("Space is for the lists: add " + CommandName + ", or choose another.", keys.Notice);
        Press(app, Key.LeftShift, PhysicalKey.ShiftLeft, RawInputModifiers.Shift);   // a modifier alone waits for the rest
        Assert.True(keys.IsChoosing);

        Press(app, Key.Escape, PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(keys.IsChoosing);
        Assert.True(app.Window.IsSettingsOpen);   // Escape stopped the choosing, not Settings
        Assert.Equal($"{CommandName}+P", row.ButtonText);
        Assert.Empty(app.Settings.Keys);

        Choose(app, new(KeyCommand.AutoPlay));
        Press(app, Key.D1, PhysicalKey.Digit1, Command);   // Deck 1's play key: taken, not played
        Assert.False(vm.Deck1!.IsPlaying);
        Assert.Equal($"{CommandName}+1", row.ButtonText);
        Assert.Contains("Deck 1 › Play / pause", keys.Notice);

        Choose(app, new(KeyCommand.AutoPlay));
        Press(app, Key.Delete, PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Equal("No key", row.ButtonText);
        Assert.Equal("Auto-play on or off has no key now.", keys.Notice);

        Assert.True(keys.CanReset);
        keys.ResetCommand.Execute(null);
        Assert.Equal($"{CommandName}+P", row.ButtonText);
        Assert.Empty(app.Settings.Keys);
        Assert.False(keys.CanReset);
    }

    [AvaloniaFact]
    public void Decks_3_and_4_are_listed_only_with_four_decks_and_the_menus_show_the_info_key()
    {
        using var app = new AppHarness();
        var keys = app.ViewModel.Settings.Keys;
        Assert.Equal([true, true, false, false, true, true], keys.Groups.Select(g => g.IsShown));
        app.ViewModel.Settings.FourDecks = true;
        Assert.All(keys.Groups, g => Assert.True(g.IsShown));

        var info = app.Window.FindControl<MenuItem>("TrackInfoItem")!;
        Assert.Equal(new KeyGesture(Key.I, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control), info.InputGesture);
        app.ViewModel.Keys.Set(new(KeyCommand.SongInfo), new KeyChord(Key.F2, ChordModifiers.None));
        Assert.Equal(new KeyGesture(Key.F2), info.InputGesture);
    }

    [AvaloniaFact]
    public void A_key_on_its_own_works_in_the_lists_types_in_the_search_box_and_Escape_leaves_the_box()
    {
        using var app = new AppHarness();
        var vm = app.ViewModel;
        vm.AddToQueue([app.ToneTrack("A"), app.ToneTrack("B")]);
        var auto = vm.AutoPlay!;

        KeyRowViewModel row = Choose(app, new(KeyCommand.AutoPlay));
        Press(app, Key.A, PhysicalKey.A, RawInputModifiers.None);
        Assert.Equal("A", row.ButtonText);
        Assert.Contains("Works when you're not typing in a box.", row.Help);
        Assert.Equal(["A"], app.Settings.Keys["AutoPlay"]);
        app.Window.CloseSettings();

        var grid = app.Window.FindControl<DataGrid>("TrackGrid")!;
        grid.Focus();
        Press(app, Key.A, PhysicalKey.A, RawInputModifiers.None);
        Assert.True(auto.IsOn);

        var search = app.Window.FindControl<TextBox>("SearchBox")!;
        search.Focus();
        Press(app, Key.A, PhysicalKey.A, RawInputModifiers.None);   // the box's: it types
        app.Window.KeyTextInput("a");
        Assert.True(auto.IsOn);
        Assert.Equal("a", vm.Library.SearchText);

        Press(app, Key.Escape, PhysicalKey.Escape, RawInputModifiers.None);   // clears the search
        Assert.Equal("", vm.Library.SearchText);
        Assert.True(search.IsKeyboardFocusWithin);
        Press(app, Key.Escape, PhysicalKey.Escape, RawInputModifiers.None);   // then leaves the box
        Assert.True(grid.IsKeyboardFocusWithin);
        Press(app, Key.A, PhysicalKey.A, RawInputModifiers.None);
        Assert.False(auto.IsOn);
    }
}
