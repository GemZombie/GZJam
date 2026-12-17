using System.Collections;
using Avalonia.Collections;
using Avalonia.Threading;

namespace GZCrate.App;

/// <summary>What the tool windows' previews share (#76): grouping by album, and the reasons files stay.</summary>
internal static class Previews
{
    /// <summary>"Count Basie / The Atomic Mr. Basie": a song's folder and the one it's in, as a preview's groups show it.</summary>
    public static string FolderOf(string path)
    {
        string folder = Path.GetDirectoryName(path) ?? "";
        string name = Path.GetFileName(folder);
        string above = Path.GetFileName(Path.GetDirectoryName(folder) ?? "");
        return above.Length > 0 && name.Length > 0 ? $"{above} / {name}" : name.Length > 0 ? name : folder;
    }

    /// <summary>
    /// The rows for a preview grid: as they are from one folder, and grouped under each folder's
    /// name when they come from several (the whole collection), so every album reads apart.
    /// </summary>
    public static IEnumerable Grouped<T>(IReadOnlyList<T> rows, Func<T, string> path)
    {
        string? first = null;
        bool several = false;
        foreach (var row in rows)
        {
            string folder = Path.GetDirectoryName(path(row)) ?? "";
            first ??= folder;
            if (folder != first)
            {
                several = true;
                break;
            }
        }
        if (!several)
            return rows;
        var view = new DataGridCollectionView(rows);
        view.GroupDescriptions.Add(new DataGridPathGroupDescription("Folder"));
        return view;
    }

    /// <summary>"no title, no artist", or with many kinds of reason "no title, no artist, and 4 more reasons".</summary>
    public static string Reasons(IEnumerable<string> whys)
    {
        var distinct = whys.Distinct().ToList();
        return distinct.Count <= 3 ? string.Join(", ", distinct)
            : $"{string.Join(", ", distinct.Take(2))}, and {distinct.Count - 2} more reasons";
    }
}

/// <summary>
/// A tool window's preview being worked out (#76). An album's worth of songs is done at once;
/// more (a whole collection) in the background, a folder at a time, saying how far it got, so the
/// window answers and Cancel closes it at once. A new choice starts it over.
/// </summary>
internal sealed class PlanWork<TStep>
{
    /// <summary>Songs worked out at once; past this, in the background.</summary>
    public const int AtOnce = 300;

    private CancellationTokenSource? _cancel;

    /// <summary>Done when the plan last asked for is shown (tests wait on it).</summary>
    public Task Ready { get; private set; } = Task.CompletedTask;

    /// <summary>Still working it out: the window's button waits.</summary>
    public bool Busy { get; private set; }

    /// <summary>
    /// Works out <paramref name="plan"/> for <paramref name="songs"/> and hands it to
    /// <paramref name="show"/>, saying how far it got through <paramref name="working"/>.
    /// <paramref name="plan"/> runs off the window's thread for many songs: it must read only the
    /// songs and the choices it was made with, never the window. With <paramref name="byFolder"/>
    /// false (a plan that must see every song at once) it's done in one piece.
    /// </summary>
    public void Start(IReadOnlyList<SongRow> songs, Func<IReadOnlyList<SongRow>, IReadOnlyList<TStep>> plan,
        Action<IReadOnlyList<TStep>> show, Action<string> working, bool byFolder = true)
    {
        Stop();
        if (songs.Count <= AtOnce)
        {
            show(plan(songs));
            Ready = Task.CompletedTask;
            return;
        }
        var cancel = _cancel = new CancellationTokenSource();
        Busy = true;
        working($"Reading {songs.Count:N0} files…");
        Ready = RunAsync();

        async Task RunAsync()
        {
            var steps = await Task.Run(() =>
            {
                var parts = byFolder
                    ? songs.GroupBy(s => s.Folder, StringComparer.Ordinal).Select(g => (IReadOnlyList<SongRow>)g.ToList()).ToList()
                    : [songs];
                var all = new List<TStep>(songs.Count);
                int done = 0;
                long next = 0;
                foreach (var part in parts)
                {
                    if (cancel.IsCancellationRequested)
                        return null;
                    all.AddRange(plan(part));
                    done += part.Count;
                    if (Environment.TickCount64 < next)
                        continue;
                    next = Environment.TickCount64 + 100;
                    int now = done;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!cancel.IsCancellationRequested && now < songs.Count)
                            working($"Reading the files: {now:N0} of {songs.Count:N0}…");
                    });
                }
                return all;
            });
            if (steps is null || cancel.IsCancellationRequested)
                return;
            Busy = false;
            show(steps);
        }
    }

    /// <summary>Stops working out the plan (a new choice, or the window closing).</summary>
    public void Stop()
    {
        _cancel?.Cancel();
        _cancel = null;
        Busy = false;
    }
}
