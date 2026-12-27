using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GZJam.Library;

namespace GZCrate.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(LibraryStatus.Of(GZJamPaths.LibraryDatabase), cdDrives: CdDrives.ForThisComputer())
            {
                KeepsBackups = true,
                FoldersFile = FolderSettings.DefaultFile,
            };
        base.OnFrameworkInitializationCompleted();
    }
}
