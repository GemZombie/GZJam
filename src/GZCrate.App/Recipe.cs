using System.Text.Json;
using System.Text.Json.Serialization;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>The tools a recipe step can be, in the order the recipe window offers them.</summary>
internal enum StepKind
{
    FixCase,
    Replace,
    RemoveJunk,
    TagsFromNames,
    TagKinds,
    TrackNumbers,
    Covers,
    BpmAndHearts,
    Rename,
}

/// <summary>
/// One step of a recipe (#76): a tool and the choices made in its window. Only the choices its
/// tool uses mean anything; the rest keep their defaults.
/// </summary>
internal sealed record RecipeStep
{
    public StepKind Kind { get; init; }

    // Fix case, Replace, Remove junk: the tags looked in.
    public IReadOnlyList<string> Fields { get; init; } = [];

    // Fix case
    public CaseStyle Style { get; init; } = CaseStyle.Title;
    public bool OnlyShouting { get; init; } = true;
    public string KeepWords { get; init; } = TagTools.KeepWords;

    // Replace
    public string Find { get; init; } = "";
    public string With { get; init; } = "";
    public bool MatchCase { get; init; }
    public bool WholeWords { get; init; }
    public bool Regex { get; init; }

    // Remove junk
    public Junk Junk { get; init; } = Junk.Usual;

    // Tags from file names, Rename: the pattern
    public string Pattern { get; init; } = "";
    public bool KeepTags { get; init; }

    // Make MP3 tags the same kind
    public int Version { get; init; } = 3;
    public bool TakeOffOld { get; init; } = true;

    // Track numbers
    public bool TwoDigits { get; init; } = true;
    public bool FillIn { get; init; } = true;

    // Covers
    public CoverTask CoverTask { get; init; } = CoverTask.IntoSongs;
    public bool ReplaceCovers { get; init; }
    public int Longest { get; init; } = 1000;

    // BPM and hearts
    public bool Bpm { get; init; } = true;
    public bool Hearts { get; init; } = true;

    /// <summary>When it runs: 0 the tag changes, 1 the jobs on files, 2 renaming (always last, from the tags as they'll be).</summary>
    [JsonIgnore]
    public int Phase => Kind switch
    {
        StepKind.FixCase or StepKind.Replace or StepKind.RemoveJunk or StepKind.TagsFromNames => 0,
        StepKind.Rename => 2,
        _ => 1,
    };

    /// <summary>The tool's name, as the Tools menu has it.</summary>
    [JsonIgnore]
    public string Name => NameOf(Kind);

    public static string NameOf(StepKind kind) => kind switch
    {
        StepKind.FixCase => "Fix case",
        StepKind.Replace => "Replace in tags",
        StepKind.RemoveJunk => "Remove junk",
        StepKind.TagsFromNames => "Tags from file names",
        StepKind.TagKinds => "Make MP3 tags the same kind",
        StepKind.TrackNumbers => "Track numbers as 01, 02",
        StepKind.Covers => "Covers",
        StepKind.BpmAndHearts => "BPM and hearts into the files",
        _ => "Rename files from tags",
    };

