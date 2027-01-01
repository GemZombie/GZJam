using System.Globalization;
using Avalonia.Controls;
using GZJam.Library;
using Path = System.IO.Path;

namespace GZCrate.App;

/// <summary>
/// Versions of one song (#597): GZJam shows them as one row, and plays one of them first. Here each
/// can be heard, and the DJ says which is first, which isn't a version, and which are that GZJam missed.
/// </summary>
public partial class MainWindow
{
    private void FillVersions(ItemCollection into, List<SongRow> songs)
    {
        into.Clear();
        var one = songs is [var only] ? only : null;
        var versions = one?.Track is { VersionKey: { } key, VersionCount: > 1 } ? Read(l => l.VersionsOf(key), []) : [];
        if (versions.Count > 1)
        {
            into.Add(new MenuItem { Header = $"{versions.Count} versions. Choose one to hear it:", IsEnabled = false });
            foreach (var version in versions)
            {
                var hear = new MenuItem { Header = new TextBlock { Text = Describe(version, versions[0]) + (version == versions[0] ? "   (plays first)" : "") }, IsEnabled = WhyNotListen() is null };
                if (version.Path == _heard)
                    hear.Icon = new Avalonia.Controls.Shapes.Path { Classes = { "hearing" } };
                hear.Click += (_, _) =>
                {
                    if (RowAt(version.Path) is { } row)
                        Listening = ListenAsync(row);
                };
                into.Add(hear);
            }
            into.Add(new Separator());
        }
        bool isFirst = one?.Track.IsFirstVersion == true;
        var first = Add("_Play this version first in GZJam", versions.Count > 1, () => PlayFirst(one!, !isFirst));
        (first.ToggleType, first.IsChecked) = (MenuItemToggleType.CheckBox, isFirst && versions.Count > 1);
        var split = songs.Where(s => s.Track.VersionCount > 1).ToList();
        Add(songs.Count == 1 ? "_Not a version of this song" : "_Not versions of other songs", split.Count > 0, () => SplitVersions(split));
        var join = Add("_Versions of one song", CanJoin(songs), () => JoinVersions(songs));
        ToolTip.SetTip(join, "Select songs GZJam didn't match (a title spelled another way, say), and make them versions of one");
        ToolTip.SetShowOnDisabled(join, true);

        MenuItem Add(string header, bool enabled, Action choose)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => choose();
            into.Add(item);
            return item;
        }
    }

    /// <summary>"Live in Paris · 1958 · 3:12 · 142 BPM · played 5× · ♥"; its title first where it isn't the same as <paramref name="beside"/>'s.</summary>
    private static string Describe(Track version, Track beside)
    {
        var parts = new List<string>();
        if (version.DisplayTitle != beside.DisplayTitle || version.DisplayArtist != beside.DisplayArtist)
            parts.Add(version.DisplayArtist == beside.DisplayArtist ? version.DisplayTitle : $"{version.DisplayTitle}, {version.DisplayArtist}");
        parts.Add(WhereFrom(version));
        if (version.Year is { } year)
            parts.Add(year.ToString(CultureInfo.InvariantCulture));
        if (version.Duration > TimeSpan.Zero)
            parts.Add(Clock(version.Duration));
        if (version.Bpm is { } bpm)
            parts.Add($"{Bpm(bpm)} BPM");
        if (version.PlayCount > 0)
            parts.Add(version.PlayCount == 1 ? "played once" : $"played {version.PlayCount:N0}×");
        if (version.Rating == Rating.Loved)
            parts.Add("♥");
        return string.Join(" · ", parts);
    }

    private static string WhereFrom(Track song) => !string.IsNullOrWhiteSpace(song.Album) ? song.Album : Path.GetFileName(Path.GetDirectoryName(song.Path)) ?? song.FileName;

    /// <summary>Two songs or more, that aren't all versions of one already.</summary>
    private static bool CanJoin(IReadOnlyList<SongRow> songs) => songs.Select(s => s.Track.VersionKey ?? "\u001f" + s.Path).Distinct(StringComparer.Ordinal).Count() > 1;

    internal void PlayFirst(SongRow row, bool first) =>
        Mark(library => MarkJob.PlayFirst(library, row.Path, first, $"{Those([row])} from {WhereFrom(row.Track)} {(first ? "is played first" : "isn't played first any more")}."));

    internal void SplitVersions(IReadOnlyList<SongRow> rows) =>
        Mark(library => MarkJob.SplitVersions(library, Paths(rows), rows.Count == 1 ? $"{Those(rows)} from {WhereFrom(rows[0].Track)} is a song of its own now." : $"{Those(rows)} are songs of their own now."));

    internal void JoinVersions(IReadOnlyList<SongRow> rows) =>
        Mark(library => MarkJob.JoinVersions(library, Paths(rows), to => $"{Those(rows)} are versions of “{to.DisplayTitle}” now."));
}
