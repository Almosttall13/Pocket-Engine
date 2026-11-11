using System.Text;
using System.Text.Json.Nodes;

namespace ReviewCards;

public static class Commands
{
    public static int Fetch(Repo repo, string? datasetPath)
    {
        var text = datasetPath != null ? File.ReadAllText(datasetPath) : new HttpClient { Timeout = TimeSpan.FromMinutes(2) }.GetStringAsync(Reference.Url).GetAwaiter().GetResult();
        var dataset = JsonNode.Parse(text)!.AsArray().ToDictionary(c => c!["id"]!.GetValue<string>(), c => c!);
        var reference = Reference.Load(repo.ReferencePath);
        int added = 0, missing = 0;
        foreach (var card in repo.Cards())
        {
            var id = Reference.DatasetId(card.Id);
            if (dataset.TryGetValue(id, out var d)) { reference[id] = Reference.Trim(d); added++; }
            else { Console.WriteLine($"not in the dataset: {card.Id} ({card.Name})"); missing++; }
        }
        Reference.Save(repo.ReferencePath, reference);
        Console.WriteLine($"reference: {added} card(s) written to {Path.GetRelativePath(repo.Root, repo.ReferencePath)}, {missing} not in the dataset");
        return 0;
    }

    /// <summary>Every problem the ledger and the checks see, as lines; empty when all is well.</summary>
    public static List<string> Problems(Repo repo)
    {
        var problems = new List<string>();
        var ledger = Ledger.Load(repo.LedgerPath);
        var reference = Reference.Load(repo.ReferencePath);
        var seen = new HashSet<string>();
        foreach (var card in repo.Cards())
        {
            if (!seen.Add(card.Id)) problems.Add($"{card.Id}: two cards share this id");
            ledger.TryGetValue(card.Id, out var entry);
            if (card.File.Status != CardStatus.Released)
            {
                if (entry != null) problems.Add($"{card.Id}: in {card.File.Status} but the ledger says it was reviewed (remove the entry, or move the card back to its set)");
                continue;
            }
            if (entry == null) problems.Add($"{card.Id} ({card.Name}): released but never reviewed - run `ReviewCards sheet {card.Id}`, then `promote` / `accept`");
            else if (entry.Hash != Ledger.Hash(card.Card)) problems.Add($"{card.Id} ({card.Name}): edited since it was reviewed on {entry.Reviewed} by {entry.By} - run `ReviewCards sheet {card.Id}`, then `accept {card.Id} --by NAME`");
            foreach (var f in Repo.Evaluate(card, reference, entry).Where(f => f.Severity == Severity.Error)) problems.Add(f.ToString());
        }
        foreach (var id in ledger.Keys.Where(id => !seen.Contains(id))) problems.Add($"{id}: in the ledger but there is no such card");
        return problems;
    }

    public static int Check(Repo repo)
    {
        var problems = Problems(repo);
        foreach (var p in problems) Console.WriteLine(p);
        Console.WriteLine(problems.Count == 0 ? "review: ok" : $"review: {problems.Count} problem(s)");
        return problems.Count == 0 ? 0 : 1;
    }

    public static int Baseline(Repo repo, string by)
    {
        var ledger = Ledger.Load(repo.LedgerPath);
        var reference = Reference.Load(repo.ReferencePath);
        int added = 0;
        var failures = new List<Finding>();
        foreach (var card in repo.Cards(CardStatus.Released))
        {
            if (ledger.ContainsKey(card.Id)) continue;
            failures.AddRange(Repo.Evaluate(card, reference, null).Where(f => f.Severity == Severity.Error));
            ledger[card.Id] = new LedgerEntry(Ledger.Hash(card.Card), DateTime.UtcNow.ToString("yyyy-MM-dd"), by, "released before the ledger existed", null);
            added++;
        }
        Ledger.Save(repo.LedgerPath, ledger);
        Console.WriteLine($"baseline: {added} card(s) recorded as reviewed by {by}");
        foreach (var f in failures) Console.WriteLine("  still disagrees with the reference: " + f);
        return 0;
    }

    private static Dictionary<string, string>? Waivers(List<string> waive) =>
        waive.Count == 0 ? null : waive.ToDictionary(w => w[..w.IndexOf('=')], w => w[(w.IndexOf('=') + 1)..]);

