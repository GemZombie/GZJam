using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace GZCrate.App;

/// <summary>A question before something that can't be taken back ("Close without saving?").</summary>
internal static class Confirm
{
    /// <summary>True if the DJ chose <paramref name="yes"/>; false for Cancel or closing the window.</summary>
    public static async Task<bool> ShowAsync(Window owner, string title, string question, string yes)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var yesButton = new Button { Content = yes, Classes = { "accent" } };
        var noButton = new Button { Content = "Cancel", IsDefault = true, IsCancel = true };
        yesButton.Click += (_, _) => dialog.Close(true);
        noButton.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = question, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { noButton, yesButton },
                },
            },
        };
        return await dialog.ShowDialog<bool>(owner);
    }
}
