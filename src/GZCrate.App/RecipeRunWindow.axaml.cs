using Avalonia.Controls;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// A recipe about to run (#76): what each step will do to the songs chosen, and every change,
/// album by album, before anything is written. Closes with the plan to carry out, or null for
/// Cancel.
/// </summary>
public partial class RecipeRunWindow : Window
{
    private readonly PlanWork<RecipePlan> _work = new();

    public RecipeRunWindow() => InitializeComponent();

    internal RecipeRunWindow(Recipe recipe, IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots) : this()
    {
        Title = $"{recipe.Name} on {(songs.Count == 1 ? "1 song" : $"{songs.Count:N0} songs")}";
        StepList.ItemsSource = recipe.InOrder.Select((s, i) => $"{i + 1}. {s.Sentence}").ToList();
        CancelButton.Click += (_, _) => Close(null);
        RunButton.Click += (_, _) => Use();
        Closed += (_, _) => _work.Stop();
        // In one piece: a step sees what the ones before it did, and a rename sees every folder.
        _work.Start(songs, all => [RecipePlan.Of(recipe, all, roots)], plans => Show(plans[0]),
            working => SummaryText.Text = working, byFolder: false);
    }

    /// <summary>Done when the plan is shown (tests wait on it).</summary>
    internal Task Planned => _work.Ready;

    /// <summary>Save keeps tags in GZJam's library alone (#548), and a recipe doesn't: said before it runs.</summary>
    internal bool LibraryOnly { get; init; }

    /// <summary>The plan, once worked out (tests read it).</summary>
    internal RecipePlan? Plan { get; private set; }

    /// <summary>The plan the window closed with; null until Do it.</summary>
    internal RecipePlan? Result { get; private set; }

    private void Show(RecipePlan plan)
    {
        Plan = plan;
        StepList.ItemsSource = plan.Said.Select((s, i) => $"{i + 1}. {s}").ToList();
        Preview.ItemsSource = Previews.Grouped(plan.Lines, l => l.Path);
        int files = plan.Lines.Select(l => l.Path).Distinct().Count();
        SummaryText.Text = plan.HasChanges
            ? $"{(plan.Lines.Count == 1 ? "1 change" : $"{plan.Lines.Count:N0} changes")} in {(files == 1 ? "1 file" : $"{files:N0} files")}" + (LibraryOnly ? ". A recipe always writes into the files." : "")
            : "Nothing to change: the songs are as the recipe would make them.";
        RunButton.IsEnabled = plan.HasChanges;
    }

    internal void Use()
    {
        if (_work.Busy || Plan is not { HasChanges: true } plan)
            return;
        Result = plan;
        Close(plan);
    }
}
