using System.Collections;
using System.Collections.Specialized;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// The song list's rows: one collection for the life of the window, whose songs are swapped when
/// a search or a folder changes what the list shows. The grid reuses its rows when the same
/// collection is reset; handed a new collection, it throws every row away and builds new ones,
/// styles and all. While browsing, that was tens of MB of garbage per second, and the garbage
/// collections it caused stopped the music (#343). Keeping one collection also keeps the column
/// the list is sorted by.
/// </summary>
public sealed class ResultRows : IReadOnlyList<Track>, IList, INotifyCollectionChanged
{
    private static readonly NotifyCollectionChangedEventArgs ResetArgs = new(NotifyCollectionChangedAction.Reset);

    private IReadOnlyList<Track> _tracks = [];

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <summary>Shows <paramref name="tracks"/> in place of what's there.</summary>
    public void Replace(IReadOnlyList<Track> tracks)
    {
        _tracks = tracks;
        _owned = null;
        CollectionChanged?.Invoke(this, ResetArgs);
    }

    /// <summary>
    /// Rows put in at <paramref name="index"/>, the rest staying as they are (a song's versions
    /// unfolded, #9): the grid keeps its place and selection, which a reset would lose. One at a
    /// time, as the grid's collection view expects.
    /// </summary>
    public void Insert(int index, IReadOnlyList<Track> tracks)
    {
        List<Track> list = Owned();
        for (int i = 0; i < tracks.Count; i++)
        {
            list.Insert(index + i, tracks[i]);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, tracks[i], index + i));
        }
    }

    /// <summary><paramref name="count"/> rows taken out from <paramref name="index"/> (a song's versions folded again).</summary>
    public void RemoveAt(int index, int count)
    {
        List<Track> list = Owned();
        for (int i = count - 1; i >= 0; i--)
        {
            Track track = list[index + i];
            list.RemoveAt(index + i);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, track, index + i));
        }
    }

    /// <summary>The rows as a list of this collection's own, copied the first time they change (they may be the search's own list).</summary>
    private List<Track> Owned()
    {
        if (_owned is null)
            _tracks = _owned = [.. _tracks];
        return _owned;
    }

    private List<Track>? _owned;

    public int Count => _tracks.Count;

    public Track this[int index] => _tracks[index];

    public IEnumerator<Track> GetEnumerator() => _tracks.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // Read-only IList: the grid reads by index; only Replace, Insert and RemoveAt change the rows.
    object? IList.this[int index]
    {
        get => _tracks[index];
        set => throw new NotSupportedException();
    }

    bool IList.IsReadOnly => true;
    bool IList.IsFixedSize => true;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;

    int IList.IndexOf(object? value)
    {
        for (int i = 0; i < _tracks.Count; i++)
            if (ReferenceEquals(_tracks[i], value))
                return i;
        return -1;
    }

    bool IList.Contains(object? value) => ((IList)this).IndexOf(value) >= 0;

    void ICollection.CopyTo(Array array, int index)
    {
        for (int i = 0; i < _tracks.Count; i++)
            array.SetValue(_tracks[i], index + i);
    }

    int IList.Add(object? value) => throw new NotSupportedException();
    void IList.Clear() => throw new NotSupportedException();
    void IList.Insert(int index, object? value) => throw new NotSupportedException();
    void IList.Remove(object? value) => throw new NotSupportedException();
    void IList.RemoveAt(int index) => throw new NotSupportedException();
}
