using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Continuations;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// A copy of a game is independent and complete: <c>GameState.Clone</c> shares nothing it could change and misses nothing, and <c>RulesEngine.Fork</c> plays on exactly as the original does.
/// The checks run on positions from real seeded games (random decks from the whole pool), not on hand-picked states, so a field only some cards ever fill is still met.
/// </summary>
public static class ForkTests
{
    private sealed record Game(RulesEngine Engine, Dictionary<string, HeuristicAgent> Agents);

    private static Game Start(long seed)
    {
        var db = TestData.All;
        PlayerSetup Setup(string id, int n) { var (cards, energy) = NonInterferenceTests.RandomDeck(new Rng(seed * 101 + n), db); return new(id, energy, cards); }
        var engine = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
        engine.StartGameState("g", new() { Setup("A", 0), Setup("B", 1) }, seed, DeckRules.Scenario);
        var agents = new Dictionary<string, HeuristicAgent> { ["A"] = new("A", db, GameDriver.AgentRng(seed), engine), ["B"] = new("B", db, GameDriver.AgentRng(seed + 1), engine) };
        foreach (var (id, agent) in agents) engine.PerformAction(agent.DecideSetup(engine.ViewFor(id)));
        return new(engine, agents);
    }

    private static PlayerAction Decide(Game g)
    {
        var actor = g.Engine.State.PendingChoice?.PlayerId ?? g.Engine.State.ActivePlayerId!;
        var view = g.Engine.ViewFor(actor);
        return g.Engine.State.PendingChoice != null ? g.Agents[actor].DecidePendingChoice(view) : g.Agents[actor].DecideAction(view) ?? new EndTurnAction(actor);
    }

    /// <summary>The positions of seeded games: the engine as it stands before every `stride`-th action. Use each one before asking for the next.</summary>
    private static IEnumerable<(RulesEngine Engine, PlayerAction Next)> Positions(int games, int stride, int maxSteps = 400)
    {
        for (long seed = 1; seed <= games; seed++)
        {
            var g = Start(seed);
            for (int step = 0; step < maxSteps && g.Engine.State.Status == GameStatus.InProgress; step++)
            {
                var action = Decide(g);
                if (step % stride == 0) yield return (g.Engine, action);
                g.Engine.PerformAction(action);
            }
        }
    }

    // ---- what "shares nothing it could change" means, checked by walking both object graphs ----

