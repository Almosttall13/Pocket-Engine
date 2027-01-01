using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>Better judgment, more answers to choose from and a tried-out opening for the search player (Milestone 10, C3 and C4). All off by default.</summary>
public static class MctsChoiceTests
{
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static Ruleset V4() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json"));

    /// <summary>A real game that has been dealt and is waiting for both opening placements.</summary>
    private static RulesEngine Dealt(long seed, int deckA = 0, int deckB = 1)
    {
        var db = TestData.All;
        var engine = new RulesEngine(V4(), db, new Events.EventBus(), new Rng(seed)) { VerifyInvariants = true };
        PlayerSetup Setup(string id, DeckList d) => new(id, d.EnergyTypes, d.Resolve(db));
        engine.StartGame("g", [Setup("A", Decks.Value[deckA]), Setup("B", Decks.Value[deckB])], seed);
        return engine;
    }

    private static int DifferentBasics(RulesEngine e, string who) => OpeningSearch.Placements(e.ViewFor(who), who, TestData.All).Count;

    private static MctsOptions Options(int threads = 1) => new()
    {
        Iterations = 16, Determinizations = 4, RolloutDepth = 12, Prior = PriorKind.Heuristic, RolloutChoices = ChoicePolicy.Heuristic, Threads = threads,
        Evaluation = EvaluationKind.Board, WideChoices = true, OpeningPlayouts = 24,
    };

    private static GameState Asking(PendingChoice pending)
    {
        var engine = Dealt(1);
        engine.State.PendingChoice = pending;
        return engine.State;
    }

    private static List<ChoiceResponse> Added(PendingChoice pending)
    {
        var state = Asking(pending);
        var listed = ActionGenerator.GenerateChoiceResponses(pending, "A");
        var all = ChoiceAnswers.Widen(state, listed);
        for (int i = 0; i < listed.Count; i++) Check.True(ReferenceEquals(listed[i], all[i]), "the engine's own answers come first, as they were");
        Check.Eq(all.Count, all.Select(MctsSearch.Key).Distinct().Count(), "no answer twice");
        return all.Skip(listed.Count).Cast<SubmitChoiceAction>().Select(a => a.Response).ToList();
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Mcts choices: Energy to share out is offered in every way, not only in order", () =>
        {
            var d = new DistributeCardinality(2);
            var added = Added(new PendingChoice { ContextId = "c", PlayerId = "A", Kind = "distribute", Options = [], Cardinality = d, Candidates = [new("pokemon:x"), new("pokemon:y"), new("pokemon:z")] });
            // Six ways to give two units to three Pokemon; the engine lists the first.
            Check.Eq("y*2|z*2|x*1,y*1|x*1,z*1|y*1,z*1", string.Join("|", added.Select(r => string.Join(",", r.Allocations!.Select(c => $"{c.Id[8..]}*{c.Count}")))));
            var capped = Added(new PendingChoice { ContextId = "c", PlayerId = "A", Kind = "distribute", Options = [], Cardinality = new DistributeCardinality(8), Candidates = [.. Enumerable.Range(0, 5).Select(i => new Candidate($"pokemon:{i}"))] });
            Check.Eq(ChoiceAnswers.MostAdded, capped.Count, "a long list is cut");
            Check.True(capped.All(r => r.Allocations!.Sum(c => c.Count) == 8));
        });

        yield return ("Mcts choices: a pick of two is offered in every pair, and a single pick is left alone", () =>
        {
            var four = new List<Candidate> { new("pokemon:a"), new("pokemon:b"), new("pokemon:c"), new("pokemon:d") };
            var pairs = Added(new PendingChoice { ContextId = "c", PlayerId = "A", Kind = "select", Options = [], MinCount = 2, MaxCount = 2, Candidates = four });
            Check.Eq("ac|ad|bc|bd|cd", string.Join("|", pairs.Select(r => string.Concat(r.Selected!.Select(c => c.Id[8..])))));
            Check.Eq(0, Added(new PendingChoice { ContextId = "c", PlayerId = "A", Kind = "select", Options = [], Candidates = four }).Count);
        });

        yield return ("Mcts choices: two copies of a card in the deck are the same pick", () =>
        {
            var state = Dealt(1).State;
            var twins = state.Player("A").Deck.Concat(state.Player("A").Hand).GroupBy(c => c.DefinitionKey).Where(g => g.Count() == 2).Take(2).SelectMany(g => g).ToList();
            Check.Eq(4, twins.Count);
            var added = Added(new PendingChoice { ContextId = "c", PlayerId = "A", Kind = "instance", MinCount = 2, MaxCount = 2, Options = [.. twins.Select(c => c.InstanceId)] });
            // Of AA', AB, AB', A'B, A'B' and BB', three differ, and the engine lists AA'.
            Check.Eq(2, added.Count);
        });

