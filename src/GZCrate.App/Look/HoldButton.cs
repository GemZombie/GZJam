using Avalonia.Controls;

namespace GZCrate.App.Look;

/// <summary>A key that goes on doing what it does while it's held, looking as the others do.</summary>
internal sealed class HoldButton : RepeatButton
{
    protected override Type StyleKeyOverride => typeof(Button);
}
