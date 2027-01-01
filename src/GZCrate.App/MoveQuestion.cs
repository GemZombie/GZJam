using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GZCrate.App;

/// <summary>What a move will do, asked before it (#564).</summary>
/// <param name="Warning">What the DJ may not expect; it's always asked then. Empty: nothing.</param>
/// <param name="CanSkip">Such a move can go without asking another time.</param>
internal sealed record MoveQuestion(string Title, string Detail, string Warning, bool CanSkip);

internal readonly record struct MoveAnswer(bool Yes, bool DontAsk);

/// <summary>Whether to ask before a move inside the music folders, kept from one run to the next.</summary>
internal sealed record MoveSettings
{
    public bool Ask { get; init; } = true;

    public static string DefaultFile => Path.Combine(GZJam.Library.GZJamPaths.SettingsDirectory, "gzcrate-move.json");
}

/// <summary>The small windows of moving things about: the question before a move, and a folder's name.</summary>
internal static class MoveDialogs
{
    public static Window Question(MoveQuestion question, string does = "Move")
    {
        var dialog = Small(does);
        var skip = new CheckBox { Content = "Don't ask again inside my music", IsVisible = question.CanSkip };
        var (yes, no) = (Yes(does), No());
        yes.Click += (_, _) => dialog.Close(new MoveAnswer(true, skip.IsChecked == true));
        no.Click += (_, _) => dialog.Close(default(MoveAnswer));
        var warning = new TextBlock { Text = question.Warning, TextWrapping = TextWrapping.Wrap, IsVisible = question.Warning.Length > 0, Classes = { "changed" } };
        dialog.Content = Stack(
            new TextBlock { Text = question.Title, TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = question.Detail, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } },
            warning, skip, Keys(no, yes));
        dialog.Opened += (_, _) => yes.Focus();
        return dialog;
    }

    /// <summary>Asks for a folder's name; closes with it, tidied to what every system allows, or null.</summary>
    /// <param name="whyNot">Why a name can't be; null: it can.</param>
    public static Window Name(string title, string name, string yes, Func<string, string?> whyNot)
    {
        var dialog = Small(title);
        var box = new TextBox { Text = name, Name = "NameBox" };
        var why = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "muted" }, MinHeight = 18 };
        var (ok, no) = (Yes(yes), No());
        void Show()
        {
            string wanted = FileNamePattern.Name(box.Text ?? "");
            string? problem = wanted.Length == 0 ? "" : whyNot(wanted);
            ok.IsEnabled = problem is null && wanted != name;
            why.Text = problem ?? (wanted != (box.Text ?? "").Trim() ? $"It'll be “{wanted}”: a folder's name can't have some of these characters." : "");
        }
        box.TextChanged += (_, _) => Show();
        ok.Click += (_, _) => dialog.Close(FileNamePattern.Name(box.Text ?? ""));
        no.Click += (_, _) => dialog.Close(null);
        dialog.Content = Stack(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, box, why, Keys(no, ok));
        Show();
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return dialog;
    }

    /// <summary>Asks for a name of any kind (#594), a label's or a playlist's; closes with it, or null.</summary>
    public static Window Words(string title, string detail, string name, string yes)
    {
        var dialog = Small(title);
        var box = new TextBox { Text = name, Name = "NameBox" };
        var (ok, no) = (Yes(yes), No());
        void Show() => ok.IsEnabled = !string.IsNullOrWhiteSpace(box.Text) && box.Text.Trim() != name;
        box.TextChanged += (_, _) => Show();
        ok.Click += (_, _) => dialog.Close(box.Text!.Trim());
        no.Click += (_, _) => dialog.Close(null);
        dialog.Content = Stack(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } }, box, Keys(no, ok));
        Show();
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return dialog;
    }

    private static Window Small(string title) => new()
    {
        Title = title,
        Width = 440,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
    };

    private static Button Yes(string text) => new() { Content = text, Classes = { "accent" }, IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };

    private static Button No() => new() { Content = "Cancel", IsCancel = true };

    private static StackPanel Keys(Button no, Button yes) =>
        new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { no, yes } };

    private static StackPanel Stack(params Control[] parts)
    {
        var stack = new StackPanel { Margin = new Thickness(18), Spacing = 10 };
        stack.Children.AddRange(parts);
        return stack;
    }
}
