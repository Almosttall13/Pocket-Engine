using System.Globalization;
using PocketEngine.App;
using PocketEngine.Client.Core;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>The card browser's list (Milestone 8 B3): every released card, and where a scrolling grid puts them.</summary>
public static class CardLibraryTests
{
    private static readonly double[] Widths = [360, 393, 412, 480, 599, 600, 720, 800, 1200];

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Card library (M8 B3): every released card is listed once, in both languages, in set and number order", CheckLibrary);
        yield return ("Card library (M8 B3): the grid's cells never overlap or leave the window, and the rows on screen are the ones drawn", CheckGrid);
    }

    private static string[] CardSets()
    {
        string directory = Path.Combine(World.RepoRoot(), "data/cards");
        return Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
    }

    private static void CheckLibrary()
    {
        var sets = CardSets();
        var catalog = PreparedMatchCatalog.Load(sets, File.ReadAllText(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v4.json")), new Dictionary<string, string>());
        var english = catalog.Library(CultureInfo.GetCultureInfo("en")); var spanish = catalog.Library(CultureInfo.GetCultureInfo("es"));
        Check.True(sets.Length > 1000, "the released cards were read");
        Check.Eq(sets.Length, english.Length, "one entry for each card file");
        Check.Eq(english.Length, english.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count(), "no card twice");
        Check.Seq(english.Select(c => c.Key), spanish.Select(c => c.Key), "the same order in both languages");
        Check.True(english.Concat(spanish).All(c => c.Card.Face is { Name.Length: > 0 } && c.SetId.Length > 0 && int.TryParse(c.Number, out _)), "each has a face, a set and a number");
        Check.Eq("A1:A1-001", english[0].Key);
        // Each set is one run of rising numbers, so a set the data spells in two ways is still one.
        var runs = new List<string>();
        for (int i = 0; i < english.Length; i++)
        {
            if (i == 0 || english[i].SetId != english[i - 1].SetId) runs.Add(english[i].SetId);
            else Check.True(int.Parse(english[i].Number, CultureInfo.InvariantCulture) >= int.Parse(english[i - 1].Number, CultureInfo.InvariantCulture), english[i].Key + " is out of order");
        }
        Check.Eq(runs.Count, runs.Distinct(StringComparer.OrdinalIgnoreCase).Count(), "sets: " + string.Join(" ", runs));
    }

    private static void CheckGrid()
    {
        foreach (double width in Widths)
            foreach (int count in new[] { 0, 1, 3, 4, 1050 })
            {
                var grid = new CardGridLayout(width, count, 1040d / 745, Footer: 20);
                string at = $"{count} cards at {width}";
                Check.True(grid.Columns >= CardGridLayout.MinColumns && grid.CardWidth >= 104, at + ": cards are wide enough");
                for (int i = 0; i < count; i++)
                {
                    var (x, y) = grid.At(i);
                    Check.True(x >= 0 && x + grid.CardWidth <= width + .01 && y + grid.CellHeight <= grid.Height + .01, at + ": inside");
                    if (i % grid.Columns > 0) Check.True(x >= grid.At(i - 1).X + grid.CardWidth, at + ": beside the one before");
                    if (i >= grid.Columns) Check.True(y >= grid.At(i - grid.Columns).Y + grid.CellHeight, at + ": below the one above");
                }
                foreach (double offset in new[] { -50, 0, 1, grid.RowHeight, grid.Height / 2, Math.Max(0, grid.Height - 500), grid.Height + 900 })
                {
                    var (first, shown) = grid.Shown(offset, 500);
                    for (int i = 0; i < count; i++)
                    {
                        double y = grid.At(i).Y;
                        if (y < offset + 500 && y + grid.CellHeight > offset) Check.True(i >= first && i < first + shown, $"{at}: card {i} is on screen at {offset} and not drawn");
                    }
                    Check.True(shown <= ((int)(500 / grid.RowHeight) + 2) * grid.Columns, at + ": no more than the screen shows");
                    var (from, more) = grid.Shown(offset, 500, spare: 1);
                    Check.True(from >= 0 && from <= first && from + more >= first + shown && from + more <= count, at + ": spare rows are in the list");
                }
            }
    }
}