        yield return ("Mcts opening: a dealt opening keeps every card, gives the opponent a Basic, and does not depend on what they placed", () =>
        {
            int tried = 0;
            for (long seed = 1; seed <= 12; seed++)
            {
                var engine = Dealt(seed, (int)seed % 18, (int)(seed * 5 + 1) % 18);
                using var sampler = new Determinizer(engine, "A", includeHistory: true);
                var own = OpeningSearch.Placements(engine.ViewFor("A"), "A", TestData.All)[0];
                RulesEngine Sample() => sampler.SampleOpening(new Rng(seed), own, TestData.All, v => new HeuristicAgent("B", TestData.All, new Rng(7)).DecideSetup(v));
                string Look(RulesEngine e) => string.Join("/", e.State.Players.Values.Select(p => string.Join(",", p.AllBoardPokemon().Concat(p.Hand).Concat(p.Deck).Select(c => c.DefinitionKey))));
                string Cards(RulesEngine e, string who) => string.Join(",", e.State.Player(who).AllBoardPokemon().Concat(e.State.Player(who).Hand).Concat(e.State.Player(who).Deck).Select(c => c.InstanceId).Order(StringComparer.Ordinal));
                string before = engine.Save();
                var sample = Sample();
                Check.Eq(GameStatus.InProgress, sample.State.Status);
                Check.Eq(own.ActiveInstanceId, sample.State.Player("A").Active!.InstanceId);
                foreach (string who in new[] { "A", "B" }) Check.Eq(Cards(engine, who), Cards(sample, who));
                Check.Eq(before, engine.Save(), "the real game is untouched");
                engine.PerformAction(new HeuristicAgent("B", TestData.All, new Rng(1)).DecideSetup(engine.ViewFor("B")));
                Check.Eq(Look(sample), Look(Sample()), "the opponent's face-down board says nothing");
                tried++;
            }
            Check.Eq(12, tried);
        });

        yield return ("Mcts opening: the same placement every time, whatever the threads, one the engine accepts, and at times not the first Basic", () =>
        {
            int searched = 0, other = 0;
            for (long seed = 1; seed <= 24; seed++)
            {
                var engine = Dealt(seed, (int)seed % 18, (int)(seed * 7 + 3) % 18);
                if (DifferentBasics(engine, "A") < 2) continue;
                SetupPlacementAction Decide(int threads)
                {
                    using var sampler = new Determinizer(engine, "A", includeHistory: true);
                    return new MctsAgent("A", TestData.All, sampler, Options(threads)).DecideSetup(engine.ViewFor("A"));
                }
                var first = Decide(1);
                Check.Eq(MctsSearch.Key(first), MctsSearch.Key(Decide(3)));
                using (var sampler = new Determinizer(engine, "A", includeHistory: true))
                {
                    var agent = new MctsAgent("A", TestData.All, sampler, Options());
                    using var prepared = agent.Prepare(new DecisionRequest(DecisionKind.Setup, engine.ViewFor("A"), []));
                    Check.Eq(MctsSearch.Key(first), MctsSearch.Key(agent.DecideAsync(prepared).GetAwaiter().GetResult()!), "prepared and decided apart");
                }
                Check.True(engine.WouldAdmit(first, out var why), why ?? "");
                searched++;
                if (first.ActiveInstanceId != OpeningSearch.Placements(engine.ViewFor("A"), "A", TestData.All)[0].ActiveInstanceId) other++;
            }
            Check.True(searched >= 5 && other >= 1, $"searched {searched}, another than the first {other}");
        });

        yield return ("Mcts opening: every placement is tried out equally often, and at least once however small the budget", () =>
        {
            int hands = 0;
            for (long seed = 1; seed <= 24; seed++)
            {
                var engine = Dealt(seed, (int)seed % 18, (int)(seed * 7 + 3) % 18);
                int placements = DifferentBasics(engine, "A");
                if (placements < 2) continue;
                hands++;
                foreach (var (budget, each) in new[] { (1, 1), (placements - 1, 1), (placements, 1), (2 * placements + 1, 2), (40 * placements, 40) })
                {
                    var options = Options() with { OpeningPlayouts = budget, RolloutDepth = 2 };
                    using var sampler = new Determinizer(engine, "A", includeHistory: true);
                    var search = OpeningSearch.Prepare(engine.ViewFor("A"), sampler, options, TestData.All, new SearchControl(default));
                    var pick = search.Run(new SearchControl(default));
                    Check.Eq(each * placements, search.Played, $"{budget} playouts for {placements} placements");
                    Check.True(engine.WouldAdmit(pick, out var why), why ?? "");
                }
            }
            Check.True(hands >= 5, $"{hands} hands");
        });