    public static int Accept(Repo repo, List<string> ids, string? by, List<string> waive)
    {
        if (by == null || ids.Count == 0) { Console.Error.WriteLine("usage: ReviewCards accept ID... --by NAME [--waive CHECK=WHY]..."); return 2; }
        var ledger = Ledger.Load(repo.LedgerPath);
        var reference = Reference.Load(repo.ReferencePath);
        foreach (var id in ids)
        {
            var card = repo.Cards(CardStatus.Released).FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            if (card == null) { Console.Error.WriteLine($"{id}: no released card with this id"); return 1; }
            var waived = Waivers(waive) ?? (ledger.TryGetValue(card.Id, out var old) ? old.Waived : null);
            var entry = new LedgerEntry(Ledger.Hash(card.Card), DateTime.UtcNow.ToString("yyyy-MM-dd"), by, null, waived);
            var errors = Repo.Evaluate(card, reference, entry).Where(f => f.Severity == Severity.Error).ToList();
            if (errors.Count > 0) { foreach (var e in errors) Console.Error.WriteLine(e); Console.Error.WriteLine($"{card.Id}: not accepted; fix the card, or --waive CHECK=WHY for a check you disagree with"); return 1; }
            ledger[card.Id] = entry;
            Console.WriteLine($"accepted {card.Id} ({card.Name}) as reviewed by {by}");
        }
        Ledger.Save(repo.LedgerPath, ledger);
        return 0;
    }

