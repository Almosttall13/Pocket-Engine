using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>Full games driven only through GenerateLegalActions/PerformAction, like the CLI's random agent.</summary>
public static class SmokeTests
{
    private static (string Log, int Steps, int Choices, string? Winner) Play(int seed)
    {
        CardInstance.ResetInstanceCounterForTests();
        var db = new CardDatabase()
            .Add(Mon("Striker", "fire", 60, new() { new AttackDefinition { Id = "hit", Cost = new() { "fire" }, Damage = 30 } }))
            .Add(Mon("Zapper", "water", 70, new() { new AttackDefinition { Id = "zap", Cost = new() { "water" }, Damage = 20,
                Effects = new() { E("EnergyDiscard", "activeOpponent", energyType: "random", amount: 1), E("Heal", "chooseOwn", amount: 10) } } }))
            .Add(new CardDefinition { Id = "Swap", Name = "Swap", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Item, Effects = new() { E("Switch", "self", chooser: "controller") } } })
            .Add(new CardDefinition { Id = "Bolt", Name = "Bolt", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Item, Effects = new() { E("Damage", "activeOpponent", amount: 20), E("ApplyStatus", "chooseOpponent", status: "poisoned") } } });
        var events = new EventBus(); var rng = new Rng(seed);
        var engine = new RulesEngine(World.LoadRuleset(), db, events, rng) { VerifyInvariants = true, AllowScenarios = true };
        var deck = new List<DeckListEntry> { new(World.K("Striker"), 8), new(World.K("Zapper"), 8), new(World.K("Swap"), 2), new(World.K("Bolt"), 2) };
        engine.StartGameState("g", new() { new PlayerSetup("p1", new() { "fire", "water" }, deck), new PlayerSetup("p2", new() { "fire", "water" }, deck) }, seed, DeckRules.Scenario);

        foreach (var ps in engine.State.Players.Values.ToList())
        {
            var basics = ps.Hand.Where(c => db.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic).ToList();
            engine.Act(new SetupPlacementAction(ps.PlayerId, basics[0].InstanceId, basics.Skip(1).Take(3).Select(b => b.InstanceId).ToList()));
        }

        var pick = new Random(seed * 7919 + 1);
        int steps = 0, choices = 0;
        while (engine.State.Status != GameStatus.Finished && steps++ < 1500)
        {
            var actor = engine.State.PendingChoice?.PlayerId ?? engine.State.ActivePlayerId!;
            var legal = engine.GenerateLegalActions(engine.State, actor).ToList();
            if (legal.Count == 0) throw new Exception($"no legal actions for {actor} (status {engine.State.Status}, pending {engine.State.PendingChoice?.Kind})");
            var action = legal[pick.Next(legal.Count)];
            if (action is SubmitChoiceAction) choices++;
            engine.Act(action);
        }
        var log = string.Join("|", events.GetLog().Select(e => e.Type + (e.Type == "ChoicePending" ? ":" + e.Payload["contextId"] : "")));
        return (log, steps, choices, engine.State.WinnerId);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("smoke: 40 seeded random games finish without an engine error; choices of every kind are answered", () =>
        {
            int finished = 0, choices = 0;
            for (int seed = 1; seed <= 40; seed++)
            {
                var (_, steps, c, winner) = Play(seed);
                if (winner != null) finished++;
                choices += c;
            }
            Check.True(finished >= 30, $"only {finished}/40 games reached a winner");
            Check.True(choices > 20, $"only {choices} choices were exercised");
        });

        yield return ("smoke: the same seed replays to an identical event sequence, including every contextId (determinism)", () =>
        {
            for (int seed = 1; seed <= 10; seed++)
            {
                var a = Play(seed); var b = Play(seed);
                Check.Eq(a.Log, b.Log, $"seed {seed}");
                Check.Eq(a.Winner, b.Winner);
            }
        });
    }
}
