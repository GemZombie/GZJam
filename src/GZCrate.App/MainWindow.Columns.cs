using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>The song table's columns as the DJ set them (#594), kept from one time to the next.</summary>
internal sealed record ColumnSettings
{
    public IReadOnlyList<string> Hidden { get; init; } = [];

    /// <summary>In the order they were dragged into; none: as they come.</summary>
    public IReadOnlyList<string> Order { get; init; } = [];

    /// <summary>Where the file names are in Files, which has its own place for them; null: near the front.</summary>
    public int? NameInFiles { get; init; }

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-columns.json");
}

/// <summary>Which columns the song table has (#594), and when each song's file arrived, for Added.</summary>
public partial class MainWindow
{
    // The title always, and those that come and go by themselves.
    private static readonly string[] s_fixedColumns = ["", "Order", "Title", "Waits", "♪"];

    private string _columnsFile = "";
    private CancellationTokenSource? _readingAdded;

    /// <summary>Done when the songs listed say when they arrived (tests wait on it).</summary>
    internal Task AddedRead { get; private set; } = Task.CompletedTask;

    /// <summary>Where the columns are kept (tests use their own); set, they're read.</summary>
    internal string ColumnsFile
    {
        get => _columnsFile;
        set
        {
            _columnsFile = value;
            var kept = KeptSettings.Load<ColumnSettings>(value);
            foreach (var column in Choosable)
                column.IsVisible = !kept.Hidden.Contains(NameOf(column));
            // One that's new since goes where it was among the others, near enough.
            var order = kept.Order.Where(name => SongGrid.Columns.Any(c => NameOf(c) == name)).Distinct().ToList();
            for (int i = 0; i < order.Count; i++)
                Column(order[i]).DisplayIndex = i;
            if (kept.NameInFiles is { } at)
                _nameColumn[1] = Math.Clamp(at, 0, SongGrid.Columns.Count - 1);
            ReadAdded();
        }
    }

    private IEnumerable<DataGridColumn> Choosable => SongGrid.Columns.Where(c => !s_fixedColumns.Contains(NameOf(c)));

    private static string NameOf(DataGridColumn column) => column.Header as string ?? "";

    private void SetUpColumns()
    {
        foreach (var column in Choosable)
        {
            var item = new MenuItem
            {
                Header = NameOf(column) switch { "♥" => "Heart", "#" => "Track number", var name => name },
                ToggleType = MenuItemToggleType.CheckBox, StaysOpenOnClick = true, IsChecked = true, Tag = column,
            };
            item.Click += (_, _) => ShowColumn(column, item.IsChecked);
            ColumnsMenu.Items.Add(item);
        }
        SongGrid.ColumnReordered += (_, _) => KeepColumns();
        ColumnsMenu.SubmenuOpened += (_, _) =>
        {
            foreach (var item in ColumnsMenu.Items.OfType<MenuItem>())
                item.IsChecked = ((DataGridColumn)item.Tag!).IsVisible;
        };
    }

    internal void ShowColumn(DataGridColumn column, bool show)
    {
        column.IsVisible = show;
        KeepColumns();
        ReadAdded();
    }

    /// <summary>Keeps them as they are: a column was dragged, or turned on or off.</summary>
    internal void KeepColumns()
    {
        if (_columnsFile.Length == 0)
            return;
        // As in Library: in Files the file names are somewhere else.
        var order = SongGrid.Columns.OrderBy(c => c.DisplayIndex).Select(NameOf).ToList();
        if (_files)
        {
            order.Remove("File name");
            order.Insert(Math.Clamp(_nameColumn[0], 0, order.Count), "File name");
        }
        KeptSettings.Save(new ColumnSettings
        {
            Hidden = Choosable.Where(c => !c.IsVisible).Select(NameOf).ToList(),
            Order = order,
            NameInFiles = _files ? Column("File name").DisplayIndex : _nameColumn[1],
        }, _columnsFile);
    }

    /// <summary>Reads when the songs listed arrived on their drive, in the background, if that's shown and not read yet.</summary>
    private void ReadAdded()
    {
        _readingAdded?.Cancel();
        if (!Column("Added").IsVisible)
            return;
        var rows = _listed.Concat(Songs).Where(r => r.AddedUtc is null).Distinct().ToList();
        if (rows.Count > 0)
            AddedRead = ReadAddedAsync(rows, (_readingAdded = new CancellationTokenSource()).Token);
    }

    private async Task ReadAddedAsync(List<SongRow> rows, CancellationToken stop)
    {
        foreach (var some in rows.Chunk(200))
        {
            var paths = some.Select(r => r.Path).ToList();
            var arrived = await Task.Run(() => paths.Select(Arrived).ToList());
            if (stop.IsCancellationRequested)
                return;
            foreach (var (row, at) in some.Zip(arrived))
                row.AddedUtc = at;
        }
        // Sorted by it before it was known: in order now.
        if (_songs is not { } songs || !songs.SortDescriptions.Any(s => s.PropertyPath == nameof(SongRow.AddedUtc)))
            return;
        var chosen = _selected.Select(r => r.Path).ToHashSet(StringComparer.Ordinal);
        _choosingSongs = true;
        songs.Refresh();
        _choosingSongs = false;
        SelectSongs(chosen);
    }

    private static DateTime? Arrived(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true } file ? FileSources.ArrivedUtc(file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
