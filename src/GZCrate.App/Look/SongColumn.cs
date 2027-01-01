using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace GZCrate.App.Look;

/// <summary>A column of the song table (#550): a tag changed and not saved yet is in the changed color, that tag alone.</summary>
public sealed class SongColumn : DataGridTextColumn
{
    /// <summary>The tag it shows (<see cref="GZJam.Library.SongFields"/>); null for the file's name and folder.</summary>
    public string? Field { get; set; }

    /// <summary>Less important than the title: grayer.</summary>
    public bool IsQuiet { get; set; }

    /// <summary>Numbers, in GZJam's digits.</summary>
    public bool IsFigures { get; set; }

    /// <summary>Changes that wait: in the changed color.</summary>
    public bool IsWaiting { get; set; }

    /// <summary>Against the right edge, so tempos and lengths line up.</summary>
    public bool IsRight { get; set; }

    /// <summary>The song in the player stands out here (#593).</summary>
    public bool MarksHeard { get; set; }

    protected override Control GenerateElement(DataGridCell cell, object dataItem)
    {
        var text = base.GenerateElement(cell, dataItem);
        text.Classes.Set("quiet", IsQuiet);
        text.Classes.Set("figures", IsFigures);
        text.Classes.Set("changed", IsWaiting);
        if (IsRight)
            text.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        if (Field is { } field)
            text.BindClass("changed", new Binding(nameof(SongRow.ChangedFields))
            {
                Converter = new FuncValueConverter<string?, bool>(fields => fields?.Split('|').Contains(field) == true),
            }, null!);
        if (MarksHeard)
            text.BindClass("heard", new Binding(nameof(SongRow.IsHeard)), null!);
        return text;
    }
}
