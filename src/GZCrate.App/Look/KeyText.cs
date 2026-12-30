using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace GZCrate.App.Look;

/// <summary>
/// What's written on a key (#550): its words in capitals, as on GZJam's keys. Only how it's drawn:
/// the button's content, and what a screen reader says, stay as written.
/// </summary>
public static class KeyText
{
    public static IDataTemplate Caps { get; } = new FuncDataTemplate(_ => true, (content, _) =>
        content as Control ?? new TextBlock { Text = content?.ToString()?.ToUpperInvariant() }, supportsRecycling: false);
}
