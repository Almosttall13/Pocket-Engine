using System.Collections.Immutable;
using System.Text;
using PocketEngine.Client.Core;
using PocketEngine.Model;
using PocketEngine.Presentation;

namespace PocketEngine.Tests;

/// <summary>
/// The gameplay coverage check (Milestone 6 G0): every released card's decisions and events against the known gaps in gameplay-gaps.md. A gap that is not listed fails,
/// and so does a listed one that is gone. The other tests hold the check itself to finding what it says it finds.
/// </summary>
public static class GameplayCoverageTests
{
    private const string GapsPage = "docs/client/architecture/gameplay-gaps.md";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Gameplay coverage (M6 G0): every released card's moves, questions and events leave only the known gaps", CheckReleased);
        yield return ("Gameplay coverage (M6 G0): a new, a fixed and a repeated gap disagree with the known list", CheckKnown);
        yield return ("Gameplay coverage (M6 G0): each fault in a question is found, and a sound question has none", CheckQuestions);
        yield return ("Gameplay coverage (M6 G0): a number in a question has to fit the answer it takes", CheckCounts);
        yield return ("Gameplay coverage (M6 G6): a printed name or text without Spanish is found, and a name that is the same in both languages is not", CheckSpanish);
        yield return ("Gameplay coverage (M6 G0): one card played twice gives the same result", CheckRepeatable);
    }

    private static void CheckReleased()
    {
        var swept = GameplayCoverage.Released;
        var gaps = GameplayCoverage.Gaps(swept);
        // For a person: what every question looked like. Not compared with anything.
        if (Environment.GetEnvironmentVariable("POCKET_COVERAGE_REPORT") is { Length: > 0 } path) File.WriteAllText(path, Report(swept, gaps));
        Check.Eq(TestData.Released.All().Count(), swept.Count, "every released card is played");
        Check.True(swept.All(c => c.Matches > 0 && c.Finished == c.Matches), "a match did not reach its end: " + string.Join(", ", swept.Where(c => c.Finished != c.Matches).Select(c => c.Key)));
        var problems = KnownGap.Disagreements(gaps, KnownGap.Read(File.ReadAllText(Path.Combine(World.RepoRoot(), GapsPage))));
        Check.True(problems.IsEmpty, "the released cards and the list in " + GapsPage + " disagree:\n" + string.Join("\n", problems));
    }

    private static void CheckKnown()
    {
        var known = KnownGap.Read("# Page\n| G9 | cards as text | not read |\n\n" + KnownGap.Heading + "\n\n| Phase | Rule | What |\n| --- | --- | --- |\n| G1 | cards as text | select from hand |\n| G2 | no Battle Log line | CardTaken |\n\n## Next\n| G1 | wrong count | not read |\n");
        Check.Eq(2, known.Length); Check.Eq("cards as text: select from hand", known[0].Name);
        GameplayGap hand = new(GameplayCoverage.CardsAsText, "select from hand", "x"), taken = new(GameplayCoverage.NoLine, "CardTaken", "x"), deck = new(GameplayCoverage.CardsAsText, "select from deck", "Pikachu / Eevee");
        Check.True(KnownGap.Disagreements([hand, taken], known).IsEmpty, "found and listed agree");
        var extra = KnownGap.Disagreements([hand, taken, deck], known);
        Check.True(extra.Length == 1 && extra[0].Contains("select from deck") && extra[0].Contains("Pikachu / Eevee"), "a new gap is reported with a case");
        var gone = KnownGap.Disagreements([hand], known);
        Check.True(gone.Length == 1 && gone[0].Contains("CardTaken") && gone[0].Contains("take its row out"), "a fixed gap has to leave the list");
        Check.Throws<InvalidDataException>(() => KnownGap.Read(KnownGap.Heading + "\n| G1 | no such rule | x |\n"));
        Check.Throws<InvalidDataException>(() => KnownGap.Read(KnownGap.Heading + "\n| G1 | wrong count | x |\n| G1 | wrong count | x |\n"));
        Check.Throws<InvalidDataException>(() => KnownGap.Read("no such section"));
    }

    private static CardPresentation Card(string id, string key) => new(id, key, "Pikachu", key, "", null, 0, [], [], [], []);

    private static void CheckQuestions()
    {
        var model = Fixture.Model();
        ChoiceCandidatePresentation Pick(string id, string label, CardPresentation? card) => new(id, label, 1, null, card?.DefinitionKey) { Card = card, IsCardSelection = card != null };
        ChoicePresentation Select(string prompt, params ChoiceCandidatePresentation[] candidates) => new("c", ChoiceKindView.Select, prompt, 1, 1, [], [.. candidates], null) { Source = "Pikachu" };
        ChoicePresentation Options(ChoiceKindView kind, params string[] labels) => new("c", kind, "Choose 1", 1, 1, [.. labels.Select((l, i) => new ChoiceOptionPresentation("option" + i, l, null))], [], null) { Source = "Pikachu" };
        string[] Rules(ChoicePresentation english, ChoicePresentation spanish, params string[] places) =>
            [.. QuestionReader.Read(english, spanish, model, "asks", places, null).Gaps.Select(g => g.Rule).Distinct().Order(StringComparer.Ordinal)];

        // A deck search drawn as cards, worded in both languages, is sound.
        var search = new ChoicePresentation("c", ChoiceKindView.Instance, "Choose 1", 1, 1, [new("a", "Pikachu", null) { Card = Card("a", "X:1") }, new("b", "Pikachu", null) { Card = Card("b", "X:2") }], [], null) { Source = "Poké Ball" };
        Check.Seq([], Rules(search, search with { Prompt = "Elige 1" }, "deck"), "cards drawn as cards");
        Check.Seq([GameplayCoverage.EnglishQuestion], Rules(search, search, "deck"));
        foreach (string? empty in new[] { null, "", " " }) Check.Seq([GameplayCoverage.EnglishQuestion], Rules(search, search with { Prompt = empty }, "deck"), "an empty translation is no translation");
        Check.Seq([GameplayCoverage.NoQuestion], Rules(search with { Prompt = "" }, search with { Prompt = "" }, "deck"));
        Check.Seq([GameplayCoverage.NoSource], Rules(search with { Source = null }, search with { Prompt = "Elige 1" }, "deck"));
        // One Tool on two Pokémon is two answers: drawn as the same card, each has to say which Pokémon it is on.
        ChoiceCandidatePresentation Tool(string host, string? place) => Pick("tool:" + host + "/t", "Cape", Card(host + "/t", "X:3")) with { Place = place };
        var tools = Select("Choose 1", Tool("a", "Pikachu"), Tool("b", "Eevee")); var unplaced = Select("Choose 1", Tool("a", null), Tool("b", null));
        Check.Seq([], Rules(tools, tools with { Prompt = "Elige 1" }, "attached Tools"));
        Check.Seq([GameplayCoverage.SameAnswers], Rules(unplaced, unplaced with { Prompt = "Elige 1" }, "attached Tools"));
        // Cards that take a count are rows of text. Two prints of one name cannot be told apart there; two copies of one print are the same answer.
        var prints = Select("Choose 1", Pick("a", "Pikachu", Card("a", "X:1")), Pick("b", "Pikachu", Card("b", "X:2")) with { Limit = 2 });
        var copies = Select("Choose 1", Pick("a", "Pikachu", Card("a", "X:1")), Pick("b", "Pikachu", Card("b", "X:1")) with { Limit = 2 });
        Check.Seq([GameplayCoverage.CardsAsText, GameplayCoverage.SameAnswers], Rules(prints, prints with { Prompt = "Elige 1" }, "hand"));
        Check.Seq([GameplayCoverage.CardsAsText], Rules(copies, copies with { Prompt = "Elige 1" }, "hand"));
        // An option that is worded the same in both languages, one that shows an id, and a choice the client refuses.
        var modes = Options(ChoiceKindView.Mode, "Heal 20", "Draw");
        Check.Seq([GameplayCoverage.EnglishAnswer], Rules(modes, Options(ChoiceKindView.Mode, "Cura 20", "Draw") with { Prompt = "Elige 1" }));
        Check.Seq([GameplayCoverage.EnglishAnswer], Rules(modes, Options(ChoiceKindView.Mode, "Cura 20", " ") with { Prompt = "Elige 1" }), "nor is an empty answer");
        var raw = Options(ChoiceKindView.Attack, "option0", "Tackle");
        Check.Seq([GameplayCoverage.RawAnswer], Rules(raw, raw with { Prompt = "Elige 1" }));
        var broken = modes with { MinCount = 2, MaxCount = 1 };
        Check.Seq([GameplayCoverage.NotDrawn], Rules(broken, broken with { Prompt = "Elige 1" }));
        // Each pile the answers come from is its own gap.
        Check.Eq(2, QuestionReader.Read(copies, copies with { Prompt = "Elige 1" }, model, "asks", ["hand", "discard pile"], null).Gaps.Length);
    }

    private static void CheckCounts()
    {
        static ChoicePresentation Taking(int min, int max) => new("c", ChoiceKindView.Select, "Choose", min, max, [], [], null);
        static ChoicePrompt Exactly(int count) => ChoicePrompt.Of("prompt.choose.exactly", PromptArg.Number("count", count));
        Check.True(QuestionReader.CountProblem(Exactly(2), Taking(2, 2)) == null);
        Check.True(QuestionReader.CountProblem(Exactly(2), Taking(1, 1)) == null, "one card left to choose from: the question may still say two");
        Check.True(QuestionReader.CountProblem(Exactly(0), Taking(3, 3)) != null, "Nasty Notice: \"Choose 0\" takes three");
        Check.True(QuestionReader.CountProblem(Exactly(1), Taking(2, 2)) != null);
        static ChoicePrompt Range(int min, int max) => ChoicePrompt.Of("prompt.choose.range", PromptArg.Number("min", min), PromptArg.Number("max", max));
        Check.True(QuestionReader.CountProblem(Range(0, 3), Taking(0, 1)) == null);
        Check.True(QuestionReader.CountProblem(Range(0, 1), Taking(0, 3)) != null);
        Check.True(QuestionReader.CountProblem(null, Taking(1, 1)) == null && QuestionReader.CountProblem(ChoicePrompt.Of("prompt.bench"), Taking(1, 1)) == null);
        // The client's own count line, slots and "Select none" come from the bounds.
        static ChoicePresentation Dividing(int min, int max, bool exact) => new("c", ChoiceKindView.Distribute, "Divide 2", min, max, [], [], new AllocationView(2, null, exact));
        Check.True(QuestionReader.ShownCountProblem(Dividing(0, 2, exact: true)) != null, "none of it is not an answer to an exact division");
        Check.True(QuestionReader.ShownCountProblem(Dividing(2, 2, exact: true)) == null && QuestionReader.ShownCountProblem(Dividing(0, 2, exact: false)) == null);
        static ChoicePresentation Ordering(int min, int max) => new("c", ChoiceKindView.Order, "Arrange", min, max, [new("a", "A", null), new("b", "B", null)], [], null);
        Check.True(QuestionReader.ShownCountProblem(Ordering(0, 0)) != null && QuestionReader.ShownCountProblem(Ordering(2, 2)) == null);
    }

    private static void CheckSpanish()
    {
        static LocalizedText Text(string en, string? es) => new(es == null ? new Dictionary<string, string> { ["en"] = en } : new Dictionary<string, string> { ["en"] = en, ["es"] = es });
        static CardDefinition Card(LocalizedText? name, string? attack, string? text) => new()
        {
            Id = "T-1", Name = "Pikachu", CardType = CardType.Pokemon, DisplayName = name,
            Pokemon = new PokemonDefinition { Hp = 60, Types = ["lightning"], Attacks = [new AttackDefinition { Id = "gnaw", Name = Text("Gnaw", attack), Text = Text("Draw a card.", text), Cost = ["lightning"] }] },
        };
        Check.Seq([], GameplayCoverage.EnglishOnly(Card(Text("Pikachu", "Pikachu"), "Roer", "Roba 1 carta.")));
        Check.Seq(["name", "attack gnaw name", "attack gnaw text"], GameplayCoverage.EnglishOnly(Card(null, "", null)));
    }

    private static void CheckRepeatable()
    {
        // Played alone and after others: neither the order nor the thread may matter.
        foreach (string key in new[] { "B2B:B2B-065", "A3:A3-144", "B4A:B4A-051" })
        {
            var card = TestData.Released.Get(key);
            CardCoverage first = GameplayCoverage.Cover(card), swept = GameplayCoverage.Released.First(c => c.Key == key);
            Check.Eq(swept.Decisions, first.Decisions, key);
            Check.Seq(swept.Gaps.Keys.Order(StringComparer.Ordinal), first.Gaps.Keys.Order(StringComparer.Ordinal), key);
            Check.True(swept.Seen.SetEquals(first.Seen), key + ": the same questions");
        }
    }

    private static class Fixture
    {
        /// <summary>A table with nothing on it, so nothing on offer is in play or in the hand.</summary>
        public static BattlefieldPresentation Model() => PocketEngine.App.PreparedMatchCatalog.Load([], File.ReadAllText(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json")),
            new Dictionary<string, string>()).EmptyTable([System.Globalization.CultureInfo.GetCultureInfo("en")])[0];
    }

    private static string Report(IReadOnlyList<CardCoverage> swept, IReadOnlyList<GameplayGap> gaps)
    {
        var text = new StringBuilder();
        text.Append($"Gameplay coverage: {swept.Count} released cards, {swept.Sum(c => c.Matches)} matches, {swept.Sum(c => c.Tables)} prepared tables, {swept.Sum(c => c.Decisions)} decisions\n\n");
        text.Append("Questions\nkind\tanswers from\tdrawn\trows of text\ttold apart\tEnglish\tSpanish\tcards that ask it\n");
        var asking = swept.SelectMany(c => c.Asked.Select(q => (q, c.Key))).ToLookup(x => x.q, x => x.Key);
        foreach (var q in swept.SelectMany(c => c.Seen).Distinct().OrderBy(q => q.Kind).ThenBy(q => q.English, StringComparer.Ordinal).ThenBy(q => q.From, StringComparer.Ordinal).ThenBy(q => q.ToldApart))
            text.Append($"{QuestionReader.Kind(q.Kind)}\t{q.From}\t{q.Drawn?.ToString() ?? "not drawn"}\t{(q.AsText ? "yes" : "no")}\t{(q.ToldApart ? "yes" : "no")}\t{q.English}\t{q.Spanish}\t{string.Join(", ", asking[q])}\n");
        text.Append("\nGaps\nrule\twhat\tfor example\n");
        foreach (var gap in gaps) text.Append($"{gap.Rule}\t{gap.What}\t{gap.Detail}\n");
        return text.ToString();
    }
}

