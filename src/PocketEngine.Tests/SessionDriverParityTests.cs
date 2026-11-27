using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

public static class SessionDriverParityTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("OFR-12 production heuristic loop retains the synchronous driver recording and engine RNG", () => Parity(false, false).GetAwaiter().GetResult());
        yield return ("OFR-11 OFR-12 production prepared MCTS retains the synchronous driver recording and engine RNG", () => Parity(true, false).GetAwaiter().GetResult());
        yield return ("OFR-12 production prepared prior/choice MCTS retains the synchronous driver recording and engine RNG", () => Parity(true, true).GetAwaiter().GetResult());
    }
    private static async Task Parity(bool search, bool priors)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }.Select(id => DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data/decks", id + ".json"))).ToArray();
        var seats = decks.Select((deck, i) => new PlayerSetup(i == 0 ? "A" : "B", deck.EnergyTypes, deck.Resolve(TestData.Released))).ToList();
        var options = new MctsOptions { Iterations = 12, Determinizations = 3, RolloutDepth = 8, Seed = 1122,
            Prior = priors ? PriorKind.Heuristic : PriorKind.None, RolloutChoices = priors ? ChoicePolicy.Heuristic : ChoicePolicy.Random };
        var mode = search ? SeatController.Mcts : SeatController.Heuristic;
        await using var session = new LocalGameSession(rules, TestData.Released, "driver-parity", 1122, new(seats[0], mode), new(seats[1], mode), options);
        var engine = new RulesEngine(rules, TestData.Released, new EventBus(), new Rng(1122)) { RecordActions = true };
        var rng = GameDriver.AgentRng(1122);
        var samplers = search ? seats.Select(seat => new Determinizer(engine, seat.PlayerId)).ToArray() : [];
        try
        {
            var agents = seats.Select<PlayerSetup, IAgent>((seat, index) => search
                ? new MctsAgent(seat.PlayerId, TestData.Released, samplers[index], options)
                : new HeuristicAgent(seat.PlayerId, TestData.Released, rng)).ToArray();
            var driver = new GameDriver(engine, agents);
            // Match production's observation boundary: samplers must see setup/draw history from StartGame.
            engine.StartGame("driver-parity", seats, 1122);
            driver.Setup(); driver.Run(600);
            for (int i = 0; i < 602; i++) if ((await session.AdvanceAsync()).Status == GameStatus.Finished) break;
            var recording = (await session.CaptureAsync()).ReadRecording();
            var expected = engine.ExportRecording();
            for (int i = 0; i < Math.Min(expected.Actions.Count, recording.Actions.Count); i++)
                Check.Eq(ActionJson.Serialize(expected.Actions[i]), ActionJson.Serialize(recording.Actions[i]), $"driver/session action {i}");
            Check.Eq(expected.Actions.Count, recording.Actions.Count, "driver/session action count");
            Check.Eq(engine.ExportRecording().ToJson(), recording.ToJson(), "setup/actions/choices and RNG recording must agree with the legacy driver");
            Check.Eq(GameStatus.Finished, (await session.ReadSeatAsync("A")).View.Status);
        }
        finally { foreach (var sampler in samplers) sampler.Dispose(); }
    }
}
