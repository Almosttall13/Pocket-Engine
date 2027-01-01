using System.Globalization;
using System.Text.Json.Nodes;
using PocketEngine.App;
using PocketEngine.Client.Core;
using PocketEngine.Model;
using LibraryCard = PocketEngine.Presentation.LibraryCard;

namespace PocketEngine.Tests;

/// <summary>The card browser's list (Milestone 8 B3): every released card, and where a scrolling grid puts them.</summary>
public static class CardLibraryTests
{
    private static readonly double[] Widths = [360, 393, 412, 480, 599, 600, 720, 800, 1200];

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Card library (M8 B3): every released card is listed once, in both languages, in set and number order", CheckLibrary);
        yield return ("Card library (M8 B3): the grid's cells never overlap or leave the window, and the rows on screen are the ones drawn", CheckGrid);
        yield return ("Card library (M8 B3): every released card is found by its name and by each of its filters, in both languages", CheckFinding);
        yield return ("Card library: the lists leave out exactly the reprints, the cards that play as another one does by the card data", CheckReprints);
    }

    private static string[] CardSets()
    {
        string directory = Path.Combine(World.RepoRoot(), "data/cards");
        return Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(directory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
    }

    private static PreparedMatchCatalog Catalog(string[] sets) =>
        PreparedMatchCatalog.Load(sets, File.ReadAllText(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v4.json")), new Dictionary<string, string>());

    private static void CheckFinding()
    {
        var catalog = Catalog(CardSets());
        foreach (string language in new[] { "en", "es" })
        {
            var cards = catalog.LibraryAsync(CultureInfo.GetCultureInfo(language)).GetAwaiter().GetResult();
            var facets = CardFacets.Of(cards);
            Check.Eq(cards.Length, CardFilter.None.Apply(cards).Length, "nothing asked, everything listed");
            // Each choice alone, once: the cards it finds are exactly those that have it, and together the choices of a group leave no card out.
            HashSet<string> Found(CardFilter filter) => [.. filter.Apply(cards).Select(c => c.Key)];
            void Group(string name, IEnumerable<(CardFilter Filter, Func<LibraryCard, bool> Has)> choices, Func<LibraryCard, bool> all)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (filter, has) in choices)
                {
                    var found = Found(filter);
                    Check.True(found.Count > 0 && found.SetEquals(cards.Where(has).Select(c => c.Key)), $"{language}: {name}");
                    seen.UnionWith(found);
                }
                Check.True(seen.SetEquals(cards.Where(all).Select(c => c.Key)), $"{language}: {name} leaves a card out");
            }
            static bool Pokemon(LibraryCard c) => c.Card.Face!.Kind == CardFacets.Pokemon;
            Group("kinds", new[] { CardFacets.Pokemon, CardFacets.Trainer }.Select(k => (CardFilter.None with { Kinds = [k] }, (Func<LibraryCard, bool>)(c => c.Card.Face!.Kind == k))), _ => true);
            Group("types", facets.Types.Select(t => (CardFilter.None with { Types = [t] }, (Func<LibraryCard, bool>)(c => c.Card.Face!.Types.Contains(t)))), Pokemon);
            Group("stages", facets.PokemonStages.Select(t => (CardFilter.None with { Stages = [t] }, (Func<LibraryCard, bool>)(c => c.Card.Face!.Stage == t))), Pokemon);
            Group("Trainer kinds", facets.TrainerKinds.Select(t => (CardFilter.None with { Stages = [t] }, (Func<LibraryCard, bool>)(c => c.Card.Face!.Stage == t))), c => !Pokemon(c));
            Group("sets", facets.Sets.Select(t => (CardFilter.None with { Sets = [t] }, (Func<LibraryCard, bool>)(c => c.SetId == t))), _ => true);
            var ex = (CardFilter.None with { Ex = true }).Apply(cards);
            Check.True(ex.Length > 50 && ex.All(c => (c.Card.Face!.Name + " ").Contains(" ex ", StringComparison.Ordinal)), language + ": ex");
            // Each card by its whole name, and typed as on a phone: small letters, no accents.
            foreach (var card in cards)
                foreach (string typed in new[] { card.Card.Face!.Name, CardFilter.Plain(card.Card.Face!.Name) })
                    Check.True((CardFilter.None with { Text = typed }).Apply(cards).Any(c => c.Key == card.Key), $"{language}: {card.Key} is not found by \"{typed}\"");
        }
        var english = catalog.LibraryAsync(CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult();
        var narrowed = (CardFilter.None with { Text = "ex CHAR", Types = [PocketEngine.Presentation.EnergyType.Fire], Ex = true }).Apply(english);
        Check.True(narrowed.Length > 0 && narrowed.All(c => c.Card.Face!.Name.StartsWith("Char", StringComparison.Ordinal) || c.Card.Face!.Name.Contains("Char", StringComparison.Ordinal)), "words in any order, groups together");
        Check.Eq(0, (CardFilter.None with { Kinds = [CardFacets.Trainer], Types = [PocketEngine.Presentation.EnergyType.Fire] }).Apply(english).Length, "a Trainer has no type");
    }

    private static void CheckReprints()
    {
        var sets = CardSets(); var catalog = Catalog(sets);
        var codes = new DeckCodeCards(File.ReadAllText(Path.Combine(World.RepoRoot(), "tools/deck-codes/card-map.json")), catalog);
        var library = catalog.LibraryAsync(CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult();
        var listed = codes.WithoutReprints(library);
        // The map says which printings are one card, the card data how each plays: both have to say the same, so a card that plays differently is never hidden.
        var plays = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string set in sets)
            foreach (var card in JsonNode.Parse(set)!["cards"]!.AsArray()) { string id = (string)card!["id"]!; plays.Add(id, Rules(card)); }
        string Plays(string key) => plays[key[(key.IndexOf(':', StringComparison.Ordinal) + 1)..]];
        foreach (var card in library) Check.Eq(Plays(codes.Listed(card.Key)), Plays(card.Key), card.Key + " is hidden behind another card");
        Check.Eq(listed.Length, listed.Select(c => Plays(c.Key)).Distinct(StringComparer.Ordinal).Count(), "two of the listed cards play the same");
        Check.Eq(plays.Values.Distinct(StringComparer.Ordinal).Count(), listed.Length, "every card that plays in its own way is listed");
        Check.True(listed.Length < library.Length, "there are reprints");
        // Cards that share a name alone are cards of their own.
        Check.True(listed.Count(c => c.Card.Face!.Name == "Koffing") > 1, "every Koffing is listed");
        Check.Eq(1, listed.Count(c => c.Card.Face!.Name == "Rare Candy"));
        Check.Seq(listed.Select(c => c.Key), library.Where(c => listed.Contains(c)).Select(c => c.Key), "the order stays");
    }

    /// <summary>What a card does, without where it was printed and how it is worded.</summary>
    private static string Rules(JsonNode? node, bool top = true) => node switch
    {
        JsonObject o => "{" + string.Join(",", o.Where(p => !(top && p.Key == "id") && p.Key is not ("text" or "displayName" or "es" or "fr" or "de")).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ":" + Rules(p.Value, false))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(item => Rules(item, false))) + "]",
        null => "null",
        _ => node.ToJsonString(),
    };

    private static void CheckLibrary()
    {
        var sets = CardSets(); var catalog = Catalog(sets);
        var english = catalog.LibraryAsync(CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult(); var spanish = catalog.LibraryAsync(CultureInfo.GetCultureInfo("es")).GetAwaiter().GetResult();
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
