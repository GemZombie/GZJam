using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// What GZCrate found of GZJam's library, in a few words for its window. It works only on a library
/// at exactly the version it knows (#76, "two rules above everything"): an older one is GZJam's to
/// upgrade, and a newer one belongs to a newer GZJam. Only then is the library opened at all.
/// </summary>
internal sealed record LibraryStatus(LibraryVersionMatch Match, string Headline, string Detail)
{
    /// <summary>Whether GZCrate may work on this library.</summary>
    public bool CanUse => Match == LibraryVersionMatch.Same;

    /// <summary>The library, opened only when GZCrate may use it.</summary>
    public LibraryDatabase? Database { get; private init; }

    /// <summary>Where GZJam's library is, or will be.</summary>
    public string Path { get; private init; } = "";

    public static LibraryStatus Of(string databasePath)
    {
        var match = LibraryDatabase.CompareVersion(databasePath);
        switch (match)
        {
            case LibraryVersionMatch.Missing:
                return new(match, "No library yet",
                    "GZJam hasn't made a library on this computer yet. Open GZJam and add your music folders, then open GZCrate again.") { Path = databasePath };
            case LibraryVersionMatch.Older:
                return new(match, "Open GZJam first",
                    "Your library is from an older GZJam. Open this GZJam once to bring it up to date, then open GZCrate again.");
            case LibraryVersionMatch.Newer:
                return new(match, "This GZCrate is too old",
                    "Your library is from a newer GZJam. Install the GZCrate that came with it, so nothing in your library is lost.");
        }

        var database = new LibraryDatabase(databasePath);
        int songs = database.GetTrackCount();
        int folders = database.GetRoots().Count;
        return new(match, "Your library", $"{Count(songs, "song")} in {Count(folders, "music folder")}") { Database = database };
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n:N0} {what}s";
}