    private static bool IsMutable(Type t)
    {
        if (t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal)) return false;
        if (t.IsArray || typeof(IDictionary).IsAssignableFrom(t) || (typeof(IEnumerable).IsAssignableFrom(t) && t.IsGenericType && t.GetGenericTypeDefinition() is var d &&
            (d == typeof(List<>) || d == typeof(HashSet<>) || d == typeof(SortedSet<>) || d == typeof(Queue<>) || d == typeof(Stack<>)))) return true;
        // A class with a public setter that is not init-only can be edited after it is built.
        return t.IsClass && t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(p => p.SetMethod is { IsPublic: true } s && !s.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)));
    }

    /// <summary>Every difference in value, and every place the two graphs share something that can be edited. An object that cannot be edited (init-only tags, records) may be shared, and is not entered.</summary>
    private static void Walk(object? a, object? b, string path, List<string> problems)
    {
        if (a == null || b == null) { if (a != b) problems.Add($"{path}: {(a == null ? "null" : "a value")} became {(b == null ? "null" : "a value")}"); return; }
        var type = a.GetType();
        if (type != b.GetType()) { problems.Add($"{path}: type {type.Name} became {b.GetType().Name}"); return; }
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || (type.IsValueType && !type.IsGenericType)) { if (!a.Equals(b)) problems.Add($"{path}: {a} became {b}"); return; }
        if (ReferenceEquals(a, b)) { if (IsMutable(type)) problems.Add($"{path}: the copy shares a {type.Name} with the original"); return; }
        if (a is IDictionary da)
        {
            var db = (IDictionary)b;
            if (da.Count != db.Count) { problems.Add($"{path}: {da.Count} entries became {db.Count}"); return; }
            foreach (var key in da.Keys) { if (!db.Contains(key)) problems.Add($"{path}[{key}]: missing"); else Walk(da[key], db[key], $"{path}[{key}]", problems); }
            return;
        }
        if (a is IEnumerable ea)
        {
            var la = ea.Cast<object?>().ToList(); var lb = ((IEnumerable)b).Cast<object?>().ToList();
            if (la.Count != lb.Count) { problems.Add($"{path}: {la.Count} items became {lb.Count}"); return; }
            for (int i = 0; i < la.Count; i++) Walk(la[i], lb[i], $"{path}[{i}]", problems);
            return;
        }
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod != null))
            Walk(p.GetValue(a), p.GetValue(b), $"{path}.{p.Name}", problems);
    }

    /// <summary>Properties of the state classes that hold something editable: each must be copied by hand. A new one fails <c>the list of editable members</c> until it is added to Clone and to this list.</summary>
    private static readonly string[] Editable =
    {
        "CardInstance.AbilitiesUsedThisTurn", "CardInstance.AttachedEnergy", "CardInstance.AttachedTools", "CardInstance.AttackCostModifiers", "CardInstance.Denials",
        "CardInstance.IncomingDamageImmunities", "CardInstance.IncomingDamageModifiers", "CardInstance.IncomingEffectImmunities", "CardInstance.OutgoingDamageModifiers",
        "CardInstance.Reactions", "CardInstance.RetreatCostModifiers", "CardInstance.StatusConditions", "CardInstance.Under", "ContinuationStack.Deferred",
        "ContinuationStack.Frames", "GameState.Continuations", "GameState.Players", "GameState.StadiumInPlay", "GameState.TurnOrder", "PlayerState.Active",
        "PlayerState.AttackUseTurns", "PlayerState.AttackUseTurnsSaved", "PlayerState.Bench", "PlayerState.CardRegister", "PlayerState.Deck", "PlayerState.Denials", "PlayerState.RentalRegister", "PlayerState.TakenCards", "PlayerState.GivenAwayCardIds",
        "PlayerState.Discard", "PlayerState.EnergyDiscard", "PlayerState.EnergyTypes", "PlayerState.Hand", "PlayerState.KnockedOutByAttackTypes",
        "PlayerState.KnockedOutByAttackTypesSaved", "PlayerState.QueuedEnergy", "PlayerState.RerollAbilitiesUsedThisTurn", "PlayerState.RerollAbilitiesUsedThisTurnSaved", "PlayerState.SpotReactions", "PlayerState.SpotReactionsSaved", "PlayerState.TeamAttackCostModifiers", "PlayerState.TeamIncomingDamageModifiers",
        "PlayerState.TeamExtraPicks", "PlayerState.TeamExtraPicksSaved", "PlayerState.TeamOutgoingDamageModifiers", "StadiumInPlay.AbilityUsedOnTurn",
    };

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Clone: every editable member of the state classes is copied by hand, and the list of them is current", () =>
        {
            var found = new[] { typeof(GameState), typeof(PlayerState), typeof(CardInstance), typeof(StadiumInPlay), typeof(ContinuationStack) }
                .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod != null && IsMutable(p.PropertyType)).Select(p => $"{t.Name}.{p.Name}"))
                .OrderBy(x => x, StringComparer.Ordinal).ToList();
            Console.WriteLine("#   " + string.Join(", ", found));
            Check.Seq(Editable.OrderBy(x => x, StringComparer.Ordinal), found, "a state class gained (or lost) an editable member: copy it in Clone() and list it in ForkTests.Editable");
        });

        yield return ("Clone: a copy of a real position equals it everywhere and shares nothing editable", () =>
        {
            int n = 0;
            foreach (var (engine, _) in Positions(games: 24, stride: 7))
            {
                var problems = new List<string>();
                Walk(engine.State, engine.State.Clone(), "state", problems);
                Check.True(problems.Count == 0, $"position {n}: " + string.Join("\n  ", problems.Take(8)));
                n++;
            }
            Check.True(n > 100, $"enough positions were looked at ({n})");
        });

        yield return ("Clone: the walker notices a copy that shares a list, loses a value or shares a card (it is not vacuous)", () =>
        {
            var (engine, _) = Positions(games: 3, stride: 20).Skip(2).First();
            var original = engine.State;
            var mine = original.Players["A"];
            var shallow = original.Clone(); shallow.Players["A"].Hand = mine.Hand;
            var p1 = new List<string>(); Walk(original, shallow, "state", p1);
            Check.True(p1.Any(x => x.Contains("shares a List")), "a shared hand list is reported: " + string.Join("; ", p1.Take(3)));
            var lost = original.Clone(); lost.Players["B"].Points += 1; lost.TurnNumber += 1;
            var p2 = new List<string>(); Walk(original, lost, "state", p2);
            Check.True(p2.Count == 2, "two changed values are reported: " + string.Join("; ", p2));
            var sharedCard = original.Clone(); sharedCard.Players["A"].Hand[0] = mine.Hand[0];
            var p3 = new List<string>(); Walk(original, sharedCard, "state", p3);
            Check.True(p3.Any(x => x.Contains("shares a CardInstance")), "a shared card is reported: " + string.Join("; ", p3.Take(3)));
        });

        yield return ("Fork: the copy saves exactly as the original does, and changing one leaves the other as it was", () =>
        {
            int n = 0;
            foreach (var (engine, action) in Positions(games: 12, stride: 9))
            {
                var before = engine.Save();
                var fork = engine.Fork();
                Check.Eq(before, fork.Save(), "a fork saves identically (state and RNG position)");
                fork.PerformAction(action);
                Check.Eq(before, engine.Save(), "acting on the fork leaves the original untouched");
                n++;
            }
            Check.True(n > 50, $"enough positions ({n})");
        });

        yield return ("Fork: original and copy given the same actions play out identically, events and draws included", () =>
        {
            for (long seed = 1; seed <= 8; seed++)
            {
                var g = Start(seed);
                var busB = new EventBus();
                RulesEngine? twin = null;
                for (int step = 0; step < 400 && g.Engine.State.Status == GameStatus.InProgress; step++)
                {
                    var action = Decide(g);
                    if (step == 25) twin = g.Engine.Fork(busB); // forked mid-game; from here every action goes to both
                    var real = g.Engine.PerformAction(action);
                    if (twin != null)
                    {
                        var copy = twin.PerformAction(action);
                        Check.Seq(real.Events.Select(e => e.Type + " " + System.Text.Json.JsonSerializer.Serialize(e.Payload)), copy.Events.Select(e => e.Type + " " + System.Text.Json.JsonSerializer.Serialize(e.Payload)), $"seed {seed} step {step}: the same events");
                    }
                }
                if (twin != null) Check.Eq(g.Engine.Save(), twin.Save(), $"seed {seed}: the same game at the end");
            }
        });

        yield return ("Fork: not from an event listener, and the original's listeners and log stay with the original", () =>
        {
            var g = Start(3);
            var bus = new EventBus();
            var engine = new RulesEngine(World.LoadRuleset(), TestData.All, bus, new Rng(3)) { VerifyInvariants = true, AllowScenarios = true };
            engine.Load(g.Engine.Save());
            int heard = 0; string? refused = null;
            bus.On("*", _ => { heard++; try { engine.Fork(); } catch (InvalidOperationException ex) { refused ??= ex.Message; } });
            var fork = engine.Fork();
            int logged = bus.Count;
            fork.PerformAction(Decide(new Game(fork, g.Agents)));
            Check.Eq(logged, bus.Count, "the fork's events did not reach the original's bus");
            Check.Eq(0, heard, "the fork's events did not reach the original's listeners");
            engine.PerformAction(Decide(new Game(engine, g.Agents)));
            Check.True(heard > 0 && refused != null && refused.Contains("Fork"), "a listener may not fork: " + refused);
        });

        yield return ("Fork: costs a small fraction of a save and load", () =>
        {
            var (engine, _) = Positions(games: 6, stride: 1).Skip(40).First();
            const int N = 300;
            var load = new RulesEngine(World.LoadRuleset(), TestData.All, new EventBus(), new Rng(1)) { VerifyInvariants = true, AllowScenarios = true };
            for (int i = 0; i < 20; i++) { load.Load(engine.Save()); engine.Fork(); } // warm up
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < N; i++) { load.Load(engine.Save()); }
            double saveLoad = sw.Elapsed.TotalMilliseconds / N;
            sw.Restart();
            for (int i = 0; i < N; i++) engine.Fork();
            double fork = sw.Elapsed.TotalMilliseconds / N;
            Console.WriteLine($"#   copy cost: Save+Load {saveLoad * 1000:F0} us, Fork {fork * 1000:F1} us ({saveLoad / fork:F0}x)");
            Check.True(fork * 3 < saveLoad, $"Fork ({fork * 1000:F1} us) is at least 3x cheaper than Save+Load ({saveLoad * 1000:F0} us)");
        });
    }
}