        yield return ("Mcts judgment: the board judgment is fair to both sides, and sees a Knock Out coming", () =>
        {
            var db = TestData.All; int seen = 0;
            for (long seed = 1; seed <= 6; seed++)
            {
                var engine = Dealt(seed, (int)seed, (int)seed + 6);
                var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
                driver.Setup();
                for (int step = 0; step < 300 && engine.State.Status == GameStatus.InProgress; step++)
                {
                    double a = MctsEvaluation.OfBoard(engine.State, "A", db, 3), b = MctsEvaluation.OfBoard(engine.State, "B", db, 3);
                    Check.True(a is > 0 and < 1 && Math.Abs(a + b - 1) < 1e-9, $"{a} and {b}");
                    seen++;
                    driver.Step(step);
                }
                Check.Eq(MctsEvaluation.Of(engine.State, "A", db, 3), MctsEvaluation.OfBoard(engine.State, "A", db, 3), "a finished game is its result");
                if (engine.State.Status != GameStatus.Finished) continue;
            }
            Check.True(seen > 100);
        });

        yield return ("Mcts choices: a search player with all of it on plays whole games without a refused action or a failed search", () =>
        {
            var db = TestData.All; int searched = 0;
            foreach (var (seed, a, b) in new[] { (3L, 3, 11), (4L, 8, 2), (5L, 14, 6) })
            {
                var decisions = new List<MctsDecisionRecord>();
                MctsArena.PlayGame(MctsArena.Mcts(db, Options(), decisions.Add), MctsArena.Heuristic(db), seed, Decks.Value[a], Decks.Value[b], V4(), db, 600);
                searched += decisions.Count(d => d.Report != null);
                Check.Eq(0, decisions.Sum(d => d.Report?.Failed ?? 0));
            }
            Check.True(searched > 30);
        });

        yield return ("Mcts prior: a position reached again with another Bench slot free is searched on, not a crash", () =>
        {
            // Found by the strength tests: the table takes the two boards for one position, but the actions name the slot. This game got there in its first turns.
            var spec = AgentSpec.Parse("{\"id\":\"quick\",\"kind\":\"mcts\",\"mcts\":{\"iterations\":120,\"determinizations\":1,\"depth\":3,\"prior\":\"heuristic\",\"rolloutChoices\":\"heuristic\"}}", "t");
            var player = new GamePlayer([spec, AgentSpec.Parse("{\"id\":\"heuristic\",\"kind\":\"heuristic\"}", "t")], Decks.Value, V4(), TestData.All);
            var result = player.Play(new PlannedGame("quick|heuristic|charizard-ex-moltres-ex|mega-mewtwo-x-ex", 3, 0, 3115621931362461, "quick", "heuristic", "charizard-ex-moltres-ex", "mega-mewtwo-x-ex"));
            Check.Eq(GameStatus.Finished, result.Outcome.Status);
        });

        yield return ("Mcts choices: the new settings are part of a spec's behaviour only when set", () =>
        {
            AgentSpec Spec(string mcts) => AgentSpec.Parse("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{" + mcts + "}}", "t");
            Check.Eq(Spec("").BehaviorHash(), Spec("\"evaluation\":\"basic\",\"wideChoices\":false,\"openingPlayouts\":0").BehaviorHash());
            Check.True(Spec("\"evaluation\":\"board\",\"wideChoices\":true,\"openingPlayouts\":400").CanonicalBehavior().EndsWith("\"evaluation\":\"board\",\"wideChoices\":true,\"openingPlayouts\":400}}", StringComparison.Ordinal));
            Check.Eq(Spec("").BehaviorHash(), Spec("\"sharedTrees\":0").BehaviorHash()); Check.True(Spec("\"sharedTrees\":2").BehaviorHash() != Spec("").BehaviorHash());
            Check.Throws<InvalidDataException>(() => Spec("\"sharedTrees\":9"));
            Check.Throws<InvalidDataException>(() => Spec("\"openingPlayouts\":-1"));
            Check.Throws<InvalidDataException>(() => Spec("\"evaluation\":\"magic\""));
        });
    }
}
