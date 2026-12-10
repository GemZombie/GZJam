namespace GZJam.Library;

/// <summary>How a library compares with the upgrades this code knows (<see cref="LibraryDatabase.CompareVersion"/>).</summary>
public enum LibraryVersionMatch
{
    /// <summary>There's no library there yet.</summary>
    Missing,

    /// <summary>The same version: this code knows everything in it.</summary>
    Same,

    /// <summary>An older GZJam left it; GZJam upgrades it the next time it opens.</summary>
    Older,

    /// <summary>A newer GZJam left it.</summary>
    Newer,
}
