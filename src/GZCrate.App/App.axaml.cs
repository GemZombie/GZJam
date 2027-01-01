using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GZCrate.App.Look;
using GZJam.Library;

namespace GZCrate.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (TouchSizes.IsOn(GZJamPaths.SettingsFile))
                TouchSizes.Apply(Resources);
            desktop.MainWindow = new MainWindow(LibraryStatus.Of(GZJamPaths.LibraryDatabase), cdDrives: CdDrives.ForThisComputer())
            {
                KeepsBackups = true,
                FoldersFile = FolderSettings.DefaultFile,
                SaveSettingsFile = SaveSettings.DefaultFile,
                ListenSettingsFile = ListenSettings.DefaultFile,
                ColumnsFile = ColumnSettings.DefaultFile,
                KeysFile = NumberKeySettings.DefaultFile,
                MoveSettingsFile = MoveSettings.DefaultFile,
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
