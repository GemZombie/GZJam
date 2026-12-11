using Avalonia.Controls;

namespace GZCrate.App;

public partial class MainWindow : Window
{
    /// <summary>For the visual designer.</summary>
    public MainWindow() => InitializeComponent();

    internal MainWindow(LibraryStatus status) : this()
    {
        Status = status;
        Headline.Text = status.Headline;
        Detail.Text = status.Detail;
    }

    internal LibraryStatus? Status { get; }
}
