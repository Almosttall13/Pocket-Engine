using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

public static class PreparedAgentPortTests
{
    private static readonly CardDatabase Cards = new CardDatabase().Add(World.Mon("Port Basic", "fire", 50));
    private static RulesEngine Engine()
    {
        var rules = new Ruleset { RulesetId = "port", Deck = new DeckConfig { Size = 1, MaxCopiesPerCard = 1, StartingHandSize = 1 } };
        var engine = new RulesEngine(rules, Cards, new EventBus(), new Rng(17));
        engine.StartGame("port", [new("A", ["fire"], [new("t:Port Basic", 1)]), new("B", ["fire"], [new("t:Port Basic", 1)])], 17);
        return engine;
    }
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("OFR-11 two-phase cheap-agent input owns its snapshot/offers, rejects foreign/stale/reused handles and never applies its proposal", () => Copies().GetAwaiter().GetResult());
        yield return ("OFR-11 shared two-phase port selects MCTS detached preparation and preserves its ownership/cancellation rules", () => Mcts().GetAwaiter().GetResult());
    }
    private static async Task Copies()
    {
        var engine = Engine();
        new GameDriver(engine, Cards, GameDriver.AgentRng(17)).Setup();
        string who = engine.State.ActivePlayerId!;
        string before = engine.Save();
        var view = engine.ViewFor(who); var legal = engine.GenerateLegalActions(who).ToList();
        var expected = new HeuristicAgent(who, Cards, new Rng(1)).DecideAction(view, legal);
        var agent = new HeuristicAgent(who, Cards, new Rng(1)).AsTwoPhase();
        using var prepared = agent.Prepare(new(DecisionKind.Action, view, legal));
        using var older = agent.Prepare(new(DecisionKind.Action, view, legal));
        ((IDictionary<string, PlayerView>)view.Players).Clear(); legal.Clear();
        var foreign = new HeuristicAgent(who, Cards, new Rng(1)).AsTwoPhase();
        await CheckAsync<ArgumentException>(() => foreign.DecideAsync(prepared));
        var result = await agent.DecideAsync(prepared);
        Check.Eq(ActionJson.Serialize(expected!), ActionJson.Serialize(result!));
        Check.Eq(before, engine.Save());
        await CheckAsync<InvalidOperationException>(() => agent.DecideAsync(prepared));
        await CheckAsync<InvalidOperationException>(() => agent.DecideAsync(older));
        using var cancelled = agent.Prepare(new(DecisionKind.Action, engine.ViewFor(who), engine.GenerateLegalActions(who)));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await CheckAsync<OperationCanceledException>(() => agent.DecideAsync(cancelled, cancellation.Token));
        Check.Eq(before, engine.Save());
        using var abandoned = agent.Prepare(new(DecisionKind.Action, engine.ViewFor(who), engine.GenerateLegalActions(who)));
        abandoned.Dispose();
        await CheckAsync<InvalidOperationException>(() => agent.DecideAsync(abandoned));
    }
    private static async Task Mcts()
    {
        var engine = Engine(); using var sampler = new Determinizer(engine, "A");
        var concrete = new MctsAgent("A", Cards, sampler, new MctsOptions { Iterations = 12, Determinizations = 2, RolloutDepth = 8, Seed = 17 });
        var agent = concrete.AsTwoPhase(); Check.True(ReferenceEquals(concrete, agent));
        string before = engine.Save();
        using var prepared = agent.Prepare(new(DecisionKind.Setup, engine.ViewFor("A"), []));
        var action = await agent.DecideAsync(prepared);
        Check.True(action is SetupPlacementAction { PlayerId: "A" });
        Check.Eq(before, engine.Save());
        await CheckAsync<InvalidOperationException>(() => agent.DecideAsync(prepared));
        using var cancelled = agent.Prepare(new(DecisionKind.Setup, engine.ViewFor("A"), []));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await CheckAsync<OperationCanceledException>(() => agent.DecideAsync(cancelled, cancellation.Token));
        Check.Eq(before, engine.Save());
    }
    private static async Task CheckAsync<T>(Func<Task<PlayerAction?>> action) where T : Exception
    {
        try { await action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
}
