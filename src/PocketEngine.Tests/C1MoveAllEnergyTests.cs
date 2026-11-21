using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>MoveEnergy with `distribution: "playerChoice"` (Lunala's "Move all Energy from this Pokemon to your Benched Pokemon in any way you like"): each Energy type is divided separately.</summary>
public static class C1MoveAllEnergyTests
{
    private static World Table(string[] energy, int bench, out CardInstance source, out List<CardInstance> benched)
    {
        var w = new World(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
        source = new CardInstance(w.Db.All().First(d => d.Name == "Moon Mover").Key, "p1"); source.AttachedEnergy.AddRange(energy);
        w.S.Player("p1").Active = source;
        benched = new();
        for (int i = 0; i < bench; i++) { var b = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p1"); w.S.Player("p1").Bench.Add(b); benched.Add(b); }
        w.S.Player("p2").Active = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p2");
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }
    private static void Divide(World w, params (CardInstance to, int n)[] parts) =>
        w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(w.S.PendingChoice!.ContextId, parts.Where(p => p.n > 0).Select(p => new Candidate(CandidateIds.Pokemon(p.to.InstanceId), p.n)))));
    private static int Count(CardInstance c, string type) => c.AttachedEnergy.Count(e => e == type);

    public static void RegisterAll()
    {
        Test("move all Energy in any way: one type, split between two Benched Pokemon", () =>
        {
            var w = Table(new[] { "psychic", "psychic" }, 2, out var src, out var bench);
            w.Engine.Act(new AttackAction("p1", "moon"));
            Assert.True(w.S.PendingChoice != null, "the player is asked how to divide it");
            Divide(w, (bench[0], 1), (bench[1], 1));
            Assert.Equal(0, src.AttachedEnergy.Count, "the Active gave up all its Energy"); Assert.Equal(1, Count(bench[0], "psychic"), "one each"); Assert.Equal(1, Count(bench[1], "psychic"), "one each");
        });
        Test("move all Energy in any way: all of it onto one Pokemon", () =>
        {
            var w = Table(new[] { "psychic", "psychic" }, 2, out var src, out var bench);
            w.Engine.Act(new AttackAction("p1", "moon")); Divide(w, (bench[1], 2));
            Assert.Equal(2, Count(bench[1], "psychic"), "both went to the second"); Assert.Equal(0, bench[0].AttachedEnergy.Count, "none to the first");
        });
        Test("move all Energy in any way: each Energy type is divided on its own", () =>
        {
            var w = Table(new[] { "psychic", "psychic", "water" }, 2, out var src, out var bench);
            w.Engine.Act(new AttackAction("p1", "moon"));
            Assert.True(w.S.PendingChoice!.Prompt!.Contains("water"), "the first question is about the [W]: " + w.S.PendingChoice.Prompt);
            Divide(w, (bench[0], 1));
            Assert.True(w.S.PendingChoice!.Prompt!.Contains("psychic"), "then about the [P]: " + w.S.PendingChoice.Prompt);
            Divide(w, (bench[0], 1), (bench[1], 1));
            Assert.Equal(0, src.AttachedEnergy.Count, "nothing left"); Assert.Equal(1, Count(bench[0], "water"), "the water went to the first");
            Assert.Equal(1, Count(bench[0], "psychic"), "a psychic to the first"); Assert.Equal(1, Count(bench[1], "psychic"), "a psychic to the second"); Assert.True(w.S.PendingChoice == null, "done");
        });
        Test("move all Energy in any way: a wrong total is refused and the question stays open", () =>
        {
            var w = Table(new[] { "psychic", "psychic" }, 2, out var src, out var bench);
            w.Engine.Act(new AttackAction("p1", "moon"));
            Check.Throws<RuleViolation>(() => Divide(w, (bench[0], 1)));
            Assert.True(w.S.PendingChoice != null && src.AttachedEnergy.Count == 2, "still asked, nothing moved");
        });
        Test("move all Energy in any way: a single Benched Pokemon is no decision; no Bench or no Energy moves nothing", () =>
        {
            var w = Table(new[] { "psychic", "water" }, 1, out var src, out var bench);
            w.Engine.Act(new AttackAction("p1", "moon"));
            Assert.True(w.S.PendingChoice == null, "nothing to ask"); Assert.Equal(2, bench[0].AttachedEnergy.Count, "everything moved to the only place");
            var w2 = Table(new[] { "psychic" }, 0, out var src2, out _);
            w2.Engine.Act(new AttackAction("p1", "moon")); Assert.Equal(1, src2.AttachedEnergy.Count, "no Bench: nothing moved"); Assert.True(w2.S.PendingChoice == null, "and nothing asked");
            var w3 = Table(Array.Empty<string>(), 2, out _, out _);
            w3.Engine.Act(new AttackAction("p1", "moon")); Assert.True(w3.S.PendingChoice == null, "no Energy: nothing asked");
        });
        Test("move all Energy in any way: stored as one effect per Energy type, and bad shapes are refused at load", () =>
        {
            var w = Table(Array.Empty<string>(), 0, out var src, out _);
            Assert.Equal(Enum.GetValues<EnergyType>().Length, w.Db.Get(src.DefinitionKey).Pokemon!.Attacks[0].Effects.Count, "one per type");
            string Load(string extra)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"pokemon\", \"pokemon\": { \"stage\": \"basic\", \"hp\": 60, \"types\": [\"fire\"], \"retreatCost\": 1, \"abilities\": [], \"attacks\": [ { \"id\": \"a\", \"name\": { \"en\": \"A\" }, \"cost\": [], \"damage\": 0, \"effects\": [ { \"type\": \"MoveEnergy\", \"source\": \"activeSelf\", \"destination\": \"benchSelf\", " + extra + " } ], \"text\": {} } ] } } ] }");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            Assert.True(Load("\"energyType\": \"all\", \"amount\": \"all\", \"distribution\": \"playerChoice\", \"pool\": \"all\"") == "", "the pool: all form loads");
            Assert.True(Load("\"energyType\": \"psychic\", \"amount\": \"all\", \"distribution\": \"playerChoice\", \"pool\": 1") == "", "a single type and a pool loads");
            Assert.True(Load("\"energyType\": \"all\", \"amount\": \"all\", \"distribution\": \"playerChoice\", \"id\": \"m\"") != "", "an id on the all-form is refused");
            Assert.True(Load("\"energyType\": \"all\", \"amount\": \"all\", \"distribution\": \"each\"") != "", "each is not supported");
            Assert.True(Load("\"energyType\": \"psychic\", \"amount\": 1, \"pool\": 1") != "", "pool without a distribution is refused");
            Assert.True(Load("\"energyType\": \"random\", \"distribution\": \"playerChoice\"") != "", "random is not a type to divide");
        });
    }
}
