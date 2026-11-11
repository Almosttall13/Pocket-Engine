using System.Text.Json.Nodes;
using PocketEngine.Model;

namespace ReviewCards;

public enum CardStatus { Released, ReviewNeeded, WorkInProgress }

public sealed record CardFile(string Path, CardStatus Status, JsonNode Root);

public sealed record CardEntry(CardFile File, JsonNode Card)
{
    public string Id => Card["id"]!.GetValue<string>();
    public string Name => Card["name"]!.GetValue<string>();
}

/// <summary>Where things are in a checkout of the repository.</summary>
public sealed class Repo
{
    public string Root { get; }
    public string CardsDir => System.IO.Path.Combine(Root, "data", "cards");
    public string LedgerPath => System.IO.Path.Combine(Root, "data", "review-ledger.json");
    public string ReferencePath => System.IO.Path.Combine(Root, "data", "reference", "cards.json");

    public Repo(string root) => Root = root;

    /// <summary>The checkout this tool or test runs in: the nearest parent folder holding PocketEngine.sln.</summary>
    public static Repo Find(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "PocketEngine.sln"))) return new Repo(dir.FullName);
        throw new DirectoryNotFoundException($"PocketEngine.sln not found above {start}");
    }

    public IEnumerable<CardFile> Files()
    {
        foreach (var path in Directory.GetFiles(CardsDir, "*.json", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            var top = System.IO.Path.GetRelativePath(CardsDir, path).Split(System.IO.Path.DirectorySeparatorChar)[0];
            var status = top == CardDatabase.ReviewNeededFolder ? CardStatus.ReviewNeeded : top == CardDatabase.WorkInProgressFolder ? CardStatus.WorkInProgress : CardStatus.Released;
            yield return new CardFile(path, status, JsonNode.Parse(File.ReadAllText(path))!);
        }
    }

    public IEnumerable<CardEntry> Cards(CardStatus? only = null) =>
        Files().Where(f => only == null || f.Status == only).SelectMany(f => f.Root["cards"]!.AsArray().Select(c => new CardEntry(f, c!)));

    /// <summary>The checks for a card against the reference, minus the ones its ledger entry waives.</summary>
    public static List<Finding> Evaluate(CardEntry card, JsonObject reference, LedgerEntry? ledger)
    {
        var findings = Checks.Check(card.Card, reference[Reference.DatasetId(card.Id)]);
        return ledger?.Waived is { Count: > 0 } w ? findings.Where(f => !w.ContainsKey(f.Check)).ToList() : findings;
    }

    /// <summary>The folder a promoted card of this set goes to: the released folder that already holds cards of the same set.</summary>
    public string? ReleasedFolderFor(string setId)
    {
        foreach (var file in Files().Where(f => f.Status == CardStatus.Released))
            if (string.Equals(file.Root["setId"]?.GetValue<string>(), setId, StringComparison.OrdinalIgnoreCase)) return System.IO.Path.GetDirectoryName(file.Path);
        return null;
    }

    /// <summary>The test files that name this card in a string literal (the signal that something plays it).</summary>
    public List<string> TestsNaming(string cardName)
    {
        var dir = System.IO.Path.Combine(Root, "src", "PocketEngine.Tests");
        var needle = "\"" + cardName + "\"";
        return Directory.GetFiles(dir, "*.cs").Where(f => File.ReadAllText(f).Contains(needle, StringComparison.Ordinal)).Select(System.IO.Path.GetFileName).ToList()!;
    }

    /// <summary>
    /// The elements of a card that need a behavior entry in src/PocketEngine.Tests/CardBehaviorTests.cs: every ability, every attack with effects, and a Trainer's "play". (A plain-number attack is covered by the generic
    /// check of the printed damage.) A card with none needs nothing.
    /// </summary>
    public static List<string> ElementsNeedingBehavior(JsonNode card)
    {
        var list = new List<string>();
        if (card["trainer"] != null) { list.Add("play"); return list; }
        var mon = card["pokemon"]!;
        foreach (var a in mon["abilities"] as JsonArray ?? new()) list.Add(a!["id"]!.GetValue<string>());
        foreach (var a in mon["attacks"] as JsonArray ?? new()) if ((a!["effects"] as JsonArray)?.Count > 0) list.Add(a["id"]!.GetValue<string>());
        return list;
    }

    /// <summary>The elements of a card that CardBehaviorTests has an entry for: a line that holds `Row("Name", "element"` or `Elsewhere("Name", "element"`, where the card is named by its name or by its id ("A3a-021" - the id is how a row names a card whose name another promoted card shares). A name is only a hint here: CardBehaviorTests itself refuses an ambiguous one.</summary>
    public HashSet<string> BehaviorEntries(string cardName, string cardId)
    {
        var file = System.IO.Path.Combine(Root, "src", "PocketEngine.Tests", "CardBehaviorTests.cs");
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(file)) return found;
        var pattern = new System.Text.RegularExpressions.Regex("(?:Row|Elsewhere)\\(\"(?:" + System.Text.RegularExpressions.Regex.Escape(cardName) + "|" + System.Text.RegularExpressions.Regex.Escape(cardId) + ")\", \"([^\"]+)\"");
        foreach (System.Text.RegularExpressions.Match m in pattern.Matches(File.ReadAllText(file))) found.Add(m.Groups[1].Value);
        return found;
    }

    public static bool HasEffects(JsonNode card)
    {
        if (card["trainer"] is { } t) return true; // a Trainer's text always has an effect to check
        var mon = card["pokemon"]!;
        return (mon["abilities"] as JsonArray)?.Count > 0 || (mon["attacks"] as JsonArray)?.Any(a => (a!["effects"] as JsonArray)?.Count > 0) == true;
    }
}
