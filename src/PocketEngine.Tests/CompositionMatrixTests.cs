using System.Reflection;
using System.Text;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// THE COMPOSITION MATRIX (Milestone 3, plan step 2.1; docs/composition-matrix.md is rendered from this file).
/// Rows are the places an effect can READ an earlier result (`target`, `destination`, a MoveEnergy `source`, `amount`, `coins`, `pool`, `per`, a condition's `subject` / `value` /
/// `ran` / `selected` / `resultCount` / `triggered`, and a canonical query's `selectedBy`); columns are the situations that change what a read sees (it follows the producer directly, after a pause, after
/// a save and load at that pause, the producer was skipped by its own condition, the Pokemon it refers to has since been Knocked Out, the reader sits inside a coin-flip branch, the producer sits inside
/// a branch the reader is outside of). Every cell is one of: TESTED (the grid RUNS it: builds the effect list, plays it, and compares what the read saw with the value written here), REJECTED (the loader
/// refuses it, naming the register row of docs/unsupported-patterns.md; the grid checks the refusal), or N/A (with the reason). A cell that is none of these cannot exist: the grid is a table of values,
/// and a read site the effect schema gains without a row here fails <see cref="RegisterAll"/>.
/// </summary>
public static class CompositionMatrixTests
{
    public enum Sit { Direct, AfterPause, AfterSaveLoad, ProducerSkipped, ReferentStale, InsideBranch, ProducerInBranch }

    private static readonly Dictionary<Sit, string> SitName = new()
    {
        [Sit.Direct] = "direct", [Sit.AfterPause] = "after a pause", [Sit.AfterSaveLoad] = "after save/load at the pause", [Sit.ProducerSkipped] = "producer skipped",
        [Sit.ReferentStale] = "referent Knocked Out", [Sit.InsideBranch] = "reader inside a branch", [Sit.ProducerInBranch] = "producer inside a branch",
    };

    /// <summary>What a cell says. Tested cells carry the number the read must lead to; rejected cells name the register row and the message fragment; N/A cells say why.</summary>
    private sealed record Cell(int? Expect = null, string? Reject = null, string? RejectFragment = null, string? Why = null)
    {
        public static Cell T(int expect) => new(Expect: expect);
        public static Cell R(string row, string fragment) => new(Reject: row, RejectFragment: fragment);
        public static Cell NA(string why) => new(Why: why);
    }

    private sealed record Site(string Name, string Fields, string Reads, string Producer, string Reader, Func<World, int> Observe, string? StaleMaker, Dictionary<Sit, Cell> Cells);

    private const string Failing = ""","condition":[{"subject":"activeSelf","check":"energyAttached","operator":">=","value":99}]""";
    /// <summary>Asks the player which card to take from the deck (all three are the same card, but the engine still asks); the card goes to the hand.</summary>
    private const string Pauser = """{"type":"Search","count":1,"destination":"hand"}""";
    private const string DamageF = """{"type":"Damage","id":"p","amount":10,"target":"activeOpponent"§}""";
    private const string DrawOne = """{"type":"Draw","id":"p","amount":1,"target":"self"§}""";
    private const string HealSelf = """{"type":"Heal","id":"p","amount":0,"target":"activeSelf"§}""";
    private const string HealBench = """{"type":"Heal","id":"p","amount":0,"target":"benchSelf"§}""";
    private const string CoinFlip = """{"type":"FlipCoins","id":"p","coins":1§}""";
    private const string KillRef = """{"type":"Damage","amount":999,"target":{"ref":"p","of":"target"}}""";

    private static int Foe(World w) => w.P2.AllBoardPokemon().Sum(c => c.Damage);
    private static int Fire(CardInstance c) => c.AttachedEnergy.Count(e => e == "fire");

