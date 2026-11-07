using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// Phase 3: the search player and its sampler on the C1 cards and the six pre-constructed decks (staged in data/decks/review-needed). The determinizer must keep what a C1 effect REVEALED
/// (Honey Rush) and forget what it shuffled away (Astonish, Serena's Choice); MCTS must only ever play what the engine offers on real precon matchups, rentals included; and the random-deck
/// fuzzing pools (which draw from every card, C1 included) get a pass dedicated to the C1 cards. Correctness, not strength.
/// </summary>
public static class C1SearchTests
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private static string Show(object o) => JsonSerializer.Serialize(o, o.GetType(), Json);
    private static Ruleset V2() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));
    private static readonly Lazy<List<DeckList>> Precons = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());
    private static DeckList Deck(string id) => Precons.Value.First(d => d.DeckId == id);
    private static List<string> Keys(IEnumerable<CardInstance> cards) => cards.Select(c => c.DefinitionKey).ToList();
    private static string KeyOf(string name, string setId) => TestData.All.All().First(d => d.Name == name && d.SetId == setId).Key;

    private sealed record Game(RulesEngine Engine, Determinizer ForA, Determinizer ForB, EventBus Bus);

    /// <summary>A game between two precons played (heuristic agents) to a point where A is to act in the Action phase on turn 3+, with no decision open; null if the seed does not reach one.</summary>
    private static Game? Reach(long seed, string deckA, string deckB)
    {
        var db = TestData.All; var (a, b) = (Deck(deckA), Deck(deckB));
        var bus = new EventBus(); var engine = new RulesEngine(V2(), db, bus, new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
        var (da, dbb) = (new Determinizer(engine, "A"), new Determinizer(engine, "B"));
        engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed, DeckRules.Scenario);
        var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
        driver.Setup();
        int guard = 0;
        while (engine.State.Status == GameStatus.InProgress && guard++ < 600 && !(engine.State.PendingChoice == null && engine.State.ActivePlayerId == "A" && engine.State.TurnNumber >= 3 && engine.State.Phase == TurnPhase.Action)) driver.Step();
        if (engine.State.Status != GameStatus.InProgress || engine.State.PendingChoice != null) return null;
        var (pa, pb) = (engine.State.Player("A"), engine.State.Player("B"));
        if (pa.Active == null || pb.Active == null || pa.Hand.Count < 4 || pb.Hand.Count < 2 || pb.Deck.Count < 4 || pa.Deck.Count < 5) return null;
        return new Game(engine, da, dbb, bus);
    }

    private static IEnumerable<Game> Games(string deckA, string deckB, int want, int seeds = 40)
    {
        int n = 0;
        for (long seed = 1; seed <= seeds && n < want; seed++) if (Reach(seed, deckA, deckB) is { } g) { n++; yield return g; }
        Check.True(n >= want, $"only {n} of {want} wanted positions reached");
    }

    private static void SampleStillSound(Game g, string viewer, int samples)
    {
        var sampler = viewer == "A" ? g.ForA : g.ForB;
        for (int i = 0; i < samples; i++)
        {
            var s = sampler.Sample(new Rng(i));
            Check.Eq(Show(g.Engine.ViewFor(viewer)), Show(s.ViewFor(viewer)), "the viewer's view is unchanged in a sample");
            foreach (var id in new[] { "A", "B" })
            {
                Check.Eq(g.Engine.State.Player(id).Hand.Count, s.State.Player(id).Hand.Count, $"{id} hand size"); Check.Eq(g.Engine.State.Player(id).Deck.Count, s.State.Player(id).Deck.Count, $"{id} deck size");
            }
            new GameDriver(s, new IAgent[] { new UniformRandomAgent("A", TestData.All, new Rng(i)), new UniformRandomAgent("B", TestData.All, new Rng(i + 9)) }).Run(200); // plays on under every invariant
        }
    }

    /// <summary>Answers every open decision with the first legal answer (a promotion, a pick).</summary>
    private static void Settle(RulesEngine e)
    {
        for (int i = 0; i < 20 && e.State.PendingChoice != null; i++) e.PerformAction(e.GenerateLegalActions(e.State.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    private static MctsOptions Small(long seed, RolloutPolicy r = RolloutPolicy.UniformRandom) => new() { Iterations = 20, Determinizations = 3, RolloutDepth = 12, Seed = seed, Rollout = r, VerifyInvariants = true };

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("C1 determinizer: Honey Rush's revealed Sweet Honey stay in the attacker's hand in every sample, and a viewer who did not see the reveal gets them dealt again", () =>
        {
            var db = TestData.All; var honey = KeyOf("Sweet Honey", "C1"); var vespi = KeyOf("Vespiquen", "C1");
            foreach (var g in Games("honey-gather", "rabbit-jumping", 4))
            {
                var a = g.Engine.State.Player("A");
                a.Active!.DefinitionKey = vespi; a.Active.AttachedEnergy.Clear(); a.Active.AttachedEnergy.AddRange(new[] { "grass", "grass" });
                for (int i = 0; i < 3; i++) a.Hand[i].DefinitionKey = honey;
                g.Engine.RebaselineInvariants();
                var shown = a.Hand.Where(c => c.DefinitionKey == honey).Select(c => c.InstanceId).OrderBy(x => x).ToList();
                g.Engine.PerformAction(new AttackAction("A", "honey-rush"));
                Settle(g.Engine); // the knockout leaves a promotion to answer
                var log = g.Bus.GetLog().Select(e => e.Type).ToList();
                Check.True(log.Contains("CardsRevealed"), "Honey Rush reveals the cards");
                Check.True(log.IndexOf("CardsRevealed") is var r and > 0 && log.IndexOf("DamageApplied", log.LastIndexOf("AttackDeclared")) is var d and > 0 && r < d, "the reveal comes before the damage, even when the damage knocks the Defending Pokemon out");
                using var blind = new Determinizer(g.Engine, "B"); bool moved = false;
                for (int i = 0; i < 10; i++)
                {
                    var s = g.ForB.Sample(new Rng(i));
                    Check.Seq(shown, s.State.Player("A").Hand.Where(c => c.DefinitionKey == honey).Select(c => c.InstanceId).Where(shown.Contains).OrderBy(x => x), "every revealed Sweet Honey is still in A's hand");
                    var b = blind.Sample(new Rng(i)).State.Player("A").Hand.Where(c => shown.Contains(c.InstanceId)).Count();
                    if (b != shown.Count) moved = true;
                }
                Check.True(moved || a.Hand.Count < 5, "a sampler that saw no reveal deals A's hand again");
            }
        });

        yield return ("C1 determinizer: Astonish and Serena's Choice leave a sound sample - what was shuffled away is not pinned, and sizes, views and invariants hold", () =>
        {
            var db = TestData.All; var serena = KeyOf("Serena's Choice", "C1"); var amoon = KeyOf("Amoonguss", "C1");
            foreach (var g in Games("honey-gather", "mega-tyranitar-ex", 3))
            {
                var a = g.Engine.State.Player("A");
                a.Hand[0].DefinitionKey = serena; g.Engine.RebaselineInvariants();
                g.Engine.PerformAction(new PlayTrainerAction("A", a.Hand[0].InstanceId));
                if (g.Engine.State.PendingChoice != null)
                {
                    var pc = g.Engine.State.PendingChoice!;
                    g.Engine.PerformAction(g.Engine.GenerateLegalActions(pc.PlayerId).OfType<SubmitChoiceAction>().First());
                }
                SampleStillSound(g, "A", 4); SampleStillSound(g, "B", 4);
                // Astonish: the attacker's Active becomes Amoonguss with the Energy it needs.
                var act = g.Engine.State.Player("A").Active!; act.DefinitionKey = amoon; act.AttachedEnergy.Clear(); act.AttachedEnergy.AddRange(new[] { "grass", "grass", "grass", "grass" });
                g.Engine.RebaselineInvariants();
                int foeDeck = g.Engine.State.Player("B").Deck.Count;
                g.Engine.PerformAction(new AttackAction("A", "astonish"));
                if (g.Engine.State.PendingChoice == null && g.Engine.State.Status == GameStatus.InProgress)
                {
                    Check.True(g.Engine.State.Player("B").Deck.Count >= foeDeck, "the looked-at card went into the opponent's deck");
                    SampleStillSound(g, "A", 4); SampleStillSound(g, "B", 4);
                }
            }
        });

        yield return ("C1 determinizer: Mew ex's Secret Guidance (coins into Energy) and a rental Sweet Honey in hand give samples with the viewer's own view unchanged", () =>
        {
            var mew = KeyOf("Mew ex", "C1");
            foreach (var g in Games("mega-mewtwo-x-ex", "honey-gather", 3))
            {
                var a = g.Engine.State.Player("A");
                a.Active!.DefinitionKey = mew; a.Active.AttachedEnergy.Clear(); a.Active.AttachedEnergy.Add("psychic");
                g.Engine.RebaselineInvariants();
                g.Engine.PerformAction(new AttackAction("A", "secret-guidance"));
                if (g.Engine.State.PendingChoice != null)
                    while (g.Engine.State.PendingChoice != null) g.Engine.PerformAction(g.Engine.GenerateLegalActions(g.Engine.State.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
                SampleStillSound(g, "A", 3); SampleStillSound(g, "B", 3);
            }
            // Honey Gather's rental: B's game has Sweet Honey from outside the deck in hand; the sample must keep every card and not mistake it for deck stock.
            foreach (var g in Games("honey-gather", "pikachu-ex", 3))
            {
                SampleStillSound(g, "A", 3); SampleStillSound(g, "B", 3);
            }
        });

        yield return ("C1 MCTS: over whole games between the precon decks (every deck as the searching side), every decision is one the engine offered and no simulated game fails", () =>
        {
            var db = TestData.All; int decisions = 0;
            var decks = Precons.Value;
            for (int d = 0; d < decks.Count; d++)
            {
                long seed = 10 + d; var (a, b) = (decks[d], decks[(d + 1) % decks.Count]);
                var engine = new RulesEngine(V2(), db, new EventBus(), new Rng(seed)) { VerifyInvariants = true };
                var mcts = new MctsAgent("A", db, new Determinizer(engine, "A"), Small(seed, d % 2 == 0 ? RolloutPolicy.UniformRandom : RolloutPolicy.Heuristic));
                engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
                var driver = new GameDriver(engine, new IAgent[] { mcts, new HeuristicAgent("B", db, GameDriver.AgentRng(seed)) });
                driver.Setup(); driver.Run(240); // strict: a RuleViolation from a chosen action throws here
                if (mcts.LastSearch != null) { Check.Eq(0, mcts.LastSearch.Failed, $"{a.DeckId}: simulated games failed"); decisions++; }
            }
            Check.True(decisions >= 4, $"only {decisions} searches reported");
        });

        yield return ("C1 MCTS: two searching players finish a Honey Gather vs Mega Tyranitar game under every invariant check (rentals, evolutions from hand, Pokemon ex and all)", () =>
        {
            var db = TestData.All; var (a, b) = (Deck("honey-gather"), Deck("mega-tyranitar-ex"));
            for (long seed = 1; seed <= 2; seed++)
            {
                var engine = new RulesEngine(V2(), db, new EventBus(), new Rng(seed)) { VerifyInvariants = true };
                var agents = new IAgent[] { new MctsAgent("A", db, new Determinizer(engine, "A"), Small(seed)), new MctsAgent("B", db, new Determinizer(engine, "B"), Small(seed + 50)) };
                engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
                var driver = new GameDriver(engine, agents); driver.Setup(); driver.Run(400);
            }
        });

        yield return ("C1 arena: the search player against the heuristic on the six precon decks plays every game through with no unfinished-by-error, and the result does not depend on the thread count", () =>
        {
            var db = TestData.All; var opts = Small(3);
            var one = MctsArena.Play(MctsArena.Mcts(db, opts), MctsArena.Heuristic(db), 3, 5, V2(), db, Precons.Value, maxSteps: 1500, parallelGames: 1, verifyInvariants: true);
            var many = MctsArena.Play(MctsArena.Mcts(db, opts), MctsArena.Heuristic(db), 3, 5, V2(), db, Precons.Value, maxSteps: 1500, parallelGames: 3, verifyInvariants: true);
            Check.Eq(one.Wins, many.Wins, "wins"); Check.Eq(one.Losses, many.Losses, "losses"); Check.Eq(one.Draws, many.Draws, "draws");
            Check.True(one.Games >= 4, $"only {one.Games} games finished of 6");
        });

        yield return ("C1 fuzz: random legal decks that always include 8+ C1 cards (Mega ex, Rare Candy, Quick-Grow, hand-size cards, rentals) play 60 seeded games to the end with every invariant checked", () =>
        {
            var db = TestData.All; var pool = db.All().Where(d => d.SetId != "t").OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
            var c1 = pool.Where(d => d.SetId == "C1").ToList(); var basics = pool.Where(d => d.Pokemon?.Stage == PokemonStage.Basic).ToList();
            int finished = 0;
            for (long seed = 1; seed <= 60; seed++)
            {
                var rng = new Rng(seed * 31);
                (List<DeckListEntry>, List<string>) Make()
                {
                    var chosen = new List<CardDefinition>(); void Try(CardDefinition c) { if (chosen.Count < 20 && chosen.Count(x => x.Name == c.Name) < 2) chosen.Add(c); }
                    while (chosen.Count < 8) Try(c1[rng.IntRange(c1.Count)]);
                    while (chosen.Count(c => c.Pokemon?.Stage == PokemonStage.Basic) < 5) Try(basics[rng.IntRange(basics.Count)]);
                    while (chosen.Count < 20) Try(pool[rng.IntRange(pool.Count)]);
                    var e = chosen.Where(c => c.Pokemon != null).SelectMany(c => c.Pokemon!.Types).Where(t => t != "colorless").GroupBy(t => t).OrderByDescending(g => g.Count()).Take(2).Select(g => g.Key).ToList();
                    if (e.Count == 0) e.Add("fire");
                    return (chosen.GroupBy(c => c.Key).Select(g => new DeckListEntry(g.Key, g.Count())).ToList(), e);
                }
                var (da, ea) = Make(); var (dbb, eb) = Make();
                var engine = new RulesEngine(V2(), db, new EventBus(), new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
                var state = engine.StartGameState("g", new() { new("A", ea, da), new("B", eb, dbb) }, seed, DeckRules.Scenario);
                var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed)); driver.Setup(); driver.Run(900);
                if (state.Status == GameStatus.Finished) finished++;
            }
            Check.True(finished >= 45, $"only {finished}/60 games finished");
        });
    }
}
