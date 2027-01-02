using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace GZCrate.App;

/// <summary>Help › About GZCrate (#614): the version, who made it, the guide and GitHub, and what it's built with, as in GZJam's Settings › About.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = About.Version;
        MakerText.Text = $"The companion to GZJam, a simple DJ app for social dance nights: tidy your music collection, rip your CDs and record your records. Made by {About.Maker}.";
        BuiltWithText.Text = About.BuiltWith();
        NoticesButton.IsVisible = File.Exists(About.NoticesPath);
        GuideLink.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(About.GuideUrl));
        ProjectLink.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(About.ProjectUrl));
        // The notices are long: the computer's own text viewer shows them.
        NoticesButton.Click += async (_, _) => await Launcher.LaunchFileInfoAsync(new FileInfo(About.NoticesPath));
        CloseButton.Click += (_, _) => Close();
    }
}
