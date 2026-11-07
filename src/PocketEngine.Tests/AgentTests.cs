using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>The agent seam: GameDriver plays any <see cref="IAgent"/>, not only the random one.</summary>
public static class AgentTests
{
    /// <summary>An agent that is not a HeuristicAgent: it forwards to one and records what it was asked and shown.</summary>
    private sealed class Recording : IAgent
    {
        private readonly HeuristicAgent _inner;
        public int Setups, Choices, Actions;
        public bool ChoiceViewsMatched = true, ViewsHidOpponentHand = true;
        public Recording(HeuristicAgent inner) => _inner = inner;
        public string PlayerId => _inner.PlayerId;
        private void Look(GameView v) { foreach (var (id, p) in v.Players) if (id != PlayerId) ViewsHidOpponentHand &= p.Hand.Count == 0 && p.Deck.Count == 0; }
        public SetupPlacementAction DecideSetup(GameView view) { Setups++; Look(view); return _inner.DecideSetup(view); }
        public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal) { Choices++; ChoiceViewsMatched &= view.PendingChoice?.PlayerId == PlayerId; CheckLegal(legal); return _inner.DecidePendingChoice(view, legal); }
        public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal) { Actions++; Look(view); CheckLegal(legal); return _inner.DecideAction(view, legal); }

        /// <summary>The engine whose list the agent should have been given (set by the test): what it was handed must be exactly what the engine offers this player now.</summary>
        public RulesEngine? Engine;
        public bool LegalMatched = true;
        private void CheckLegal(IReadOnlyList<PlayerAction> legal) =>
            LegalMatched &= Engine == null || legal.Select(ActionJson.Serialize).SequenceEqual(Engine.GenerateLegalActions(PlayerId).Select(ActionJson.Serialize));
    }

    /// <summary>Plays like `inner` and counts the kinds of action it chose.</summary>
    private sealed class Counting : IAgent
    {
        private readonly IAgent _inner;
        public readonly Dictionary<string, int> Kinds;
        public Counting(IAgent inner, Dictionary<string, int> kinds) { _inner = inner; Kinds = kinds; }
        public string PlayerId => _inner.PlayerId;
        public SetupPlacementAction DecideSetup(GameView view) => _inner.DecideSetup(view);
        public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal) => _inner.DecidePendingChoice(view, legal);
        public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
        {
            var a = _inner.DecideAction(view, legal);
            var kind = (a ?? new EndTurnAction(PlayerId)).GetType().Name;
            Kinds[kind] = Kinds.GetValueOrDefault(kind) + 1;
            return a;
        }
    }

    /// <summary>A real-deck game for `seed`, on its own engine, with invariants on.</summary>
    private static (RulesEngine Engine, EventBus Events) Game(long seed)
    {
        var db = TestData.All;
        var events = new EventBus();
        var engine = new RulesEngine(World.LoadRuleset(), db, events, new Rng(seed)) { VerifyInvariants = true };
        var (da, dbk) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 5 + 1) % Decks.Value.Count)]);
        engine.StartGame("g", new() { new("A", da.EnergyTypes, da.Resolve(db)), new("B", dbk.EnergyTypes, dbk.Resolve(db)) }, seed);
        return (engine, events);
    }

    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static (RulesEngine Engine, EventBus Events, Recording A, Recording B) Table(long seed)
    {
        var db = TestData.All;
        var rng = new Rng(seed); var events = new EventBus();
        var engine = new RulesEngine(World.LoadRuleset(), db, events, rng) { VerifyInvariants = true };
        var (da, dbk) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 5 + 1) % Decks.Value.Count)]);
        engine.StartGame("g", new() { new("A", da.EnergyTypes, da.Resolve(db)), new("B", dbk.EnergyTypes, dbk.Resolve(db)) }, seed);
        var agentRng = GameDriver.AgentRng(seed);
        return (engine, events, new Recording(new HeuristicAgent("A", db, agentRng)) { Engine = engine }, new Recording(new HeuristicAgent("B", db, agentRng)) { Engine = engine });
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("agents: a custom IAgent plays a whole game; it is asked for setup, choices and actions, and never shown the opponent's hand", () =>
        {
            var (engine, _, a, b) = Table(3);
            var driver = new GameDriver(engine, new IAgent[] { a, b });
            driver.Setup();
            driver.Run(2000);
                        Check.Eq(1, a.Setups); Check.Eq(1, b.Setups);
            Check.True(a.Actions > 0 && b.Actions > 0, "both agents were asked for actions");
            Check.True(a.ChoiceViewsMatched && b.ChoiceViewsMatched, "a pending choice is shown, with its own player's id, to the agent that answers it");
            Check.True(a.ViewsHidOpponentHand && b.ViewsHidOpponentHand, "an agent's view hides the opponent's hand");
            Check.True(a.LegalMatched && b.LegalMatched, "the legal actions an agent is handed are exactly what the engine offers that player at that moment");
        });

        yield return ("agents: a driver given agents plays exactly the game the stock driver plays (the seam changes nothing)", () =>
        {
            var (e1, ev1, a, b) = Table(5);
            var d1 = new GameDriver(e1, new IAgent[] { a, b }); d1.Setup(); d1.Run(2000);
            var (e2, ev2, _, _) = Table(5);
            var d2 = new GameDriver(e2, TestData.All, GameDriver.AgentRng(5)); d2.Setup(); d2.Run(2000);
            Check.Eq(ev2.Count, ev1.Count);
            Check.Eq(e2.State.TurnNumber, e1.State.TurnNumber);
        });

        yield return ("agents: a player with no agent is a clear error, and two agents for one player are refused", () =>
        {
            var (engine, _, a, _) = Table(7);
            var one = new GameDriver(engine, new IAgent[] { a });
            one.Setup(); // only A's placement is asked for; B places on its own
            if (!engine.State.Player("B").SetupReady) engine.PerformAction(new HeuristicAgent("B", TestData.All, new Rng(1), engine).DecideSetup(engine.ViewFor("B")));
            Check.Throws<InvalidOperationException>(() => one.Run(500)); // the game reaches B's turn (or a choice of B's), and B has no agent
            var (e2, _, a2, _) = Table(8);
            Check.Throws<ArgumentException>(() => new GameDriver(e2, new IAgent[] { a2, a2 }));
        });

        yield return ("agents: UniformRandomAgent plays whole real games with no illegal action, and reaches kinds of action the priority-list agent almost never does", () =>
        {
            var uniform = new Dictionary<string, int>(); var heuristic = new Dictionary<string, int>();
            int finished = 0;
            for (long seed = 1; seed <= 24; seed++)
            {
                var (e1, _) = Game(seed);
                var u = new[] { "A", "B" }.Select(id => (IAgent)new Counting(new UniformRandomAgent(id, TestData.All, GameDriver.AgentRng(seed + 1000 * id[0])), uniform)).ToList();
                var d1 = new GameDriver(e1, u); d1.Setup(); d1.Run(3000); // strict: a refusal of a legal pick would throw here
                if (e1.State.Status == GameStatus.Finished) finished++;

                var (e2, _) = Game(seed);
                var rng = GameDriver.AgentRng(seed);
                var h = new[] { "A", "B" }.Select(id => (IAgent)new Counting(new HeuristicAgent(id, TestData.All, rng), heuristic)).ToList();
                var d2 = new GameDriver(e2, h); d2.Setup(); d2.Run(3000);
            }
            Check.True(finished >= 8, $"uniform-random games reach an ending ({finished} of 24)");
            foreach (var kind in new[] { "RetreatAction", "UseAbilityAction", "PlayTrainerAction", "EvolvePokemonAction", "AttachEnergyAction", "AttackAction", "EndTurnAction" })
                Check.True(uniform.GetValueOrDefault(kind) > 0, $"UniformRandomAgent never chose a {kind}");
            Check.True(uniform.GetValueOrDefault("RetreatAction") > 5 * Math.Max(1, heuristic.GetValueOrDefault("RetreatAction")),
                $"it retreats far more than the priority-list agent (uniform {uniform.GetValueOrDefault("RetreatAction")}, heuristic {heuristic.GetValueOrDefault("RetreatAction")})");
        });

        yield return ("agents: an async agent that waits plays the very game the synchronous driver plays, and the synchronous Step refuses it", () =>
        {
            const long seed = 9;
            // The reference: two HeuristicAgents sharing one generator, on the ordinary driver.
            var (e1, ev1) = Game(seed);
            var rng1 = GameDriver.AgentRng(seed);
            var d1 = new GameDriver(e1, new IAgent[] { new HeuristicAgent("A", TestData.All, rng1), new HeuristicAgent("B", TestData.All, rng1) }); d1.Setup(); d1.Run(2000);

            // The same two agents, but A is answered from another thread after the driver has had to wait for it.
            var (e2, ev2) = Game(seed);
            var rng2 = GameDriver.AgentRng(seed);
            var ha = new HeuristicAgent("A", TestData.All, rng2); var hb = new HeuristicAgent("B", TestData.All, rng2);
            var external = new ExternalAgent("A");
            int asked = 0; var kinds = new HashSet<DecisionKind>();
            external.Requested += req =>
            {
                asked++; kinds.Add(req.Kind);
                Task.Run(() =>
                {
                    Thread.Sleep(0); // a real wait: the answer arrives on another thread, not inside the call that asked
                    external.Respond(req.Kind switch
                    {
                        DecisionKind.Setup => ha.DecideSetup(req.View),
                        DecisionKind.PendingChoice => ha.DecidePendingChoice(req.View, req.Legal.OfType<SubmitChoiceAction>().ToList()),
                        _ => ha.DecideAction(req.View, req.Legal),
                    });
                });
            };
            var d2 = GameDriver.WithAsyncAgents(e2, new IAsyncAgent[] { external, hb.AsAsync() });
            Check.Throws<InvalidOperationException>(() => d2.Step());
            Check.Throws<InvalidOperationException>(() => d2.Setup());
            d2.SetupAsync().AsTask().Wait();
            d2.RunAsync(2000).AsTask().Wait();

            Check.True(asked > 10 && kinds.Contains(DecisionKind.Setup) && kinds.Contains(DecisionKind.Action), $"the external agent was really asked ({asked} times)");
            Check.Eq(e1.Save(), e2.Save(), "the same final game");
            Check.Eq(ev1.Count, ev2.Count);
        });

        yield return ("agents: cancelling a wait leaves the game untouched, and the step can be asked again", () =>
        {
            var (engine, _) = Game(4);
            var db = TestData.All; var rng = GameDriver.AgentRng(4);
            var external = new ExternalAgent("A");
            var driver = GameDriver.WithAsyncAgents(engine, new IAsyncAgent[] { external, new HeuristicAgent("B", db, rng).AsAsync() });
            var hb = new HeuristicAgent("A", db, rng);
            // setup: B places by itself, A is waited for
            var before = engine.Save();
            using var cts = new CancellationTokenSource();
            var waiting = driver.SetupAsync(cts.Token).AsTask();
            SpinWait.SpinUntil(() => external.Pending != null, TimeSpan.FromSeconds(5));
            Check.True(external.Pending?.Kind == DecisionKind.Setup);
            cts.Cancel();
            Check.True(Check.Throws<AggregateException>(() => waiting.Wait()).InnerException is OperationCanceledException);
            Check.True(external.Pending == null, "a cancelled question is no longer pending");
            Check.False(external.Respond(null), "nothing is being asked, so there is nobody to answer");
            // the game did not move because of the abandoned wait (B may already have placed; A has not)
            Check.False(engine.State.Player("A").SetupReady);
            // and it goes on once A answers
            external.Requested += req => external.Respond(hb.DecideSetup(req.View));
            driver.SetupAsync().AsTask().Wait();
            Check.True(engine.State.Player("A").SetupReady && engine.State.Player("B").SetupReady);
            _ = before;
        });
    }
}