    /// <summary>The step in a sentence, as the recipe window lists it.</summary>
    [JsonIgnore]
    public string Sentence => Kind switch
    {
        StepKind.FixCase => $"Fix case of {List(Fields.Select(SongFields.Describe))}: {StyleText}"
            + (OnlyShouting ? ", only where ALL CAPS or all lowercase" : "")
            + (TagTools.Keep(KeepWords) is { Count: > 0 } keep ? $", leaving {Few(keep)} alone" : ""),
        StepKind.Replace => $"Replace “{Find}” with “{With}” in {List(Fields.Select(SongFields.Describe))}"
            + string.Concat(new[] { MatchCase ? ", matching case" : "", WholeWords ? ", whole words" : "", Regex ? ", as a regular expression" : "" }),
        StepKind.RemoveJunk => $"Remove junk ({Few(JunkTools.Kinds.Where(k => Junk.HasFlag(k.Kind)).Select(k => k.Label.ToLowerInvariant()).ToList())}) from {List(Fields.Select(SongFields.Describe))}",
        StepKind.TagsFromNames => $"Tags from file names like {Pattern}" + (KeepTags ? ", only tags the songs haven't got" : ""),
        StepKind.TagKinds => $"MP3 tags as ID3v2.{Version}" + (TakeOffOld ? ", without old ID3v1 and APE tags" : ""),
        StepKind.TrackNumbers => (TwoDigits, FillIn) switch
        {
            (true, true) => "Track numbers as 01, 02, and songs without one numbered",
            (true, false) => "Track numbers as 01, 02",
            _ => "Songs without a track number numbered",
        },
        StepKind.Covers => CoverTask switch
        {
            CoverTask.IntoSongs => "The folder's picture into every song" + (ReplaceCovers ? ", over the covers they have" : ", where they have none"),
            CoverTask.ToFolder => "A song's cover saved as the folder's picture, where there's none",
            _ => $"Covers bigger than {Longest:N0} px made smaller",
        },
        StepKind.BpmAndHearts => (Bpm, Hearts) switch
        {
            (true, true) => "GZJam's BPM and hearts into the files",
            (true, false) => "GZJam's BPM into the files",
            _ => "GZJam's hearts into the files, as star ratings",
        },
        _ => $"Rename files like {Pattern}",
    };

    private string StyleText => Style switch
    {
        CaseStyle.Title => "Like This",
        CaseStyle.Sentence => "Like this",
        CaseStyle.Upper => "LIKE THIS",
        _ => "like this",
    };

    /// <summary>"Title, Artist and Album".</summary>
    private static string List(IEnumerable<string> items)
    {
        var all = items.ToList();
        return all.Count switch
        {
            0 => "no tags",
            1 => all[0],
            _ => $"{string.Join(", ", all.Take(all.Count - 1))} and {all[^1]}",
        };
    }

    /// <summary>"DJ, AC/DC, McShann…": the first few.</summary>
    private static string Few(IReadOnlyList<string> items) =>
        items.Count <= 3 ? string.Join(", ", items) : $"{string.Join(", ", items.Take(3))}…";
}

/// <summary>A recipe (#76): steps saved by name, run on new music in one go, like Mp3tag's action groups.</summary>
internal sealed class Recipe : System.ComponentModel.INotifyPropertyChanged
{
    private string _name = "";

    public string Name
    {
        get => _name;
        set
        {
            if (value == _name)
                return;
            _name = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public List<RecipeStep> Steps { get; set; } = [];

    /// <summary>The steps in the order they run: the tag changes, the jobs on files, renaming; each in the order chosen.</summary>
    [JsonIgnore]
    public IReadOnlyList<RecipeStep> InOrder => Steps.OrderBy(s => s.Phase).ToList();

    /// <summary>Puts the steps in the order they run (a new step joins the end of its kind).</summary>
    public void Sort() => Steps = [.. InOrder];
}

/// <summary>The recipes, kept in a file of GZCrate's beside GZJam's settings.</summary>
internal static class RecipeBook
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Where GZCrate keeps them.</summary>
    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-recipes.json");

    /// <summary>The recipes saved, or none (no file yet, or one that can't be read).</summary>
    public static List<Recipe> Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<List<Recipe>>(File.ReadAllText(file), Options) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Saves the recipes, written in full beside the file first. Why not, or null when it worked.</summary>
    public static string? Save(string file, IReadOnlyList<Recipe> recipes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            string temp = file + ".new";
            File.WriteAllText(temp, JsonSerializer.Serialize(recipes, Options));
            File.Move(temp, file, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "GZCrate couldn't save the recipes: " + (e is UnauthorizedAccessException ? "its settings folder can't be written to." : e.Message);
        }
    }
}