    private static Dictionary<Sit, Cell> Standard(int direct, int skipped, int? stale, string staleWhy, string? branchReject = null, string? branchFragment = null, int? branchExpect = null, int? pauseExpect = null) => new()
    {
        [Sit.Direct] = Cell.T(direct), [Sit.AfterPause] = Cell.T(pauseExpect ?? direct), [Sit.AfterSaveLoad] = Cell.T(pauseExpect ?? direct), [Sit.ProducerSkipped] = Cell.T(skipped),
        [Sit.ReferentStale] = stale is { } s ? Cell.T(s) : Cell.NA(staleWhy),
        [Sit.InsideBranch] = branchReject != null ? Cell.R(branchReject, branchFragment!) : Cell.T(branchExpect ?? direct),
        [Sit.ProducerInBranch] = Cell.R("U07", "not defined earlier in scope"),
    };

    private const string NoStaleNumber = "a number cannot go stale: the Pokemon that produced it is not part of what is read";
    private const string NoStaleVerdict = "a verdict cannot go stale: it is about a coin flip, not a Pokemon";

    private static readonly Site[] Sites =
    {
        new("target", "Target", "Targets", DamageF, """{"type":"Damage","amount":5,"target":{"ref":"p","of":"target"}}""", Foe, KillRef,
            Standard(direct: 15, skipped: 0, stale: 0, staleWhy: "")),
        new("destination", "Destination", "Targets", HealBench, """{"type":"MoveEnergy","source":"activeSelf","destination":{"ref":"p","of":"target"},"energyType":"fire","amount":1}""", w => 2 - Fire(w.P1.Active!), KillRef,
            Standard(direct: 1, skipped: 0, stale: 0, staleWhy: "")),
        new("source (MoveEnergy)", "Source", "Targets", HealSelf, """{"type":"MoveEnergy","source":{"ref":"p","of":"target"},"destination":"benchSelf","energyType":"fire","amount":1}""", w => w.P1.Bench.Sum(Fire), KillRef,
            Standard(direct: 1, skipped: 0, stale: 0, staleWhy: "", branchReject: "U01", branchFragment: "inside a FlipCoins branch")),
        new("condition `subject`", "Condition", "Targets", DamageF, """{"type":"Damage","amount":7,"target":"activeOpponent","condition":[{"subject":{"ref":"p"},"check":"damage","operator":">=","value":10}]}""", Foe, KillRef,
            Standard(direct: 17, skipped: 0, stale: 0, staleWhy: "")),
        new("query `selectedBy`", "Target", "Targets", DamageF, """{"type":"Damage","amount":5,"target":{"query":{"entity":"pokemon","zone":{"location":"active"},"owner":"opponent","relationships":[{"type":"selectedBy","ref":"p"}]},"selection":{"cardinality":{"mode":"all"}}}}""", Foe, KillRef,
            Standard(direct: 15, skipped: 0, stale: 0, staleWhy: "")),
        new("`amount`", "Amount", "Count", DrawOne, """{"type":"Heal","amount":{"ref":"p","of":"count"},"target":"activeSelf"}""", w => 40 - w.P1.Active!.Damage, null,
            Standard(direct: 1, skipped: 0, stale: null, staleWhy: NoStaleNumber)),
        new("`coins`", "Coins", "Count", DrawOne, """{"type":"FlipCoins","coins":{"ref":"p","of":"count"}}""", w => 5 - w.Rng.Coins.Count, null,
            Standard(direct: 1, skipped: 0, stale: null, staleWhy: NoStaleNumber, branchExpect: 2)),
        new("`pool`", "Pool", "Count", DrawOne, """{"type":"AttachEnergy","target":"activeSelf","energyType":"water","source":"energyZone","distribution":"playerChoice","pool":{"ref":"p","of":"count"}}""", w => w.P1.Active!.AttachedEnergy.Count(e => e == "water"), null,
            Standard(direct: 1, skipped: 0, stale: null, staleWhy: NoStaleNumber, branchReject: "U01", branchFragment: "inside a FlipCoins branch")),
        new("`per`", "Per", "Count", DrawOne, """{"type":"Draw","amount":1,"target":"self","per":{"ref":"p","of":"count"}}""", w => w.P1.Hand.Count, null,
            Standard(direct: 2, skipped: 0, stale: null, staleWhy: NoStaleNumber, pauseExpect: 3)),
        new("condition `value`", "Condition", "Count", DrawOne, """{"type":"Damage","amount":10,"target":"activeOpponent","condition":[{"subject":"benchSelf","check":"energyAttached","operator":"==","value":{"ref":"p","of":"count"}}]}""", Foe, null,
            Standard(direct: 10, skipped: 0, stale: null, staleWhy: NoStaleNumber)),
        new("`resultCount`", "Condition", "Count", DrawOne, """{"type":"Damage","amount":10,"target":"activeOpponent","condition":[{"check":"resultCount","ref":"p","operator":">=","value":1}]}""", Foe, null,
            Standard(direct: 10, skipped: 0, stale: null, staleWhy: NoStaleNumber)),
        new("`triggered`", "Condition", "Verdict", CoinFlip, """{"type":"Damage","amount":10,"target":"activeOpponent","condition":[{"check":"triggered","ref":"p"}]}""", Foe, null,
            Standard(direct: 10, skipped: 0, stale: null, staleWhy: NoStaleVerdict)),
        new("`ran`", "Condition", "(any)", DamageF, """{"type":"Damage","amount":10,"target":"activeOpponent","condition":[{"check":"ran","ref":"p"}]}""", Foe, KillRef,
            Standard(direct: 20, skipped: 0, stale: 10, staleWhy: "")),
        new("`selected`", "Condition", "Targets", DamageF, """{"type":"Damage","amount":10,"target":"activeOpponent","condition":[{"check":"selected","ref":"p"}]}""", Foe, KillRef,
            Standard(direct: 20, skipped: 0, stale: 0, staleWhy: "")),
    };