    public static int Promote(Repo repo, List<string> ids, string? by, List<string> waive, string? untested)
    {
        if (by == null || ids.Count == 0) { Console.Error.WriteLine("usage: ReviewCards promote ID... --by NAME [--waive CHECK=WHY]... [--untested WHY]\n  a card with effects needs a Row or Elsewhere in src/PocketEngine.Tests/CardBehaviorTests.cs for each ability, each attack with effects, and (a Trainer) \"play\""); return 2; }
        var ledger = Ledger.Load(repo.LedgerPath);
        var reference = Reference.Load(repo.ReferencePath);
        var moves = new List<(string From, string To)>();
        foreach (var id in ids)
        {
            var card = repo.Cards(CardStatus.ReviewNeeded).FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            if (card == null) { Console.Error.WriteLine($"{id}: no card with this id in review-needed/"); return 1; }
            if (card.File.Root["cards"]!.AsArray().Count != 1) { Console.Error.WriteLine($"{card.Id}: its file holds several cards; split it first"); return 1; }
            var entry = new LedgerEntry(Ledger.Hash(card.Card), DateTime.UtcNow.ToString("yyyy-MM-dd"), by, untested == null ? null : "promoted without a test of its own: " + untested, Waivers(waive));
            var errors = Repo.Evaluate(card, reference, entry).Where(f => f.Severity == Severity.Error).ToList();
            if (errors.Count > 0) { foreach (var e in errors) Console.Error.WriteLine(e); Console.Error.WriteLine($"{card.Id}: not promoted; fix the card, or --waive CHECK=WHY for a check you disagree with"); return 1; }
            if (untested == null)
            {
                var missing = Repo.ElementsNeedingBehavior(card.Card).Except(repo.BehaviorEntries(card.Name, card.Id)).ToList();
                if (missing.Count > 0)
                { Console.Error.WriteLine($"{card.Id} ({card.Name}): CardBehaviorTests has no entry for {string.Join(", ", missing.Select(m => "\"" + m + "\""))}; add a `Row(\"{card.Name}\", \"element\", ...)` (or `Row(\"{card.Id}\", ...)` when another promoted card has this name) that plays it and asserts what a player sees (or an `Elsewhere` naming the test that does), or --untested WHY"); return 1; }
            }
            var folder = repo.ReleasedFolderFor(card.File.Root["setId"]!.GetValue<string>());
            if (folder == null) { Console.Error.WriteLine($"{card.Id}: no released folder holds cards of set '{card.File.Root["setId"]}'; create it and move one card by hand first"); return 1; }
            moves.Add((card.File.Path, Path.Combine(folder, Path.GetFileName(card.File.Path))));
            ledger[card.Id] = entry;
        }
        foreach (var (from, to) in moves) { File.Move(from, to); Console.WriteLine($"promoted {Path.GetRelativePath(repo.Root, to)}"); }
        Ledger.Save(repo.LedgerPath, ledger);
        Console.WriteLine("now regenerate data/cards-desugared: dotnet run --project tools/DesugarCards -- data/cards data/cards-desugared");
        return 0;
    }

    public static int Sheet(Repo repo, List<string> ids)
    {
        var reference = Reference.Load(repo.ReferencePath);
        var cards = repo.Cards().Where(c => ids.Count == 0 ? c.File.Status == CardStatus.ReviewNeeded : ids.Any(i => string.Equals(i, c.Id, StringComparison.OrdinalIgnoreCase))).ToList();
        var ledger = Ledger.Load(repo.LedgerPath);
        var sb = new StringBuilder();
        sb.AppendLine($"# Review sheet: {cards.Count} card(s)\n");
        foreach (var card in cards)
        {
            ledger.TryGetValue(card.Id, out var entry);
            var refCard = reference[Reference.DatasetId(card.Id)];
            sb.AppendLine($"## {card.Id} {card.Name}  ({Path.GetRelativePath(repo.CardsDir, card.File.Path)})\n");
            var findings = Repo.Evaluate(card, reference, entry);
            sb.AppendLine("**Mechanical checks:** " + (findings.Count == 0 ? "all agree with the reference." : ""));
            foreach (var f in findings) sb.AppendLine($"- {(f.Severity == Severity.Error ? "DISAGREES" : "note")} `{f.Check}`: {f.Message}");
            sb.AppendLine();
            if (refCard != null)
            {
                sb.AppendLine("**Reference says:**");
                sb.AppendLine($"- {refCard["type"]} / {refCard["subtype"]} / {refCard["stage"]}, {refCard["health"]} HP, weakness {refCard["weakness"]}, retreat {refCard["retreat"]}, {refCard["points"]} point(s)");
                if (refCard["ability"] is { } ab) sb.AppendLine($"- Ability **{ab["name"]}**: {ab["effect"]}");
                foreach (var a in refCard["attacks"]?.AsArray() ?? new JsonArray()) sb.AppendLine($"- Attack **{a!["name"]}** [{a["cost"]}] {a["damage"]}: {a["effect"]}");
                if (refCard["card_text"] is { } t) sb.AppendLine($"- Text: {t}");
                sb.AppendLine();
            }
            sb.AppendLine("**The card file does:**");
            if (card.Card["pokemon"] is { } mon)
            {
                foreach (var ab in mon["abilities"]?.AsArray() ?? new JsonArray()) sb.AppendLine($"- Ability **{ab!["name"]?["en"]}** ({ab["usage"]}{(ab["trigger"] != null ? ", trigger " + ab["trigger"] : "")}): `{Compact(ab["effects"])}`");
                foreach (var a in mon["attacks"]?.AsArray() ?? new JsonArray()) sb.AppendLine($"- Attack **{a!["name"]?["en"]}** [{string.Join(" ", a["cost"]?.AsArray().Select(c => c!.GetValue<string>()) ?? Array.Empty<string>())}] base {a["damage"]}: `{Compact(a["effects"])}`");
            }
            if (card.Card["trainer"] is { } tr)
            {
                sb.AppendLine($"- {tr["kind"]}: `{Compact(tr["effects"])}`");
                foreach (var key in new[] { "ability", "endOfTurn" }) if (tr[key] != null) sb.AppendLine($"- {key}: `{Compact(tr[key])}`");
            }
            sb.AppendLine();
            var tests = repo.TestsNaming(card.Name);
            sb.AppendLine($"**Tests naming this card:** {(tests.Count == 0 ? (Repo.HasEffects(card.Card) ? "none - write one before promoting" : "none (nothing to play: no effects)") : string.Join(", ", tests))}");
            var needed = Repo.ElementsNeedingBehavior(card.Card); var entries = repo.BehaviorEntries(card.Name, card.Id);
            sb.AppendLine($"**Behavior entries (CardBehaviorTests):** {(needed.Count == 0 ? "none needed" : string.Join(", ", needed.Select(n => entries.Contains(n) ? $"{n} (has one)" : $"{n} (MISSING: promote refuses)")))}\n");
            sb.AppendLine("**Reviewer checklist** (read the official text against the effects above, sentence by sentence):");
            foreach (var item in new[]
            {
                "every sentence of the official text is covered by an effect; no effect does more than the text says",
                "numbers (damage, amounts, counts, turns) match the text, including \"more\" vs \"instead\"",
                "who is affected is right: your / opponent's, Active / Bench / all, chosen vs random, \"this Pokémon\" vs \"1 of your Pokémon\"",
                "conditions say what the text says, about the Pokémon the text means (\"if this Pokémon ...\" vs \"if your opponent's Active ...\")",
                "durations and timing are right (this turn / next turn / until it leaves the Active Spot / once per turn)",
                "optional (\"you may\") vs forced matches the text",
                "a test plays the card and asserts the result a player would see",
            }) sb.AppendLine($"- [ ] {item}");
            sb.AppendLine($"\nWhen it is right: `dotnet run --project tools/ReviewCards -- promote {card.Id} --by <your name>`\n");
        }
        Console.Write(sb.ToString());
        return 0;
    }

    private static string Compact(JsonNode? node) => node == null ? "[]" : node.ToJsonString().Replace("\"", "");
}
