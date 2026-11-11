using System.Text.Json;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// A save is only meaningful against the rules, cards and random-number algorithm it was made with. Every save carries their identity (schema version, ruleset id
/// and hash, card-database id and hash, RNG algorithm and version); loading under any other identity is refused, naming every difference, and a refused load
/// touches nothing.
/// </summary>
public static class SaveCompatTests
{
    private static string CardsDir => Path.Combine(World.RepoRoot(), "data", "cards");
    private static string RulesetPath => Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v1.json");

    /// <summary>An IRandomProvider that is a real Rng wearing another name or version.</summary>
    private sealed class DisguisedRng : IRandomProvider
    {
        private readonly Rng _inner;
        public DisguisedRng(string algorithm, int version, long seed = 1) { _inner = new Rng(seed); Algorithm = algorithm; AlgorithmVersion = version; }
        public string Algorithm { get; }
        public int AlgorithmVersion { get; }
        public double Next() => _inner.Next();
        public int IntRange(int m) => _inner.IntRange(m);
        public bool Chance(double p) => _inner.Chance(p);
        public List<T> Shuffle<T>(IReadOnlyList<T> s) => _inner.Shuffle(s);
        public T Pick<T>(IReadOnlyList<T> s) => _inner.Pick(s);
        public string Snapshot() => _inner.Snapshot();
        public void Restore(string snapshot) => _inner.Restore(snapshot);
        public IRandomProvider Fork() { var c = new DisguisedRng(Algorithm, AlgorithmVersion); c.Restore(Snapshot()); return c; }
    }

