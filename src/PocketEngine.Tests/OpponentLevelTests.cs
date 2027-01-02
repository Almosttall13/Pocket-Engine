using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Client.Core;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;

namespace PocketEngine.Tests;

/// <summary>The levels a new match offers (Milestone 10, C1): the packaged file, what is refused, a whole match at each, and the level kept with the match.</summary>
public static class OpponentLevelTests
{
    private const string Human = "Player 1", Computer = "Player 2";
    private static string Packaged => File.ReadAllText(Path.Combine(World.RepoRoot(), "data", "ai", "levels.json"));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Opponent levels: Easy is the simple player, Normal thinks less than Hard and reads printed numbers only, Normal is the default, and all run on this machine", () =>
        {
            var levels = OpponentLevels.Read(Packaged);
            Check.Seq(["easy", "normal", "hard", "expert"], levels.All.Select(l => l.Id));
            Check.Eq("normal", levels.DefaultId);
            Check.True(levels.Find("easy")!.Search == null && levels.Find("easy")!.SearchFor(3) == null);
            var (normal, hard) = (levels.Find("normal")!.Search!, levels.Find("hard")!.Search!);
            Check.True(normal.Iterations < hard.Iterations);
            Check.True(normal.Prior == PocketEngine.Ai.Mcts.PriorKind.Tactical && normal.Rollout == PocketEngine.Ai.Mcts.RolloutPolicy.Tactical);
            Check.Eq(hard, normal with { Iterations = hard.Iterations, Prior = PocketEngine.Ai.Mcts.PriorKind.Effects, Rollout = PocketEngine.Ai.Mcts.RolloutPolicy.Effects });
            // Expert is Hard with twice the tries, in one tree that learns from many guesses at the hidden cards.
            var expert = levels.Find("expert")!.Search!;
            Check.Eq(hard, expert with { Iterations = hard.Iterations, Determinizations = hard.Determinizations, SharedTrees = 0, RoundSize = 1 });
            Check.True(expert.Iterations == 2 * hard.Iterations && expert.SharedTrees == 1 && expert.RoundSize > 1);
            // The file is read by hand: every setting in it says what the serializer would have read.
            using (var file = System.Text.Json.JsonDocument.Parse(Packaged))
                foreach (var level in file.RootElement.GetProperty("levels").EnumerateArray())
                    if (level.TryGetProperty("search", out var settings))
                        Check.Eq(System.Text.Json.JsonSerializer.Deserialize<PocketEngine.Ai.Mcts.MctsOptions>(settings.GetRawText(), PocketEngine.Actions.ActionJson.Options), levels.Find(level.GetProperty("id").GetString())!.Search);
            var here = levels.Find("hard")!.SearchFor(99)!;
            Check.Eq(99L, here.Seed); Check.True(here.Threads >= 1 && here.Threads <= hard.Determinizations);
            here.Validate();
        });

        yield return ("Opponent levels: a file that cannot be used is refused, and content without one offers the simple player", () =>
        {
            foreach (string bad in new[] { "", "null", "{}", """{"default":"a","levels":[]}""", """{"default":"b","levels":[{"id":"a"}]}""", """{"default":"a","levels":[{"id":"a"},{"id":"a"}]}""",
                """{"default":"a","levels":[{"id":" "}]}""", """{"default":"a","levels":[null]}""", """{"default":"a","levels":[{"id":"a","search":{"iterations":0}}]}""", """{"default":"a","levels":[{"id":"a","speed":1}]}""",
                """{"default":"a","levels":[{"id":"a","search":{"rollout":"clever"}}]}""", """{"default":"a","levels":[{"id":"a","search":{"iterations":"many"}}]}""", """{"default":"a","levels":[{"id":"a","search":{"threads":2}}]}""", """{"default":"a","levels":{}}""", "[]" })
                Check.Throws<InvalidDataException>(() => OpponentLevels.Read(bad));
            Check.Seq(["easy"], OpponentLevels.Simple.All.Select(l => l.Id));
        });

        foreach (string id in new[] { "easy", "normal", "hard", "expert" })
            yield return ($"Opponent levels: a whole match against {id}, saved with its level's settings", () => WholeMatch(id).WaitAsync(TimeSpan.FromMinutes(4)).GetAwaiter().GetResult());

        yield return ("Opponent levels: a device's thinking time is measured over a whole match", () =>
        {
            var times = ClientCoreTests.Catalog().MeasureThinkingAsync("normal", 3).WaitAsync(TimeSpan.FromMinutes(2)).GetAwaiter().GetResult();
            Check.True(times.Count > 10 && times.All(t => t >= 0) && times.Max() > 1, $"{times.Count} decisions, the longest {times.DefaultIfEmpty().Max()} ms");
        });

        yield return ("Opponent levels: the session starts a match at a level, Play again and the history keep it, and an unknown one is refused", () => Session().WaitAsync(TimeSpan.FromMinutes(2)).GetAwaiter().GetResult());
    }

    private static async Task WholeMatch(string id)
    {
        var cards = TestData.Released; var level = OpponentLevels.Read(Packaged).Find(id)!;
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json"));
        LocalSeat Seat(string deckId, string player, SeatController controller)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "decks", deckId + ".json"));
            return new(new PlayerSetup(player, deck.EnergyTypes, deck.Resolve(cards)), controller);
        }
        await using var session = (LocalGameSession)LocalGameSession.Start(rules, cards, "level-" + id, 7, Seat("pikachu-ex", Human, SeatController.Human), Seat("mega-gyarados-ex", Computer, level.Controller),
            aiPlacesFirst: true, search: level.SearchFor(7));
        var script = new HeuristicAgent(Human, cards, GameDriver.AgentRng(7));
        for (int step = 0; step < 1500; step++)
        {
            var progress = await session.AdvanceAsync();
            if (progress.Status == GameStatus.Finished)
            {
                var file = await session.CaptureAsync();
                Check.Eq(level.Controller, file.Controllers[1]);
                if (level.Search != null) Check.Eq(level.Search.Iterations, LocalMatchFile.FromJson(file.ToJson()).SearchOptions!.Iterations);
                LocalMatchReplay.Verify(file.ReadRecording(), rules, cards);
                return;
            }
            if (progress.WaitingPlayerId != Human) continue;
            var update = await session.ReadSeatAsync(Human); var decision = update.Decision!; var legal = decision.Request.Legal;
            PlayerAction action = decision.Request.Kind switch
            {
                DecisionKind.Setup => script.DecideSetup(update.View),
                DecisionKind.PendingChoice => script.DecidePendingChoice(update.View, legal.OfType<SubmitChoiceAction>().ToArray()),
                _ => script.DecideAction(update.View, legal) ?? new EndTurnAction(Human),
            };
            Check.True(await session.SubmitDecisionAsync(decision.Token, action) == null);
        }
        throw new InvalidOperationException("The match did not end.");
    }

    private static async Task Session()
    {
        using var host = new ClientCoreTests.SingleThreadHost();
        long seed = 1;
        var session = await host.On(() => new ClientSession(ClientCoreTests.Catalog(), nextSeed: () => seed++) { AiPacing = TimeSpan.Zero });
        await host.On(session.AttachSurface);
        Check.Seq(["easy", "normal", "hard", "expert"], session.Levels); Check.Eq("normal", session.DefaultLevel);
        await session.StartNewMatchAsync("pikachu-ex", "honey-gather", level: "hard");
        Check.Eq("hard", session.LastDecks!.Level);
        await session.ConcedeAsync();
        await session.StartNewMatchAsync("pikachu-ex", "honey-gather"); await session.ConcedeAsync();
        Check.Seq([null, "hard"], session.History.Load().Select(r => r.Summary.Level));
        bool refused = false;
        try { await session.StartNewMatchAsync("pikachu-ex", "honey-gather", level: "impossible"); } catch (ArgumentException) { refused = true; }
        Check.True(refused && session.LastDecks!.Level == null, "nothing started");
        await session.CloseAsync();
    }
}