/// <summary>
/// The gaps that are known, read from the table under "The exact list" in gameplay-gaps.md: the only list. A gap that is not in it fails the check, and so does
/// a row that is no longer true, so a fix takes its row away.
/// </summary>
internal sealed record KnownGap(string Phase, string Rule, string What)
{
    public string Name => Rule + ": " + What;
    public const string Heading = "## The exact list";

    public static ImmutableArray<KnownGap> Read(string markdown)
    {
        markdown = markdown.ReplaceLineEndings("\n");
        int at = markdown.IndexOf(Heading, StringComparison.Ordinal);
        if (at < 0) throw new InvalidDataException("gameplay-gaps.md has no section \"" + Heading + "\".");
        string section = markdown[(at + Heading.Length)..];
        int end = section.IndexOf("\n#", StringComparison.Ordinal);
        if (end >= 0) section = section[..end];
        var known = ImmutableArray.CreateBuilder<KnownGap>();
        foreach (string line in section.Split('\n').Where(l => l.StartsWith("| ", StringComparison.Ordinal) && !l.StartsWith("| Phase", StringComparison.Ordinal) && !l.StartsWith("| ---", StringComparison.Ordinal)))
        {
            string[] cells = [.. line.Trim().Trim('|').Split('|').Select(c => c.Trim())];
            if (cells.Length != 3) throw new InvalidDataException("A row of the known gaps needs three cells: " + line);
            if (!GameplayCoverage.Rules.Contains(cells[1])) throw new InvalidDataException("No such rule: " + line);
            var row = new KnownGap(cells[0], cells[1], cells[2]);
            if (known.Any(k => k.Name == row.Name)) throw new InvalidDataException("Listed twice: " + line);
            known.Add(row);
        }
        return known.ToImmutable();
    }

    public static ImmutableArray<string> Disagreements(IEnumerable<GameplayGap> found, IReadOnlyList<KnownGap> known)
    {
        var gaps = found.DistinctBy(g => g.Name).ToDictionary(g => g.Name, StringComparer.Ordinal);
        var rows = known.Select(k => k.Name).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. gaps.Values.Where(g => !rows.Contains(g.Name)).Select(g => $"new: {g.Name}, for example: {g.Detail}\n    as a row: | {PhaseOf(g.Rule)} | {g.Rule} | {g.What} |"),
            .. known.Where(k => !gaps.ContainsKey(k.Name)).Select(k => $"no longer found: {k.Name}. If it is fixed, take its row out of gameplay-gaps.md."),
        ];
    }

    private static string PhaseOf(string rule) => rule is GameplayCoverage.NoLine or GameplayCoverage.CardsNotShown ? "G2" : rule == GameplayCoverage.NotReached ? "–" : "G1";
}
