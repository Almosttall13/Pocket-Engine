using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The search player: that it only ever plays what the engine offers, that its simulated games never break the engine, that a decision is reproducible (and the same on any number of threads), and that
/// what it decides cannot depend on cards it may not see. Strength is NOT tested here (it takes hundreds of games: see <c>arena</c> in the CLI).
/// </summary>
public static class MctsTests
{
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static MctsOptions Small(long seed = 1, int iterations = 24, int dets = 3, int threads = 1, RolloutPolicy rollout = RolloutPolicy.UniformRandom, bool verify = true) =>
        new() { Iterations = iterations, Determinizations = dets, RolloutDepth = 12, Threads = threads, Seed = seed, Rollout = rollout, VerifyInvariants = verify };

    /// <summary>A game started and played `steps` decisions by heuristic agents, with a sampler for each seat.</summary>
    /// <summary>
    /// A game still going after `steps` decisions with a real choice to make. The pre-constructed decks sometimes end a seeded game in a few turns (one Basic, a Pokemon returned to the hand),
    /// so a seed that does not give such a position is replaced by the next one that does (seed + 1000, + 2000 ...): the same seed always gives the same position.
    /// </summary>
    private static (RulesEngine Engine, Determinizer ForA, Determinizer ForB) MidGame(long seed, int steps)
    {
        for (int attempt = 0; ; attempt++)
        {
            var g = MidGameOf(seed + attempt * 1000L, steps);
            var actor = g.Engine.State.PendingChoice?.PlayerId ?? g.Engine.State.ActivePlayerId;
            if (attempt >= 30 || (g.Engine.State.Status == GameStatus.InProgress && actor != null && g.Engine.GenerateLegalActions(actor).Count >= 3)) return g;
        }
    }

