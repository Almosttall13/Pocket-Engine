using System.Globalization;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Tests;

public static class ResponseValidationTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("INT-7 typed validation maps affected fields and localizable category text without changing admission data", () =>
        {
            var resolver = new PocketEngine.App.Presentation.EnglishTextResolver(CultureInfo.InvariantCulture);
            foreach (var (engine, expected) in new (ActionValidation, ResponseField[])[]
            {
                (ActionValidation.Incomplete("response.active.required"), [ResponseField.OpeningActive]),
                (ActionValidation.Illegal("response.bench.limit", new ValidationNumber("maximum", 3), new ValidationNumber("actual", 4)), [ResponseField.OpeningBench]),
                (ActionValidation.Illegal("response.duplicate"), [ResponseField.OpeningActive, ResponseField.OpeningBench]),
                (ActionValidation.Incomplete("response.allocation.remaining", new ValidationNumber("expected", 3), new ValidationNumber("actual", 1)), [ResponseField.Response]),
                (ActionValidation.Illegal("FUTURE_CODE"), [ResponseField.Response]),
                (ActionValidation.Ok, []),
            })
            {
                var view = ResponseValidationAdapter.ToView(engine);
                Check.Seq(expected, view.Fields);
                Check.Eq(engine.Code, view.Code);
                Check.Eq(engine.Status == ValidationStatus.Ok, view.CanSubmit);
                string text = resolver.Resolve(view.FieldMessage);
                Check.True(view.Status == ResponseStatus.Ok ? text.Length == 0 : text.StartsWith(view.Status == ResponseStatus.Incomplete ? "Incomplete answer:" : "Invalid answer:", StringComparison.Ordinal));
                var restored = JsonSerializer.Deserialize<ResponseValidation>(JsonSerializer.Serialize(view))!;
                Check.Seq(view.Fields, restored.Fields); Check.Eq(text, resolver.Resolve(restored.FieldMessage));
            }
        });
        yield return ("SES-6 player-facing session and controller submission APIs accept IDs and typed responses, never engine actions", () =>
        {
            foreach (var type in new[] { typeof(IMatchSession), typeof(LocalGameSession), typeof(DetachedMatchSession), typeof(MatchController) })
                foreach (var method in type.GetMethods().Where(method => method.IsPublic && method.Name.StartsWith("Submit", StringComparison.Ordinal)))
                    Check.True(method.GetParameters().All(parameter => !typeof(PlayerAction).IsAssignableFrom(parameter.ParameterType)), type.Name + "." + method.Name);
            Check.True(typeof(IMatchSession).GetMethod("SubmitResponseResultAsync") != null);
            Check.True(typeof(IMatchSession).GetMethod("SubmitResultAsync") == null);
        });
        yield return ("OFR-6 OFR-8 choice dry runs cover every kind, classify incomplete and illegal, and agree with admission without localized data", Choices);
        yield return ("OFR-4 OFR-6 opening dry runs preserve state RNG events and refuse foreign viewers with typed bounds", Opening);
        yield return ("OFR-6 INT-3 session draft validation is pure, token scoped and submission revalidates the same typed response", () => Session().GetAwaiter().GetResult());
        yield return ("OFR-5 combinatorial targets publish one action followed by a bounded pending choice rather than target products", Combinations);
    }
    private static void Combinations()
    {
        var target = new EffectTarget { Spec = new QueryTarget(
            new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(["active", "bench"]), Owner = "self" },
            new SelectionSpec { Cardinality = new PlayerChoiceCardinality(1, 2), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller }) };
        var world = new World(db => db.Add(World.TrainerCard("HealTwo", new EffectData { Type = "Heal", Amount = NumberOrKeyword.OfNumber(10), Target = target })));
        world.Put("p1", "Fire", "active"); world.Put("p1", "Water", "bench"); world.Put("p1", "Grass", "bench"); world.Put("p1", "Big", "bench");
        world.Put("p2", "Fire", "active");
        foreach (var card in world.P1.AllBoardPokemon()) card.Damage = 10;
        var healer = world.Put("p1", "HealTwo", "hand");
        var offered = world.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Where(action => action.HandCardInstanceId == healer.InstanceId).ToArray();
        Check.Eq(1, offered.Length); Check.True(offered[0].Choice == null);
        world.Engine.PerformAction(offered[0]);
        var pending = world.S.PendingChoice;
        Check.True(pending != null && pending.Kind == "select");
        Check.Eq(4, pending!.Candidates.Count);
        var answers = world.Engine.GenerateLegalActions("p1");
        Check.True(answers.Count > 0 && answers.Count <= pending.Candidates.Count + 2);
        foreach (var answer in answers) Check.True(world.Engine.DryRun("p1", answer).Status == ValidationStatus.Ok);
        Check.True(world.Engine.GenerateLegalActions("p2").Count == 0);
    }
    private static void Choices()
    {
        foreach (string kind in new[] { "instance", "attack", "confirm", "mode", "order", "energyType", "select", "distribute" })
        {
            var pending = new PendingChoice { PlayerId = "A", ContextId = "choice", Kind = kind,
                Options = ["a", "b"], Candidates = [new("a", 2), new("b", 2)], MinCount = 1, MaxCount = 2,
                Cardinality = kind == "distribute" ? new DistributeCardinality(2) : new PlayerChoiceCardinality(1, 2) };
            ChoiceResponse valid = kind switch
            {
                "energyType" => ChoiceResponse.ForEnergyType("choice", "a"),
                "order" => ChoiceResponse.ForInstances("choice", ["b", "a"]),
                "select" => ChoiceResponse.ForSelected("choice", [new("a")]),
                "distribute" => ChoiceResponse.ForAllocations("choice", [new("a", 2)]),
                _ => ChoiceResponse.ForInstance("choice", "a"),
            };
            ChoiceResponse incomplete = kind switch
            {
                "select" => ChoiceResponse.ForSelected("choice", []),
                "distribute" => ChoiceResponse.ForAllocations("choice", [new("a")]),
                _ => new() { ContextId = "choice" },
            };
            string before = JsonSerializer.Serialize(pending);
            Check.Eq(ValidationStatus.Ok, ChoiceResolver.DryRun(pending, valid).Status, kind);
            Check.Eq(ValidationStatus.Incomplete, ChoiceResolver.DryRun(pending, incomplete).Status, kind);
            Check.True(ChoiceResolver.Check(pending, incomplete) != null);
            Check.Eq(ValidationStatus.Illegal, ChoiceResolver.DryRun(pending, withContext("stale")).Status);
            Check.Eq(ValidationStatus.Incomplete, ChoiceResolver.DryRun(pending, null).Status);
            Check.Eq(before, JsonSerializer.Serialize(pending));
            var data = ChoiceResolver.DryRun(pending, incomplete);
            Check.True(!JsonSerializer.Serialize(data).Contains("Invalid choice", StringComparison.Ordinal));
            if (kind is "instance" or "select" or "distribute") Check.True(data.Arguments.OfType<ValidationNumber>().Any());

            ChoiceResponse withContext(string context) => new() { ContextId = context, InstanceIds = valid.InstanceIds,
                Selected = valid.Selected, Allocations = valid.Allocations, EnergyType = valid.EnergyType };
        }
        var allocation = new PendingChoice { PlayerId = "A", ContextId = "c", Kind = "distribute", Options = [],
            Candidates = [new("a", 2)], Cardinality = new DistributeCardinality(3, 1) };
        Check.Eq(ValidationStatus.Illegal, ChoiceResolver.DryRun(allocation, ChoiceResponse.ForAllocations("c", [new("a", 2)])).Status);
        Check.Eq(ValidationStatus.Illegal, ChoiceResolver.DryRun(allocation, ChoiceResponse.ForAllocations("c", [new("a", int.MaxValue), new("a", int.MaxValue)])).Status);
    }

    private static void Opening()
    {
        var cards = new CardDatabase().Add(World.Mon("Basic", "fire", 50));
        var rules = World.LoadRuleset(); rules.Deck = new() { Size = 4, MaxCopiesPerCard = 4, StartingHandSize = 1 };
        var events = new EventBus();
        var engine = new RulesEngine(rules, cards, events, new PocketEngine.Util.Rng(17));
        engine.StartGame("dry", [new("A", ["fire"], [new("t:Basic", 4)]), new("B", ["fire"], [new("t:Basic", 4)])], 17);
        string before = engine.Save(); int count = events.Count;
        var valid = new SetupPlacementAction("A", engine.ViewFor("A").Player("A").Hand[0].InstanceId, []);
        Check.Eq(ValidationStatus.Ok, engine.DryRun("A", valid).Status);
        Check.Eq(ValidationStatus.Incomplete, engine.DryRun("A", valid with { ActiveInstanceId = "" }).Status);
        Check.Eq(ValidationStatus.Illegal, engine.DryRun("B", valid).Status);
        var tooMany = engine.DryRun("A", valid with { BenchInstanceIds = ["x", "y", "z", "w"] });
        Check.Eq(ValidationStatus.Illegal, tooMany.Status);
        Check.True(tooMany.Arguments.OfType<ValidationNumber>().Any(argument => argument.Name == "maximum"));
        var culture = CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es"); Check.Eq("response.ok", engine.DryRun("A", valid).Code); }
        finally { CultureInfo.CurrentCulture = culture; }
        Check.Eq(before, engine.Save()); Check.Eq(count, events.Count);
    }

    private static async Task Session()
    {
        var cards = new CardDatabase().Add(World.Mon("Basic", "fire", 50));
        var rules = World.LoadRuleset(); rules.Deck = new() { Size = 4, MaxCopiesPerCard = 4, StartingHandSize = 1 };
        await using var owned = new LocalGameSession(rules, cards, "draft", 17,
            new(new("A", ["fire"], [new("t:Basic", 4)]), SeatController.Human), new(new("B", ["fire"], [new("t:Basic", 4)]), SeatController.Human));
        IMatchSession session = owned;
        var progress = await session.AdvanceAsync(); var read = await session.ReadSeatAsync(progress.WaitingPlayerId!);
        var token = read.Decision!.Token;
        string before = (await session.CaptureAsync()).ToJson();
        var incomplete = new PlaceOpeningIntent("", []);
        var validation = await session.ValidateResponseResultAsync(token, incomplete);
        Check.Eq(ResponseStatus.Incomplete, validation.Value!.Status);
        var refusal = await session.SubmitResponseResultAsync(token, incomplete);
        Check.Eq(ResponseStatus.Incomplete, refusal.Outcome.Validation!.Status);
        Check.Eq(before, (await session.CaptureAsync()).ToJson());
        var staleQuery = await session.ValidateResponseResultAsync(token with { DecisionId = 100 }, incomplete);
        Check.Eq(OutcomeKind.StaleToken, staleQuery.Outcome.Kind);
        Check.Eq(TokenValidity.Invalid, staleQuery.Outcome.TokenValidity);
        Check.Eq(before, (await session.CaptureAsync()).ToJson());
        var valid = new PlaceOpeningIntent(read.Decision.Opening!.Candidates[0].InstanceId, []);
        Check.True((await session.ValidateResponseResultAsync(token, valid)).Value!.CanSubmit);
        Check.True((await session.SubmitResponseResultAsync(token, valid)).Outcome.Succeeded);
        Check.Eq(OutcomeKind.StaleToken, (await session.SubmitResponseResultAsync(token, valid)).Outcome.Kind);
    }
}
