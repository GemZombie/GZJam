using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;

namespace GZCrate.App.Tests;

/// <summary>Help › About GZCrate (#614): a window as GZJam's Settings › About, not a line in the status bar.</summary>
public sealed class AboutTests
{
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void About_says_the_version_who_made_it_and_what_its_built_with(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var window = new AboutWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(About.Version, window.FindControl<TextBlock>("VersionText")!.Text);
        Assert.NotEmpty(About.Version);
        Assert.Contains(About.Maker, window.FindControl<TextBlock>("MakerText")!.Text);
        Assert.Contains("BASS", window.FindControl<SelectableTextBlock>("BuiltWithText")!.Text);
        Assert.True(window.FindControl<Button>("NoticesButton")!.IsVisible);
        // Each link says where it goes, in its tooltip
        Assert.Equal(About.GuideUrl, ToolTip.GetTip(window.FindControl<Button>("GuideLink")!));
        Assert.Equal(About.ProjectUrl, ToolTip.GetTip(window.FindControl<Button>("ProjectLink")!));

        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, $"gzcrate-about-{theme}.png"),
            new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.FindControl<Button>("CloseButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.IsVisible);
    }
}