    private static RulesEngine NewEngine(Ruleset? ruleset = null, CardDatabase? db = null, IRandomProvider? rng = null) =>
        new(ruleset ?? Ruleset.LoadFromFile(RulesetPath), db ?? CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress), new EventBus(), rng ?? new Rng(7)) { VerifyInvariants = true, AllowScenarios = true };

    /// <summary>An engine with a started game (both sides set up) and its save.</summary>
    private static (RulesEngine Engine, string Save) Saved()
    {
        var engine = NewEngine(); var db = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress);
        var deck = Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).First();
        var state = engine.StartGameState("g", new() { new("A", deck.EnergyTypes, deck.Resolve(db)), new("B", deck.EnergyTypes, deck.Resolve(db)) }, 7);
        foreach (var id in new[] { "A", "B" })
            engine.PerformAction(new Ai.HeuristicAgent(id, db, new Rng(3), engine).DecideSetup(state));
        return (engine, engine.Save());
    }

    private static SaveIncompatibleException Refused(RulesEngine into, string save)
    {
        var before = into.HasGame ? into.Save() : null; // an engine that has no game yet has nothing to save: a refused load must leave it without one
        var ex = Check.Throws<SaveIncompatibleException>(() => into.Load(save));
        Check.Eq(before, into.HasGame ? into.Save() : null, "a refused load leaves the game in the engine exactly as it was");
        return ex;
    }

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- what a save says about itself
        yield return ("Save header: schema version, ruleset, card database and RNG identity are in every save", () =>
        {
            var (engine, save) = Saved();
            var h = SaveHeader.Read(save);
            Check.Eq(SaveGame.CurrentVersion, h.Version);
            var c = h.Compatibility!;
            Check.Eq("pocket-v1", c.RulesetId);
            Check.Eq(64, c.RulesetHash.Length); Check.Eq(64, c.CardDbHash.Length);
            Check.True(c.CardDbId.Contains("@"), "the card database id names sets and versions: " + c.CardDbId);
            Check.Eq("mulberry32", c.RngAlgorithm); Check.Eq(1, c.RngVersion);
            Check.Eq("g", h.GameId); Check.Eq("in_progress", h.Status);
            Check.Eq(c, engine.CurrentCompatibility());
        });

        yield return ("Save header: readable without an engine; text that is not a save is refused", () =>
        {
            foreach (var junk in new[] { "", "not json", "[]", "{}", "{\"Version\":\"two\"}", "{\"Version\":4.5}", "{\"Version\":2147483648}", "null" })
                Check.Throws<InvalidDataException>(() => SaveHeader.Read(junk));
        });

        // ---------------------------------------------------------------- identity of data
        yield return ("Identity: the same data loaded twice has the same ruleset and card-database identity", () =>
        {
            Check.Eq(Ruleset.LoadFromFile(RulesetPath).Identity, Ruleset.LoadFromFile(RulesetPath).Identity);
            Check.Eq(CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress).Identity, CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress).Identity);
        });

        yield return ("Identity: the ruleset hash is of the rules - not whitespace, key order, or the display text", () =>
        {
            var original = Ruleset.LoadFromFile(RulesetPath);
            var doc = JsonDocument.Parse(File.ReadAllText(RulesetPath));
            var reindented = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
            var tmp = Path.Combine(Path.GetTempPath(), $"ruleset-{Guid.NewGuid():N}.json"); File.WriteAllText(tmp, reindented);
            try { Check.Eq(original.Identity, Ruleset.LoadFromFile(tmp).Identity); } finally { File.Delete(tmp); }

            var renamed = Ruleset.LoadFromFile(RulesetPath); renamed.DisplayName = "Something else"; renamed.Description = "Reworded";
            Check.Eq(original.Identity, renamed.Identity);
        });

        yield return ("Identity: pocket-v1 hashes to the value saves were written under - a rule added later with its default must not change it", () =>
        {
            Check.Eq("e73a9b1e296cf20f2ed7d8534eb817ec86fb8b3feecede50bfb37a85b057e286", Ruleset.LoadFromFile(RulesetPath).Identity.Hash);
            var r = Ruleset.LoadFromFile(RulesetPath);
            r.Turn.CanEvolveSameTurnPlaced = true;
            Check.True(r.Identity.Hash != Ruleset.LoadFromFile(RulesetPath).Identity.Hash, "a non-default evolve rule is part of the identity");
        });

        yield return ("Identity: any rule changes the ruleset hash (and its id when the id changes)", () =>
        {
            var baseline = Ruleset.LoadFromFile(RulesetPath).Identity;
            var edits = new Action<Ruleset>[]
            {
                r => r.Board.BenchSize += 1, r => r.Win.PointsToWin += 1, r => r.Deck.MaxCopiesPerCard += 1, r => r.Deck.StartingHandSize += 1,
                r => r.Win.MillingIsLoss = !r.Win.MillingIsLoss, r => r.StatusConditions.ClearOnBench = !r.StatusConditions.ClearOnBench,
            };
            foreach (var edit in edits) { var r = Ruleset.LoadFromFile(RulesetPath); edit(r); Check.True(r.Identity.Hash != baseline.Hash, "an edited rule must change the hash"); Check.Eq(baseline.Id, r.Identity.Id); }
            var renamedId = Ruleset.LoadFromFile(RulesetPath); renamedId.RulesetId = "pocket-v2";
            Check.Eq("pocket-v2", renamedId.Identity.Id);
        });

        yield return ("Identity: any card change, or an added set, changes the card-database identity", () =>
        {
            var baseline = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress).Identity;
            var pokemon = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress); var card = pokemon.All().First(d => d.Pokemon != null); Tamper.Set(card.Pokemon!, "Hp", card.Pokemon!.Hp + 10);
            Check.True(pokemon.Identity.Hash != baseline.Hash, "HP edit");
            Check.Eq(baseline.Id, pokemon.Identity.Id);

            var attack = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress); Tamper.Set(attack.All().First(d => d.Pokemon?.Attacks.Count > 0).Pokemon!.Attacks[0], "Damage", 999);
            Check.True(attack.Identity.Hash != baseline.Hash, "attack damage edit");

            var withSet = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress).Add(Mon("Extra", "fire", 50));
            Check.True(withSet.Identity.Id != baseline.Id, "an extra set changes the id: " + withSet.Identity.Id);
            Check.True(withSet.Identity.Hash != baseline.Hash);
        });

        yield return ("Identity: the card-database hash does not depend on the order cards were loaded in", () =>
        {
            var one = new CardDatabase().Add(Mon("A", "fire", 50)).Add(Mon("B", "water", 60));
            var two = new CardDatabase().Add(Mon("B", "water", 60)).Add(Mon("A", "fire", 50));
            // both add into one set "t", the second Add re-registers it at the same version
            Check.Eq(one.Identity, two.Identity);
        });

        yield return ("Identity: loading one set at two versions is refused", () =>
        {
            var db = new CardDatabase();
            db.LoadSet(new CardSetFile { SetId = "s", SetVersion = 1, Cards = { Mon("A", "fire", 50) } });
            Check.Throws<InvalidDataException>(() => db.LoadSet(new CardSetFile { SetId = "s", SetVersion = 2, Cards = { Mon("B", "fire", 50) } }));
        });

        // ---------------------------------------------------------------- loading
        yield return ("Load: a save loads into an engine with the same rules, cards and RNG algorithm", () =>
        {
            var (_, save) = Saved();
            var other = NewEngine(); other.Load(save);
            Check.Eq(save, other.Save());
        });

        yield return ("Load: a save from another ruleset id is refused, by name", () =>
        {
            var (_, save) = Saved();
            var r = Ruleset.LoadFromFile(RulesetPath); r.RulesetId = "pocket-v2";
            var ex = Refused(NewEngine(r), save);
            Check.True(ex.Differences.Single().Contains("pocket-v1") && ex.Differences.Single().Contains("pocket-v2"), ex.Message);
        });

        yield return ("Load: a save made under changed rules (same id) is refused", () =>
        {
            var (_, save) = Saved();
            var r = Ruleset.LoadFromFile(RulesetPath); r.Board.BenchSize = 4;
            var ex = Refused(NewEngine(r), save);
            Check.True(ex.Differences.Single().Contains("its rules changed"), ex.Message);
        });

        yield return ("Load: a save made with different cards is refused", () =>
        {
            var (_, save) = Saved();
            var changed = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress); { var pk = changed.All().First(d => d.Pokemon != null).Pokemon!; Tamper.Set(pk, "Hp", pk.Hp + 10); }
            Check.True(Refused(NewEngine(db: changed), save).Differences.Single().Contains("a card changed"));
            var extra = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress).Add(Mon("Extra", "fire", 50));
            Check.True(Refused(NewEngine(db: extra), save).Differences.Single().Contains("card database"));
        });

        yield return ("Load: a save from another RNG algorithm or version is refused", () =>
        {
            var (_, save) = Saved();
            var other = Refused(NewEngine(rng: new DisguisedRng("xoshiro", 1)), save);
            Check.True(other.Differences.Single().Contains("mulberry32") && other.Differences.Single().Contains("xoshiro"), other.Message);
            var newer = Refused(NewEngine(rng: new DisguisedRng("mulberry32", 2)), save);
            Check.True(newer.Differences.Single().Contains("version 1") && newer.Differences.Single().Contains("version 2"), newer.Message);
            Check.Throws<SaveIncompatibleException>(() => NewEngine(rng: new ScriptedRng()).Load(save));
        });

        yield return ("Load: every difference is reported, not only the first", () =>
        {
            var (_, save) = Saved();
            var r = Ruleset.LoadFromFile(RulesetPath); r.Win.PointsToWin += 1;
            var db = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress).Add(Mon("Extra", "fire", 50));
            var ex = Refused(NewEngine(r, db, new DisguisedRng("mulberry32", 9)), save);
            Check.Eq(3, ex.Differences.Count);
        });

        yield return ("Load: a save from another schema version is refused by name, older or newer", () =>
        {
            var (_, save) = Saved();
            var older = Refused(NewEngine(), save.Replace($"\"Version\":{SaveGame.CurrentVersion}", "\"Version\":1"));
            Check.True(older.Differences.Single().Contains("predates compatibility metadata"), older.Message);
            var v2 = Refused(NewEngine(), save.Replace($"\"Version\":{SaveGame.CurrentVersion}", "\"Version\":2"));
            Check.True(v2.Differences.Single().Contains("instance-level"), v2.Message);
            var newer = Refused(NewEngine(), save.Replace($"\"Version\":{SaveGame.CurrentVersion}", "\"Version\":99"));
            Check.True(newer.Differences.Single().Contains("newer engine"), newer.Message);
        });

        yield return ("Load: a version-1 save (no Compatibility section at all) is refused as too old, not as damaged", () =>
        {
            var (_, save) = Saved();
            using var doc = JsonDocument.Parse(save);
            var v1 = "{\"Version\":1,\"State\":" + doc.RootElement.GetProperty("State").GetRawText() + ",\"RngState\":\"1\"}";
            Check.True(Refused(NewEngine(), v1).Message.Contains("predates"));
        });

        yield return ("Load: a damaged save is an InvalidDataException and the engine's game is untouched", () =>
        {
            var (engine, save) = Saved(); var before = engine.Save();
            using var doc = JsonDocument.Parse(save);
            Check.Throws<InvalidDataException>(() => engine.Load(save[..(save.Length / 2)]));
            Check.Throws<InvalidDataException>(() => engine.Load(save.Replace("\"Compatibility\":{", "\"Compat\":{")));
            var missing = System.Text.Json.Nodes.JsonNode.Parse(save)!;
            missing["Compatibility"]!.AsObject().Remove("RulesetHash");
            Check.Throws<InvalidDataException>(() => engine.Load(missing.ToJsonString()));
            missing = System.Text.Json.Nodes.JsonNode.Parse(save)!;
            missing.AsObject().Remove("State");
            Check.Throws<InvalidDataException>(() => engine.Load(missing.ToJsonString()));
            Check.Throws<InvalidDataException>(() => engine.Load(save.Replace($"\"RngState\":\"{doc.RootElement.GetProperty("RngState").GetString()}\"", "\"RngState\":\"banana\"")));
            Check.Eq(before, engine.Save());
        });

        yield return ("Load: a save whose game is unsound is refused with the problems, and the engine's game is untouched", () =>
        {
            var (engine, save) = Saved(); var before = engine.Save();
            var tampered = save.Replace("\"Points\":0", "\"Points\":-5");
            Check.True(tampered != save, "the tamper found something to change");
            var ex = Check.Throws<InvariantViolation>(() => engine.Load(tampered));
            Check.True(ex.Problems.Any(p => p.Contains("points")), ex.Message);
            Check.Eq(before, engine.Save());
        });

        yield return ("Load: an unsound save is refused even when VerifyInvariants is off (loading is the boundary for outside data)", () =>
        {
            var (_, save) = Saved();
            var engine = NewEngine(); engine.VerifyInvariants = false;
            Check.Throws<InvariantViolation>(() => engine.Load(save.Replace("\"Points\":0", "\"Points\":-5")));
        });

        yield return ("Load: the RNG is where the save left it after a successful load, and untouched after a refused one", () =>
        {
            var (engine, save) = Saved();
            var rng = new Rng(999); var other = NewEngine(rng: rng);
            string untouched = rng.Snapshot();
            Check.Throws<SaveIncompatibleException>(() => { var r = Ruleset.LoadFromFile(RulesetPath); r.Board.BenchSize = 4; NewEngine(r, rng: rng).Load(save); });
            Check.Eq(untouched, rng.Snapshot());
            other.Load(save);
            Check.Eq(engine.Save(), other.Save());
        });
    }
}