    private static (RulesEngine Engine, Determinizer ForA, Determinizer ForB) MidGameOf(long seed, int steps)
    {
        var db = TestData.All;
        var (a, b) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 5 + 1) % Decks.Value.Count)]);
        var engine = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(seed)) { VerifyInvariants = true };
        var samplers = (new Determinizer(engine, "A"), new Determinizer(engine, "B"));
        engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
        var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed));
        driver.Setup();
        driver.Run(steps);
        return (engine, samplers.Item1, samplers.Item2);
    }

    /// <summary>The next decision of the game's current actor, asked of `agent`.</summary>
    private static PlayerAction Decide(RulesEngine engine, IAgent agent)
    {
        var who = agent.PlayerId;
        var view = engine.ViewFor(who);
        if (engine.State.PendingChoice != null) return agent.DecidePendingChoice(view, engine.GenerateLegalActions(who).OfType<SubmitChoiceAction>().ToList());
        return agent.DecideAction(view, engine.GenerateLegalActions(who)) ?? new EndTurnAction(who);
    }

    private static string Actor(RulesEngine e) => e.State.PendingChoice?.PlayerId ?? e.State.ActivePlayerId!;

    /// <summary>Wraps an agent to keep every search report it made, so a test can look at them.</summary>
    private sealed class Recording : IAgent
    {
        private readonly MctsAgent _inner;
        public List<MctsSearchReport> Reports { get; } = new();
        public int Decisions { get; private set; }
        public Recording(MctsAgent inner) => _inner = inner;
        public string PlayerId => _inner.PlayerId;
        public SetupPlacementAction DecideSetup(GameView view) => _inner.DecideSetup(view);
        public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal) { var r = _inner.DecidePendingChoice(view, legal); Note(); return r; }
        public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal) { var r = _inner.DecideAction(view, legal); Note(); return r; }
        private void Note() { Decisions++; if (_inner.LastSearch != null) Reports.Add(_inner.LastSearch); }
    }

    /// <summary>The same cards in other places: the opponent's hand and deck, and the viewer's deck, are dealt out again. Same ids, same cards, different arrangement.</summary>
    private static RulesEngine Rearranged(RulesEngine source, string viewer, int salt)
    {
        var twin = source.Fork();
        foreach (var p in twin.State.Players.Values)
        {
            bool own = p.PlayerId == viewer;
            var cards = new Rng(salt + p.PlayerId.Length).Shuffle((own ? p.Deck : p.Hand.Concat(p.Deck).ToList()));
            if (cards.Count < 2) continue;
            int handCount = p.Hand.Count;
            if (!own) p.Hand = cards.Take(handCount).ToList();
            p.Deck = cards.Skip(own ? 0 : handCount).ToList();
        }
        return twin;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("MCTS: over whole games against a heuristic player, every decision is one the engine offered, no simulated game ever breaks the engine, and the game finishes", () =>
        {
            var db = TestData.All; int decisions = 0, searches = 0;
            foreach (var rollout in new[] { RolloutPolicy.UniformRandom, RolloutPolicy.Heuristic })
                for (long seed = 1; seed <= 3; seed++)
                {
                    var (a, b) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 5 + 1) % Decks.Value.Count)]);
                    var engine = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(seed)) { VerifyInvariants = true };
                    var mcts = new Recording(new MctsAgent("A", db, new Determinizer(engine, "A"), Small(seed, rollout: rollout)));
                    engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
                    var driver = new GameDriver(engine, new IAgent[] { mcts, new HeuristicAgent("B", db, GameDriver.AgentRng(seed)) });
                    driver.Setup();
                    driver.Run(260); // the driver is strict: an action the engine refuses would throw here
                    decisions += mcts.Decisions; searches += mcts.Reports.Count;
                    foreach (var r in mcts.Reports)
                    {
                        Check.Eq(0, r.Failed, $"seed {seed}: {r.Failed} simulated games failed");
                        Check.True(r.Iterations == 24, $"every iteration of the budget ran ({r.Iterations})");
                        Check.True(r.Root.Count >= 2 && r.Root.Sum(x => x.Visits) == 24, "the visits at the root add up to the iterations");
                    }
                }
            Check.True(decisions > 60 && searches > 30, $"{decisions} decisions, {searches} searched: too few to mean anything");
        });

        yield return ("MCTS: with one legal action it plays it at once without searching, and with several it searches and plays one of them", () =>
        {
            var (engine, forA, forB) = MidGame(4, 30);
            var who = Actor(engine); var sampler = who == "A" ? forA : forB;
            var agent = new MctsAgent(who, TestData.All, sampler, Small());
            var legal = engine.GenerateLegalActions(who);
            var only = new List<PlayerAction> { legal[0] };
            Check.True(ReferenceEquals(agent.DecideAction(engine.ViewFor(who), only), legal[0]));
            Check.True(agent.LastSearch == null, "one legal action needs no search");
            Check.True(agent.DecideAction(engine.ViewFor(who), new List<PlayerAction>()) == null, "nothing legal: null, the driver ends the turn");
            if (legal.Count > 1 && engine.State.PendingChoice == null)
            {
                var chosen = agent.DecideAction(engine.ViewFor(who), legal);
                Check.True(legal.Contains(chosen!) && agent.LastSearch != null && ReferenceEquals(agent.LastSearch.Chosen, chosen));
            }
        });

        yield return ("MCTS: the same game, seed and budget give the same decision and the same counts - on one thread or on several", () =>
        {
            int compared = 0;
            for (long seed = 1; seed <= 4; seed++)
            {
                var (engine, forA, forB) = MidGame(seed, 36);
                var who = Actor(engine); var sampler = who == "A" ? forA : forB;
                var legal = engine.GenerateLegalActions(who).Where(a => engine.State.PendingChoice == null || a is SubmitChoiceAction).ToList();
                if (legal.Count < 2) continue;
                string Run(int threads, int dets)
                {
                    var agent = new MctsAgent(who, TestData.All, sampler, Small(seed: 9, iterations: 30, dets: dets, threads: threads, verify: false));
                    var chosen = agent.DecideAction(engine.ViewFor(who), legal);
                    return ActionJson.Serialize(chosen!) + "|" + string.Join(",", agent.LastSearch!.Root.Select(r => $"{r.Visits}/{r.MeanValue:F6}"));
                }
                Check.Eq(Run(1, 3), Run(1, 3), "the same settings, run twice");
                Check.Eq(Run(1, 4), Run(3, 4), "one thread and three give the same counts");
                compared++;
            }
            Check.True(compared >= 3);
        });

        yield return ("MCTS: NO LEAK - the decision is the same in two real games that look the same to the player and differ in the hidden cards and the next dice", () =>
        {
            int compared = 0;
            for (long seed = 1; seed <= 6; seed++)
            {
                var (engine, forA, forB) = MidGame(seed, 30 + (int)seed * 4);
                if (engine.State.Status != GameStatus.InProgress) continue;
                var who = Actor(engine);
                var twin = Rearranged(engine, who, 11);
                Check.Eq(JsonShow(engine.ViewFor(who)), JsonShow(twin.ViewFor(who)), "the twin looks the same to the player");
                var twinRng = (IRandomProvider)typeof(RulesEngine).GetField("_rng", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(twin)!;
                for (int i = 0; i < 13; i++) twinRng.Next();
                var legal = engine.GenerateLegalActions(who).Where(a => engine.State.PendingChoice == null || a is SubmitChoiceAction).ToList();
                if (legal.Count < 2) continue;
                MctsAgent Agent(RulesEngine e) => new(who, TestData.All, new Determinizer(e, who), Small(seed: 5, iterations: 40, dets: 4, verify: false));
                var (agentReal, agentTwin) = (Agent(engine), Agent(twin));
                var (x, y) = (agentReal.DecideAction(engine.ViewFor(who), legal), agentTwin.DecideAction(twin.ViewFor(who), legal));
                Check.Eq(ActionJson.Serialize(x!), ActionJson.Serialize(y!), $"seed {seed}: the decision depends on what the player cannot see");
                Check.Seq(agentReal.LastSearch!.Root.Select(r => (r.Visits, r.MeanValue)), agentTwin.LastSearch!.Root.Select(r => (r.Visits, r.MeanValue)), "and so do the counts");
                compared++;
            }
            Check.True(compared >= 4, $"only {compared} comparisons");
        });

        yield return ("MCTS: two searching players finish whole games between them (pending choices, promotions and all) under every invariant check", () =>
        {
            var db = TestData.All; int finished = 0;
            for (long seed = 1; seed <= 3; seed++)
            {
                var (a, b) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 5 + 1) % Decks.Value.Count)]);
                var engine = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(seed)) { VerifyInvariants = true };
                var agents = new IAgent[]
                {
                    new MctsAgent("A", db, new Determinizer(engine, "A"), new MctsOptions { Iterations = 12, Determinizations = 2, RolloutDepth = 8, Seed = seed, VerifyInvariants = true }),
                    new MctsAgent("B", db, new Determinizer(engine, "B"), new MctsOptions { Iterations = 12, Determinizations = 2, RolloutDepth = 8, Seed = seed + 1, Rollout = RolloutPolicy.Heuristic }),
                };
                engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
                var driver = new GameDriver(engine, agents);
                driver.Setup();
                int steps = driver.Run(120);
                Check.True(steps >= 40 || engine.State.Status == GameStatus.Finished, $"seed {seed}: only {steps} steps");
                finished++;
            }
            Check.Eq(3, finished);
        });

        yield return ("MCTS: an agent refuses a sampler made for the other player, and bad settings are refused", () =>
        {
            var (engine, forA, _) = MidGame(2, 10);
            Check.Throws<ArgumentException>(() => new MctsAgent("B", TestData.All, forA));
            foreach (var bad in new Action[]
            {
                () => new MctsAgent("A", TestData.All, forA, new MctsOptions { Iterations = 0 }),
                () => new MctsAgent("A", TestData.All, forA, new MctsOptions { Determinizations = 0 }),
                () => new MctsAgent("A", TestData.All, forA, new MctsOptions { Threads = 0 }),
                () => new MctsAgent("A", TestData.All, forA, new MctsOptions { Exploration = -1 }),
                () => new MctsAgent("A", TestData.All, forA, new MctsOptions { TimeBudget = TimeSpan.Zero }),
            }) Check.Throws<ArgumentOutOfRangeException>(bad);
        });

        yield return ("MCTS: a time budget stops the search on time, and never before it has made one playout", () =>
        {
            var (engine, forA, forB) = MidGame(3, 30);
            var who = Actor(engine); var sampler = who == "A" ? forA : forB;
            var legal = engine.GenerateLegalActions(who).Where(a => engine.State.PendingChoice == null || a is SubmitChoiceAction).ToList();
            if (legal.Count < 2) return;
            var agent = new MctsAgent(who, TestData.All, sampler, new MctsOptions { Iterations = 1_000_000, Determinizations = 2, TimeBudget = TimeSpan.FromMilliseconds(150), RolloutDepth = 8 });
            agent.DecideAction(engine.ViewFor(who), legal);
            var r = agent.LastSearch!;
            Check.True(r.Iterations >= 2 && r.Iterations < 1_000_000, $"{r.Iterations} iterations");
            Check.True(r.Elapsed < TimeSpan.FromSeconds(5), $"took {r.Elapsed}");
        });

        yield return ("MCTS evaluation: a finished game is 1, 0 or one half; an open one is between, higher for the side ahead on points and lower for the side behind", () =>
        {
            var (engine, _, _) = MidGame(5, 40);
            var db = TestData.All; var s = engine.State.Clone();
            s.Status = GameStatus.InProgress; s.WinnerId = null;
            double evenA = MctsEvaluation.Of(s, "A", db, 3), evenB = MctsEvaluation.Of(s, "B", db, 3);
            Check.True(evenA > 0 && evenA < 1 && evenB > 0 && evenB < 1);
            s.Player("A").Points += 1; // the same board, one point more for A
            Check.True(MctsEvaluation.Of(s, "A", db, 3) > evenA, "a point up is worth more");
            Check.True(MctsEvaluation.Of(s, "B", db, 3) < evenB, "and the same point is worth less to the other side");
            s.Status = GameStatus.Finished; s.WinnerId = "A";
            Check.Eq(1.0, MctsEvaluation.Of(s, "A", db, 3)); Check.Eq(0.0, MctsEvaluation.Of(s, "B", db, 3));
            s.WinnerId = null;
            Check.Eq(0.5, MctsEvaluation.Of(s, "A", db, 3));
        });

        yield return ("State fingerprint: a copy, a reload and a different random stream all have the same one; fingerprinting never changes the game it reads", () =>
        {
            foreach (var (engine, _, _) in new[] { MidGame(1, 40), MidGame(2, 70), MidGame(3, 25) })
            {
                var before = engine.Save();
                var fp = StateFingerprint.Of(engine.State);
                Check.Eq(before, engine.Save(), "fingerprinting must not touch the game");
                Check.Eq(fp, StateFingerprint.Of(engine.Fork().State), "a fork is the same position");
                Check.Eq(fp, StateFingerprint.Of(engine.ForkWith(null, new Rng(99)).State), "the dice are not part of the position");
                var loaded = new RulesEngine(World.LoadRuleset(), TestData.All, new EventBus(), new Rng(1)); loaded.Load(before);
                Check.Eq(fp, StateFingerprint.Of(loaded.State), "a saved and loaded game is the same position");
            }
        });

        yield return ("State fingerprint: the shallow canonical copy writes exactly the bytes the old deep-copy-and-sort did, and leaves the live game's order alone", () =>
        {
            foreach (var (engine, _, _) in new[] { MidGame(1, 60), MidGame(2, 80), MidGame(5, 100) })
            {
                var state = engine.State;
                var live = state.Players.Values.Select(p => string.Join(",", p.Hand.Concat(p.Discard).Concat(p.Bench).Select(c => c.InstanceId))).ToList();
                var deep = state.Clone();
                foreach (var p in deep.Players.Values) { p.Bench = BenchSlots.Of(p.Bench.OrderBy(c => c.InstanceId, StringComparer.Ordinal)); p.Discard.Sort((a, b) => string.CompareOrdinal(a.InstanceId, b.InstanceId)); p.Hand.Sort((a, b) => string.CompareOrdinal(a.InstanceId, b.InstanceId)); p.EnergyDiscard.Sort(StringComparer.Ordinal); }
                var oldBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(deep, SaveGameJson.Options);
                var newBytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(state.WithCanonicalPileOrder(), SaveGameJson.Options);
                Check.True(oldBytes.AsSpan().SequenceEqual(newBytes), "the shallow canonical copy serialises to the same bytes as the sorted deep copy");
                Check.True(newBytes.Length > 8192, $"the document ({newBytes.Length} bytes) is larger than the hashing buffer, so refilling it is exercised");
                Check.Seq(live, state.Players.Values.Select(p => string.Join(",", p.Hand.Concat(p.Discard).Concat(p.Bench).Select(c => c.InstanceId))).ToList(), "the live game's pile order is untouched");
            }
        });

        yield return ("State fingerprint: the order of the Bench, the discard pile and the hand does not matter; the deck's order, and every real difference, does", () =>
        {
            int checkedMutations = 0, orderChecks = 0;
            foreach (var (engine, _, _) in new[] { MidGame(1, 60), MidGame(2, 80), MidGame(4, 90), MidGame(5, 100), MidGame(6, 70) })
            {
                var state = engine.State; var fp = StateFingerprint.Of(state);
                foreach (var p in state.Players.Values.Where(x => x.Active != null))
                {
                    GameState Mutated(Action<PlayerState> change) { var c = state.Clone(); change(c.Player(p.PlayerId)); return c; }
                    // order only: the same position
                    // the Bench reversed and moved to the far slots, leaving a gap at the front: no reaction waits on a Bench spot here, so no slot matters
                    if (p.Bench.Count >= 2) { Check.Eq(fp, StateFingerprint.Of(Mutated(x => { var cards = x.Bench.ToList(); x.Bench.Clear(); for (int i = 0; i < cards.Count; i++) x.Bench.Place(cards[i], cards.Count - i); })), "bench order and slots"); orderChecks++; }
                    if (p.Discard.Count >= 2) { Check.Eq(fp, StateFingerprint.Of(Mutated(x => x.Discard.Reverse())), "discard order"); orderChecks++; }
                    if (p.Hand.Count >= 2) { Check.Eq(fp, StateFingerprint.Of(Mutated(x => x.Hand.Reverse())), "hand order"); orderChecks++; }
                    // everything else: a different position
                    var different = new Dictionary<string, Action<PlayerState>>
                    {
                        ["damage"] = x => x.Active!.Damage += 10,
                        ["energy"] = x => x.Active!.AttachedEnergy.Add("fire"),
                        ["points"] = x => x.Points += 1,
                        ["energy this turn"] = x => x.EnergyAttachedThisTurn += 1,
                        ["supporter this turn"] = x => x.SupportersPlayedThisTurn += 1,
                    };
                    if (p.Hand.Count >= 1) different["card in hand"] = x => x.Hand.RemoveAt(0);
                    if (p.Discard.Count >= 1) different["card in discard"] = x => x.Discard.RemoveAt(0);
                    if (p.Bench.Count >= 1) different["bench"] = x => x.Bench.RemoveAt(0);
                    if (!p.Active!.StatusConditions.Contains(StatusCondition.Poisoned)) different["status"] = x => x.Active!.StatusConditions.Add(StatusCondition.Poisoned);
                    if (p.Deck.Select(c => c.DefinitionKey).Distinct().Count() >= 2) // a deck of copies has no other order
                        different["deck order"] = x => { var d = x.Deck; int k = 1; while (d[k].DefinitionKey == d[0].DefinitionKey) k++; (d[0], d[k]) = (d[k], d[0]); };
                    foreach (var (name, change) in different)
                    {
                        Check.True(fp != StateFingerprint.Of(Mutated(change)), $"a change of '{name}' must change the fingerprint");
                        checkedMutations++;
                    }
                }
                var turn = state.Clone(); turn.TurnNumber += 1;
                Check.True(fp != StateFingerprint.Of(turn), "the turn number"); checkedMutations++;
            }
            Check.True(orderChecks >= 8, $"only {orderChecks} order-only changes checked");
            Check.True(checkedMutations >= 40, $"only {checkedMutations} differences checked");
        });

        yield return ("State fingerprint: two orders of the same moves reach the same fingerprint exactly when they reach the same position - and a merged position offers the same moves", () =>
        {
            int pairs = 0, merged = 0;
            for (long seed = 1; seed <= 16; seed++)
            {
                var (engine, _, _) = MidGame(seed, 20 + (int)seed * 9);
                if (engine.State.Status != GameStatus.InProgress || engine.State.PendingChoice != null) continue;
                var who = engine.State.ActivePlayerId!;
                var legal = engine.GenerateLegalActions(who).Where(a => a is not EndTurnAction && a is not AttackAction).ToList();
                for (int i = 0; i < legal.Count && i < 6; i++)
                    for (int j = i + 1; j < legal.Count && j < 8; j++)
                    {
                        RulesEngine? After(PlayerAction first, PlayerAction second)
                        {
                            var g = engine.ForkWith(null, new Rng(7)); g.VerifyInvariants = true;
                            if (!g.TryPerformAction(first, out _, out _) || g.State.PendingChoice != null) return null;
                            return g.TryPerformAction(second, out _, out _) && g.State.PendingChoice == null ? g : null; // the second move must still be legal after the first
                        }
                        var (ab, ba) = (After(legal[i], legal[j]), After(legal[j], legal[i]));
                        if (ab == null || ba == null) continue;
                        pairs++;
                        if (StateFingerprint.Of(ab.State) == StateFingerprint.Of(ba.State))
                        {
                            merged++;
                            var (la, lb) = (ab.GenerateLegalActions(who).Select(MctsSearchKey).OrderBy(x => x).ToList(), ba.GenerateLegalActions(who).Select(MctsSearchKey).OrderBy(x => x).ToList());
                            Check.Seq(la, lb, $"seed {seed}: a merged position must offer the same moves");
                        }
                    }
            }
            Check.True(pairs >= 20, $"only {pairs} pairs of moves in both orders"); // 20-card precon hands offer fewer commuting pairs than the old decks did (30)
            Check.True(merged >= 8, $"only {merged} merged: the fingerprint should recognise most commuting moves");
        });

        yield return ("MCTS: the search table merges orders - the positions it knows are fewer than the moves it tried, and never more than the iterations", () =>
        {
            int checkedSearches = 0, merges = 0;
            // Seeds 1-8, not 1-4: which seeded mid-games reach a position where two move orders meet depends on the cards played earlier in them. Until Quick-Grow Extract moved to a play
            // condition (2026-11-16) seed 3 supplied the merges; once the no-op play was gone its game went another way and seed 7 supplies them. A wider range keeps the test about the
            // table, not about one seed's luck.
            for (long seed = 1; seed <= 8; seed++)
            {
                var (engine, forA, forB) = MidGame(seed, 24 + (int)seed * 10);
                if (engine.State.Status != GameStatus.InProgress || engine.State.PendingChoice != null) continue;
                var who = engine.State.ActivePlayerId!; var sampler = who == "A" ? forA : forB;
                var legal = engine.GenerateLegalActions(who);
                if (legal.Count < 4) continue;
                var agent = new MctsAgent(who, TestData.All, sampler, Small(seed: 3, iterations: 120, dets: 2, verify: false));
                agent.DecideAction(engine.ViewFor(who), legal);
                var r = agent.LastSearch!;
                Check.True(r.States >= 2 && r.States <= r.Iterations + 2, $"{r.States} positions for {r.Iterations} iterations");
                merges += r.Merges;
                checkedSearches++;
            }
            Check.True(checkedSearches >= 2);
            Check.True(merges > 0, "no two routes ever met in any search");
        });

        yield return ("MCTS shared trees: what a player knows is one position whatever is hidden, every sample has it, and a visible difference makes another", () =>
        {
            int seen = 0;
            for (long seed = 1; seed <= 6; seed++)
            {
                var (engine, forA, forB) = MidGame(seed, 30);
                var who = Actor(engine); var known = StateFingerprint.Of(engine.State, who);
                Check.Eq(known, StateFingerprint.Of(Rearranged(engine, who, 11).State, who), "hidden cards dealt again");
                for (int i = 0; i < 4; i++) Check.Eq(known, StateFingerprint.Of((who == "A" ? forA : forB).Sample(new Rng(i)).State, who), "a sample");
                string other = engine.State.OpponentOf(who).PlayerId;
                var (hurt, fewer, mine) = (engine.Fork(), engine.Fork(), engine.Fork());
                hurt.State.Player(other).Active!.Damage += 10;
                Check.True(StateFingerprint.Of(hurt.State, who) != known, "damage shows");
                if (fewer.State.Player(other).Deck.Count > 0) { fewer.State.Player(other).Deck.RemoveAt(0); Check.True(StateFingerprint.Of(fewer.State, who) != known, "the size of a deck shows"); }
                if (mine.State.Player(who).Hand.Count > 0) { mine.State.Player(who).Hand.RemoveAt(0); Check.True(StateFingerprint.Of(mine.State, who) != known, "one's own hand shows"); seen++; }
            }
            Check.True(seen >= 4);
        });

        yield return ("MCTS shared trees: whole games without a failed search, the full budget spent, the same on any number of threads, and no leak", () =>
        {
            MctsOptions Shared(int trees, int threads = 1, bool verify = false, int round = 1) => Small(seed: 5, iterations: 42, dets: 8, threads: threads, verify: verify) with { SharedTrees = trees, RoundSize = round, Prior = PriorKind.Effects, Rollout = RolloutPolicy.Effects, RolloutChoices = ChoicePolicy.Heuristic };
            int reports = 0;
            foreach (var (seed, trees, round) in new[] { (3L, 1, 1), (4L, 3, 1), (5L, 1, 8) })
            {
                var decisions = new List<MctsDecisionRecord>();
                MctsArena.PlayGame(MctsArena.Mcts(TestData.All, Shared(trees, verify: true, round: round), decisions.Add), MctsArena.Heuristic(TestData.All), seed, Decks.Value[(int)seed], Decks.Value[(int)seed * 3], World.LoadRuleset(), TestData.All, 600);
                foreach (var r in decisions.Where(d => d.Report != null).Select(d => d.Report!))
                { reports++; Check.Eq(0, r.Failed); Check.Eq(42, r.Iterations); Check.Eq(42, r.Root.Sum(x => x.Visits)); }
            }
            Check.True(reports > 15, $"{reports} searches");
            var (engine, _, _) = MidGame(1, 16); // early enough that the game is still open
            var who = Actor(engine); var twin = Rearranged(engine, who, 11);
            string Run(RulesEngine e, int threads, int trees = 3, int round = 1)
            {
                var agent = new MctsAgent(who, TestData.All, new Determinizer(e, who), Shared(trees, threads, round: round));
                var legal = e.GenerateLegalActions(who).Where(a => e.State.PendingChoice == null || a is SubmitChoiceAction).ToList();
                agent.DecideAction(e.ViewFor(who), legal);
                return string.Join(",", agent.LastSearch!.Root.Select(r => $"{r.Visits}/{r.MeanValue:F6}"));
            }
            Check.Eq(Run(engine, 1), Run(engine, 3)); Check.Eq(Run(engine, 1), Run(twin, 1), "the decision depends on what the player cannot see");
            // One tree in rounds: its threads change nothing, and a round is not the same search as one try at a time.
            Check.Eq(Run(engine, 1, 1, 8), Run(engine, 4, 1, 8)); Check.Eq(Run(engine, 4, 1, 8), Run(twin, 4, 1, 8)); Check.True(Run(engine, 1, 1, 8) != Run(engine, 1, 1), Run(engine, 1, 1, 8) + " | " + Run(engine, 1, 1));
            Check.Throws<ArgumentOutOfRangeException>(() => (Small() with { RoundSize = 8 }).Validate());
            Check.Throws<ArgumentOutOfRangeException>(() => (Small() with { SharedTrees = 4 }).Validate());
        });

        yield return ("MCTS: NO LEAK OF DICE - a position decided by a coin flip is decided the same whether the real game's next flips are all heads or all tails", () =>
        {
            // p1's Active can use a safe attack, or a gamble that does a lot on heads. The real game's coins are scripted: heads for ever in one world, tails for ever in the other.
            // What the player knows is the same in both, so a player that cannot see the coming dice must decide the same: it may not "know" the gamble pays.
            (RulesEngine Engine, CardDatabase Db, string Who) Build(bool heads)
            {
                var w = new World(db => db.Add(World.Mon("Coiner", "fire", 100, new()
                {
                    new AttackDefinition { Id = "safe", Cost = new(), Damage = 30 },
                    new AttackDefinition { Id = "gamble", Cost = new(), Damage = 0, Effects = new() { new EffectData { Type = "FlipCoins", Coins = NumberOrKeyword.OfNumber(1),
                        OnHeads = new() { new EffectData { Type = "Damage", Target = new EffectTarget { Keyword = "defendingActive" }, Amount = NumberOrKeyword.OfNumber(120) } } } } },
                })));
                for (int i = 0; i < 400; i++) w.Rng.Coins.Enqueue(heads);
                w.Put("p1", "Coiner", "active"); w.Put("p2", "Big", "active");
                return (w.Engine, w.Db, "p1");
            }
            var results = new List<string>();
            foreach (var heads in new[] { true, false })
            {
                var (engine, db, who) = Build(heads);
                var agent = new MctsAgent(who, db, new Determinizer(engine, who), new MctsOptions { Iterations = 80, Determinizations = 3, RolloutDepth = 6, Seed = 4, Rollout = RolloutPolicy.UniformRandom });
                var legal = engine.GenerateLegalActions(who);
                Check.True(legal.OfType<AttackAction>().Count() >= 2, "the position offers both attacks");
                var chosen = agent.DecideAction(engine.ViewFor(who), legal)!;
                results.Add(ActionJson.Serialize(chosen) + "|" + string.Join(",", agent.LastSearch!.Root.Select(r => $"{r.Visits}/{r.MeanValue:F6}")));
            }
            Check.Eq(results[0], results[1], "the decision depends on the real game's next coin flips");
        });

        yield return ("Arena: a result does not depend on how many games run at once, and swapping the two sides swaps the result", () =>
        {
            var db = TestData.All; var rules = World.LoadRuleset();
            var (h, u) = (MctsArena.Heuristic(db), MctsArena.UniformRandom(db));
            var one = MctsArena.Play(h, u, 6, 3, rules, db, Decks.Value, maxSteps: 400, parallelGames: 1);
            var many = MctsArena.Play(h, u, 6, 3, rules, db, Decks.Value, maxSteps: 400, parallelGames: 4);
            Check.Eq((one.Wins, one.Losses, one.Draws), (many.Wins, many.Losses, many.Draws), "parallel games change nothing");
            var swapped = MctsArena.Play(u, h, 6, 3, rules, db, Decks.Value, maxSteps: 400, parallelGames: 2);
            Check.Eq((one.Wins, one.Losses), (swapped.Losses, swapped.Wins), "the same games, seen from the other side");
            Check.Eq(12, one.Games);
            var (lo, hi) = one.Interval95();
            Check.True(lo <= one.Score && one.Score <= hi && lo >= 0 && hi <= 1);
        });
    }

    private static string MctsSearchKey(PlayerAction a) => ActionJson.Serialize(a);
    private static string JsonShow(object o) => System.Text.Json.JsonSerializer.Serialize(o, o.GetType(), new System.Text.Json.JsonSerializerOptions { IncludeFields = true });
}
