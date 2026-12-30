using Avalonia.Metadata;

// One XAML namespace for GZJam's controls, wherever they live: the shared ones here, each app's
// own in its project (GZJam.App declares the same URL). Screens write xmlns:c="https://github.com/GemZombie/GZJam".
[assembly: XmlnsDefinition("https://github.com/GemZombie/GZJam", "GZJam.UI.Controls")]
[assembly: XmlnsPrefix("https://github.com/GemZombie/GZJam", "c")]

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("GZCrate.App.Tests")]