    /// <summary>EffectData members that can hold a reference, and the site rows above that read through them. A new member of a reference-holding type must be added here, with a row or a reason.</summary>
    private static readonly Dictionary<string, string> NotARead = new()
    {
        ["AppliesWhen"] = "a passive's own condition: results are never in scope there, so a reference is refused at load (unsupported-patterns U11, proved for passives, Stadiums, a Reaction's condition and appliesWhen)",
    };

    private static World Build(string effects)
    {
        var json = $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } } ] }""";
        var path = Path.GetTempFileName(); File.WriteAllText(path, json);
        try
        {
            var w = new World(db => db.LoadSetFile(path));
            var a = w.Put("p1", "Fire", "active", "fire", "fire"); a.Damage = 40; w.Put("p1", "Water", "bench", "water");
            w.Put("p2", "Big", "active"); w.Put("p2", "Water", "bench");
            for (var i = 0; i < 3; i++) w.P1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p1"));
            for (var i = 0; i < 5; i++) w.Rng.Coins.Enqueue(true);
            return w;
        }
        finally { File.Delete(path); }
    }

    private static string? LoadError(string effects)
    {
        var json = $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } } ] }""";
        var path = Path.GetTempFileName(); File.WriteAllText(path, json);
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    private static PlayerAction PlayProbe(World w)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == "Probe").Key, "p1");
        w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
        return new PlayTrainerAction("p1", c.InstanceId);
    }

    /// <summary>The effect list a situation plays, or null when the situation is about the loader only.</summary>
    private static string ListFor(Site s, Sit sit)
    {
        string producer = s.Producer.Replace("§", sit == Sit.ProducerSkipped ? Failing : "");
        return sit switch
        {
            Sit.AfterPause or Sit.AfterSaveLoad => $"{producer},{Pauser},{s.Reader}",
            Sit.ReferentStale => $"{producer},{s.StaleMaker},{s.Reader}",
            Sit.InsideBranch => $"{producer},{{\"type\":\"FlipCoins\",\"coins\":1,\"onHeads\":[{s.Reader}]}}",
            Sit.ProducerInBranch => $"{{\"type\":\"FlipCoins\",\"coins\":1,\"onHeads\":[{producer}]}},{s.Reader}",
            _ => $"{producer},{s.Reader}",
        };
    }

    private static int Run(Site s, Sit sit)
    {
        var w = Build(ListFor(s, sit));
        w.Engine.Act(PlayProbe(w));
        if (sit is Sit.AfterPause or Sit.AfterSaveLoad)
        {
            Assert.True(w.S.PendingChoice != null, "the Search question is pending");
            if (sit == Sit.AfterSaveLoad) { var loaded = Build(ListFor(s, sit)); loaded.Engine.Load(w.Engine.Save()); w = loaded; Assert.True(w.S.PendingChoice != null, "still pending after Load"); }
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(w.S.PendingChoice!.ContextId, w.S.PendingChoice.Candidates.Take(1))));
        }
        Assert.True(w.S.PendingChoice == null, $"{s.Name}/{SitName[sit]}: nothing else asks");
        return s.Observe(w);
    }

    public static void RegisterAll()
    {
        foreach (var site in Sites)
            foreach (var sit in Enum.GetValues<Sit>())
            {
                var cell = site.Cells[sit];
                if (cell.Expect is { } expect)
                    Test($"matrix: {site.Name} - {SitName[sit]}: the read sees {expect}", () => Assert.Equal(expect, Run(site, sit), $"{site.Name} / {SitName[sit]}"));
                else if (cell.Reject is { } row)
                    Test($"matrix: {site.Name} - {SitName[sit]}: refused at load ({row})", () =>
                    {
                        var message = LoadError(ListFor(site, sit));
                        Assert.True(message != null, "the loader accepted it: " + ListFor(site, sit));
                        Assert.True(message!.Contains(cell.RejectFragment!), $"expected '{cell.RejectFragment}' in: {message}");
                    });
            }

        Test("matrix: every cell is tested, refused (naming a register row that exists) or explained", () =>
        {
            var page = File.ReadAllText(Path.Combine(World.RepoRoot(), "docs", "cards", "unsupported-patterns.md"));
            foreach (var site in Sites)
            {
                Assert.True(site.Cells.Keys.ToHashSet().SetEquals(Enum.GetValues<Sit>()), $"{site.Name}: a cell is missing");
                foreach (var (sit, cell) in site.Cells)
                {
                    Assert.True((cell.Expect != null ? 1 : 0) + (cell.Reject != null ? 1 : 0) + (cell.Why != null ? 1 : 0) == 1, $"{site.Name}/{sit}: exactly one of tested, refused or N/A");
                    if (cell.Reject != null) Assert.True(page.Contains($"| {cell.Reject} |"), $"{site.Name}/{sit}: register row {cell.Reject} is not on docs/unsupported-patterns.md");
                    if (cell.Why != null) Assert.True(cell.Why.Length > 10, $"{site.Name}/{sit}: N/A needs a reason");
                }
            }
        });

        Test("matrix: every member of EffectData that can hold a reference is a row's read, or explained", () =>
        {
            var holders = new[] { typeof(EffectTarget), typeof(NumberOrKeyword), typeof(EffectPer), typeof(List<EffectCondition>) };
            var members = typeof(EffectData).GetProperties().Where(p => holders.Contains(Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType)).Select(p => p.Name).ToHashSet();
            members.Add("Source"); // a string that may be written as a reference (MoveEnergy)
            var read = Sites.SelectMany(s => s.Fields.Split(',').Select(f => f.Trim())).ToHashSet();
            var unclassified = members.Where(m => !read.Contains(m) && !NotARead.ContainsKey(m)).ToList();
            Assert.True(unclassified.Count == 0, "EffectData members that can hold a reference and are in no matrix row: " + string.Join(", ", unclassified) + " (add a row to CompositionMatrixTests.Sites, or explain in NotARead)");
            var stale = NotARead.Keys.Where(k => !members.Contains(k)).ToList();
            Assert.True(stale.Count == 0, "NotARead lists members that are not reference-holding: " + string.Join(", ", stale));
        });

        Test("matrix: every site's reader is seen as a read by EffectReferences (the loader and the attack planner will see it)", () =>
        {
            foreach (var site in Sites)
            {
                var effects = Build($"{site.Producer.Replace("§", "")},{site.Reader}").Db.All().First(d => d.Name == "Probe").Trainer!.Effects;
                Assert.True(EffectReferences.Of(effects![1]).Contains("p"), $"{site.Name}: EffectReferences does not report the read");
            }
        });

        Test("matrix: docs/composition-matrix.md is the one this grid renders (POCKET_UPDATE_DOCS=1 rewrites it)", () =>
        {
            var path = Path.Combine(World.RepoRoot(), "docs", "engine", "composition-matrix.md");
            var rendered = Render();
            if (Environment.GetEnvironmentVariable("POCKET_UPDATE_DOCS") == "1") { File.WriteAllText(path, rendered); return; }
            Assert.True(File.Exists(path), "docs/composition-matrix.md exists (POCKET_UPDATE_DOCS=1 writes it)");
            Assert.True(File.ReadAllText(path).ReplaceLineEndings("\n") == rendered, "docs/composition-matrix.md is stale: run the tests with POCKET_UPDATE_DOCS=1 and commit it");
        });
    }

    private static string Render()
    {
        var sb = new StringBuilder();
        sb.Append("# Composition matrix: what a read of an earlier result sees\n\n");
        sb.Append("Generated from `CompositionMatrixTests` (`POCKET_UPDATE_DOCS=1` rewrites it; a test fails when it is stale). Rows are the places an effect can read the result of an earlier effect (its `id`); columns are the situations that change what the read sees. ");
        sb.Append("Every cell is **run** by the test suite, or refused by the loader (and the refusal is checked), or explained: there is no cell nobody has looked at.\n\n");
        sb.Append("In a cell, a number is what the read led to in the scenario the test plays (see the test for the effect list). The numbers are the point: they are what a read of a skipped or stale result *does*, so ");
        sb.Append("`0` under \"producer skipped\" means the reader found nothing and did nothing, and `20` against `10` under \"referent Knocked Out\" for `ran` means the Knocked Out Pokemon does not change that the producer ran.\n\n");
        sb.Append("| Reads | Through | Kind | " + string.Join(" | ", Enum.GetValues<Sit>().Select(s => SitName[s])) + " |\n|---|---|---|" + string.Concat(Enum.GetValues<Sit>().Select(_ => "---|")) + "\n");
        foreach (var site in Sites)
            sb.Append($"| {site.Name} | `{site.Fields}` | {site.Reads} | " + string.Join(" | ", Enum.GetValues<Sit>().Select(sit =>
            {
                var c = site.Cells[sit];
                return c.Expect is { } e ? e.ToString() : c.Reject is { } r ? $"refused ({r})" : "n/a";
            })) + " |\n");
        sb.Append("\n**Reading the table.** Kinds: `Targets` (a selection: Pokemon), `Count` (a number), `Verdict` (a coin flip came up heads), `(any)` (`ran` only asks whether the effect ran).\n\n");
        sb.Append("**Not applicable, and why.**\n\n");
        foreach (var why in Sites.SelectMany(s => s.Cells.Values).Where(c => c.Why != null).Select(c => c.Why!).Distinct())
            sb.Append($"* n/a: {why}\n");
        sb.Append("\n**Refused cells.** \"Producer inside a branch\": an `id` produced inside `onHeads` / `onTails` / `perHeads` is visible only inside that branch (unsupported-patterns U07), so reading it afterwards is refused at load. ");
        sb.Append("A reader inside a branch that CAN ask a player to choose is refused for a different reason (U01): a MoveEnergy whose `source` is a reference and a divided AttachEnergy can ask, so they are refused there even though in this scenario they would not have needed to. Read their result before the flip and link it with `id`/`ref` instead.\n\n");
        sb.Append("**Not a row.** A reference in a passive's `appliesWhen` is not a read: no results exist there, and a reference is refused at load (U11). Anything else in `EffectData` that can hold a reference must be a row, and the test fails until it is.\n");
        return sb.ToString();
    }
}
