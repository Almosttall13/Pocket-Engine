using System.Globalization;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class Phase3OfferTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("OFR-3 OFR-4 Tool offers cover admitted own targets, obey capacity, project targets and preserve query state", Tools);
        yield return ("OFR-2 INT-2 canonical offer identities survive ordering, culture and JSON and intents carry no positions", Identities);
        yield return ("OFR-2 issued offer submission rejects fabricated, foreign and consumed identities without changing state", () => Offers().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult());
        yield return ("APP-4 client metrics preserve sink units, captured observer and failure isolation across the App boundary", Metrics);
    }

    private static void Tools()
    {
        foreach (int limit in new[] { 1, 2 })
        {
            var world = new World(db => db.Add(new CardDefinition
            {
                Id = "Cape", Name = "Cape", CardType = CardType.Trainer,
                Trainer = new TrainerDefinition { Kind = TrainerKind.Tool, Effects = [] },
            }), rules: rules => rules.Board.ToolsPerPokemon = limit);
            var active = world.Put("p1", "Fire", "active");
            var bench = world.Put("p1", "Water", "bench");
            var full = world.Put("p1", "Grass", "bench");
            var enemy = world.Put("p2", "Fire", "active");
            for (int i = 0; i < limit; i++)
            {
                var occupied = world.Put("p1", "Cape", "hand");
                world.Engine.PerformAction(new PlayTrainerAction("p1", occupied.InstanceId, new ChoiceData { TargetInstanceId = full.InstanceId }));
            }
            var first = world.Put("p1", "Cape", "hand");
            var second = world.Put("p1", "Cape", "hand");
            string before = JsonSerializer.Serialize(world.Engine.Save());
            int events = world.Events.Count;
            var offered = world.Engine.GenerateLegalActions("p1");
            var tools = offered.OfType<PlayTrainerAction>().ToArray();
            Check.Eq(4, tools.Length);
            Check.Eq(4, tools.Select(ActionIdentity.For).Distinct().Count());
            foreach (var card in new[] { first, second })
            {
                foreach (var target in new[] { active.InstanceId, bench.InstanceId, full.InstanceId, enemy.InstanceId, "unknown" })
                {
                    var candidate = new PlayTrainerAction("p1", card.InstanceId, new ChoiceData { TargetInstanceId = target });
                    bool eligible = target == active.InstanceId || target == bench.InstanceId;
                    Check.Eq(eligible, world.Engine.WouldAdmit(candidate, out _));
                    Check.Eq(eligible, tools.Any(tool => ActionIdentity.For(tool) == ActionIdentity.For(candidate)));
                }
            }
            Check.True(world.Engine.GenerateLegalActions("p2").Count == 0, "opponent receives no acting-seat offers");
            var view = world.Engine.ViewFor("p1");
            var request = new LocalDecision(new(new(1), 1, "p1"), new(PocketEngine.Ai.DecisionKind.Action, view, offered));
            var projected = new BattlefieldProjector(world.Db, 3).Project(new(view, [], 0, request));
            var shown = projected.Decision!.Actions.Where(action => action.Role == ActionRole.AttachTool).ToArray();
            Check.Seq(tools.Select(tool => tool.Choice!.TargetInstanceId), shown.Select(action => action.TargetCardId));
            var reordered = new LocalDecision(request.Token, new(PocketEngine.Ai.DecisionKind.Action, view, offered.Reverse().ToArray()));
            var reversed = new BattlefieldProjector(world.Db, 3).Project(new(view, [], 0, reordered));
            Check.Seq(projected.Decision.Actions.Select(action => action.Id), reversed.Decision!.Actions.Reverse().Select(action => action.Id));
            Check.True(typeof(ActionPresentation).GetProperty("ToolTargets") == null, "no projected Tool capacity rule");
            Check.Eq(before, JsonSerializer.Serialize(world.Engine.Save()));
            Check.Eq(events, world.Events.Count);
            world.Engine.PerformAction(tools[0]);
            Check.True(world.S.PendingChoice == null, "the selected single target needs no second target choice");
            Check.True(active.AttachedTools.Any(tool => tool.InstanceId == first.InstanceId));
        }
    }

    private static void Identities()
    {
        var a = new PlayTrainerAction("A", "tool", new ChoiceData { TargetInstanceId = "active" });
        var b = a with { Choice = new ChoiceData { TargetInstanceId = "bench" } };
        var ids = new[] { a, b }.ToDictionary(ActionIdentity.For);
        Check.Eq(2, ids.Count);
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Check.Eq(ActionIdentity.For(a), ActionIdentity.For(ActionJson.Deserialize(ActionJson.Serialize(a))));
            var intent = new SelectActionIntent(ActionIdentity.For(a));
            Check.Eq(intent, JsonSerializer.Deserialize<SelectActionIntent>(JsonSerializer.Serialize(intent)));
        }
        finally { CultureInfo.CurrentCulture = before; }
        Check.True(typeof(ActionPresentation).GetProperty("Index") == null);
        Check.True(typeof(SelectActionIntent).GetProperty("Index") == null);
        Check.True(typeof(MatchIntent).Assembly.GetType("PocketEngine.Presentation.AttachToolIntent") == null);
    }

    private static async Task Offers()
    {
        var rules = World.LoadRuleset();
        rules.Deck = new() { Size = 4, MaxCopiesPerCard = 4, StartingHandSize = 1 };
        var cards = new CardDatabase().Add(World.Mon("Basic", "fire", 50));
        await using var owned = new LocalGameSession(rules, cards, "offers", 17,
            new(new("A", ["fire"], [new("t:Basic", 4)]), SeatController.Human),
            new(new("B", ["fire"], [new("t:Basic", 4)]), SeatController.Human));
        IMatchSession session = owned;
        SeatUpdate update;
        while (true)
        {
            var progress = await session.AdvanceAsync();
            Check.True(progress.WaitingPlayerId != null, "fixture must reach a human decision");
            update = await session.ReadSeatAsync(progress.WaitingPlayerId!);
            if (update.Decision!.Opening is not { } opening) break;
            await session.SubmitResultAsync(update.Decision.Token, new SetupPlacementAction(update.View.ViewerId!, opening.Candidates[0].InstanceId, []));
        }
        var token = update.Decision!.Token;
        var offer = update.Decision.Request.Legal.OfType<EndTurnAction>().Single();
        var id = ActionIdentity.For(offer);
        string before = (await session.CaptureAsync()).ToJson();
        var fabricated = new PlayTrainerAction(token.ViewerId, "not-issued");
        var retained = (PlayerAction[])update.Decision.Request.Legal;
        Array.Fill(retained, fabricated);
        var injected = await session.SubmitOfferResultAsync(token, ActionIdentity.For(fabricated));
        Check.Eq(OutcomeKind.Refused, injected.Outcome.Kind);
        Check.True((await session.ReadSeatAsync(token.ViewerId)).Decision!.Request.Legal.Any(action => ActionIdentity.For(action) == id), "delivered actions cannot rewrite the issued decision");
        var invalid = await session.SubmitOfferResultAsync(token, new("fabricated"));
        Check.Eq(OutcomeKind.Refused, invalid.Outcome.Kind);
        Check.Eq("session.offer.unknown", invalid.Outcome.Message!.Key);
        var foreign = await session.SubmitOfferResultAsync(token with { SessionId = new(long.MaxValue) }, id);
        Check.Eq(OutcomeKind.StaleToken, foreign.Outcome.Kind);
        var viewer = await session.SubmitOfferResultAsync(token with { ViewerId = token.ViewerId == "A" ? "B" : "A" }, id);
        Check.Eq(OutcomeKind.StaleToken, viewer.Outcome.Kind);
        Check.Eq(before, (await session.CaptureAsync()).ToJson());
        var replies = await Task.WhenAll(session.SubmitOfferResultAsync(token, id), session.SubmitOfferResultAsync(token, id));
        Check.Eq(1, replies.Count(result => result.Outcome.Succeeded));
        Check.Eq(1, replies.Count(result => result.Outcome.Kind == OutcomeKind.StaleToken));
        string after = (await session.CaptureAsync()).ToJson();
        Check.Eq(OutcomeKind.StaleToken, (await session.SubmitOfferResultAsync(token, id)).Outcome.Kind);
        Check.Eq(after, (await session.CaptureAsync()).ToJson());
    }

    private static void Metrics()
    {
        var sink = new PocketEngine.Util.OperationMetrics();
        ClientMetrics port = sink;
        Check.True(!port.Enabled);
        using (port.Measure("disabled")) { }
        var samples = new List<PocketEngine.Util.OperationMeasurement>();
        sink.Observer = samples.Add;
        var scope = port.Measure("captured");
        sink.Observer = null;
        scope.Dispose();
        Check.Eq("captured", samples.Single().Stage);
        sink.Observer = samples.Add;
        port.Record("bytes", 42, ClientMetricUnit.Bytes);
        Check.Eq(PocketEngine.Util.MetricUnit.Bytes, samples.Last().Unit);
        sink.Observer = _ => throw new IOException("sink failed");
        port.Record("isolated", 1, ClientMetricUnit.Bytes);
        Check.Eq(1L, port.ObserverFailures);
    }
}
