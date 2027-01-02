using System.Reflection;

namespace GZCrate.App;

/// <summary>What Help › About GZCrate shows (#614), as GZJam's Settings › About does: the version, who made it, and what it's built with.</summary>
internal static class About
{
    public const string Maker = "Jesse Gearhart";
    public const string ProjectUrl = "https://github.com/GemZombie/GZJam";

    /// <summary>The user guide's GZCrate chapter.</summary>
    public const string GuideUrl = ProjectUrl + "/blob/main/docs/GUIDE.md#gzcrate";

    /// <summary>The build's version, e.g. "2.0.0-beta.5" (a release) or "2.0.0-dev" (built here).</summary>
    public static string Version { get; } =
        typeof(About).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0]   // leave out the commit the build adds
        ?? "";

    /// <summary>The licenses of everything GZJam and GZCrate ship with, beside the program.</summary>
    public static string NoticesPath => Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");

    /// <summary>The notices' opening list (who made what, under which license), without the full texts.</summary>
    public static string BuiltWith()
    {
        try
        {
            string text = File.ReadAllText(NoticesPath);
            int texts = text.IndexOf("\n####", StringComparison.Ordinal);
            return (texts < 0 ? text : text[..texts]).Trim();
        }
        catch (IOException)
        {
            return "The list of the software GZCrate is built with is missing from this copy. It's at " + ProjectUrl + ".";
        }
    }
}
