using System.Globalization;
using System.Reflection;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Tests;

public static class PresentationBoundaryTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("APP-2 APP-9 PRS-1 Presentation assembly and all model properties are engine-free and platform-neutral", () =>
        {
            var assembly = typeof(BattlefieldPresentation).Assembly;
            Check.Eq("PocketEngine.Presentation", assembly.GetName().Name);
            Check.True(assembly.GetReferencedAssemblies().All(a => !a.Name!.StartsWith("PocketEngine", StringComparison.Ordinal)
                && !a.Name.StartsWith("System.Windows", StringComparison.Ordinal) && !a.Name.StartsWith("System.Drawing", StringComparison.Ordinal)));
            var project = XDocument.Load(Path.Combine(World.RepoRoot(), "src/PocketEngine.Presentation/PocketEngine.Presentation.csproj"));
            Check.True(!project.Descendants().Any(e => e.Name.LocalName is "ProjectReference" or "PackageReference" or "FrameworkReference" or "Reference" or "UseWindowsForms" or "UseWPF"));
            foreach (var type in assembly.GetExportedTypes())
                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)) VerifyProperty(property.PropertyType, assembly);
            Check.Eq(typeof(ChoiceAnswer), typeof(AnswerChoiceIntent).GetProperty("Response")!.PropertyType);
        });
        yield return ("PRS-7 PRS-8 semantic values map explicitly and answers preserve IDs, multiplicity and malformed fields for engine admission", () =>
        {
            foreach (var value in Enum.GetValues<EnergyType>()) Check.Eq(value.ToString(), PresentationAdapter.ToView(value).ToString());
            foreach (var value in Enum.GetValues<StatusCondition>()) Check.Eq(value.ToString(), PresentationAdapter.ToView(value).ToString());
            foreach (var value in Enum.GetValues<ChoiceKind>()) Check.Eq(value.ToString(), PresentationAdapter.ToView(value).ToString());
            foreach (var value in Enum.GetValues<GameStatus>()) Check.Eq(value.ToString(), PresentationAdapter.ToView(value).ToString());
            foreach (var value in Enum.GetValues<TurnPhase>()) Check.Eq(value.ToString(), PresentationAdapter.ToView(value).ToString());
            foreach (var value in Enum.GetValues<WinReason>()) Check.Eq(value.ToString(), PresentationAdapter.ToView(value).ToString());
            Check.True(!typeof(ActionPresentation).GetProperties().Any(p => p.Name is "IsAttack" or "IsRetreat" or "ConfirmsEndTurn" or "IsEnergyAttachment" or "PlaysToTrainerZone"));
            var choices = new[]
            {
                ChoiceResponse.ForInstances("c", ["second", "first"]), ChoiceResponse.ForEnergyType("c", "water"),
                ChoiceResponse.ForSelected("c", [new Candidate(CandidateIds.Card("visible"), 2), new Candidate(CandidateIds.Energy("host", "water"), 1)]),
                ChoiceResponse.ForAllocations("c", [new Candidate("target", 3)]),
                new ChoiceResponse { ContextId = "stale", InstanceIds = ["mismatch"], Selected = [new Candidate("invalid", -1)], EnergyType = "unknown", Allocations = [] },
            };
            foreach (var response in choices)
                Check.Eq(JsonSerializer.Serialize(response), JsonSerializer.Serialize(PresentationAdapter.ToEngine(PresentationAdapter.ToView(response))));
            Check.Throws<ArgumentOutOfRangeException>(() => PresentationAdapter.ToView((ChoiceKind)999));
        });
        yield return ("PRS-9 every English template validates typed arguments, rejects malformed messages and renders user data literally", () =>
        {
            var resolver = new EnglishTextResolver(CultureInfo.GetCultureInfo("es"));
            foreach (var template in EnglishTextResolver.Templates)
            {
                var args = template.Value.Arguments.Select(pair => SampleArgument(pair.Key, pair.Value)).ToArray();
                resolver.Resolve(MessageRef.Create(template.Key, args));
                if (args.Length > 0)
                {
                    Check.Throws<InvalidDataException>(() => resolver.Resolve(MessageRef.Create(template.Key, args.Skip(1).ToArray())));
                    var wrong = args.ToArray(); wrong[0] = args[0] is NumberArgument ? new TextArgument(args[0].Name, "wrong") : new NumberArgument(args[0].Name, 1);
                    Check.Throws<InvalidDataException>(() => resolver.Resolve(MessageRef.Create(template.Key, wrong)));
                }
            }
            Check.Throws<InvalidDataException>(() => resolver.Resolve(MessageRef.Create("not-a-message")));
            Check.Throws<InvalidDataException>(() => resolver.Resolve(new MessageRef("empty", default)));
            Check.Throws<InvalidDataException>(() => resolver.Resolve(MessageRef.Create("content.text", new TextArgument("text", "one"), new TextArgument("text", "two"))));
            Check.Eq("{untrusted}", resolver.Text("content.text", new TextArgument("text", "{untrusted}")));
            var message = MessageRef.Create("history.recent", new MessageListArgument("events",
                [MessageRef.Create("history.turn", new NumberArgument("turn", 4), new TextArgument("player", "A"))], MessageListStyle.Bullets));
            var copy = JsonSerializer.Deserialize<MessageRef>(JsonSerializer.Serialize(message))!;
            Check.Eq("Turno 4 — A", resolver.Resolve(copy), "Spanish words the key from data/locales/messages.es.json");
            var english = new EnglishTextResolver(CultureInfo.GetCultureInfo("en"));
            Check.Eq("Turn 4 — A", english.Resolve(copy));
            foreach (string key in new[] { "session.stale", "session.foreign", "session.refused" })
            {
                var refusal = DecisionRefusal.FromMessage(key, stale: key == "session.stale");
                Check.Eq(key, refusal.MessageReference!.Key);
                Check.Eq(refusal.Message, english.Resolve(refusal.MessageReference), "the refusal's own text is the English wording");
                Check.Eq(key == "session.stale", refusal.IsStale);
            }
            try { LocalMatchFile.FromJson("{}"); throw new Exception("Missing version was accepted"); }
            catch (InvalidDataException error)
            {
                var reference = MessageErrors.Reference(error)!;
                Check.Eq("file.version.missing", reference.Key);
                Check.Eq(error.Message, english.Resolve(reference));
            }
        });
        yield return ("LIF-6 PRS-3 PRS-9 PRS-12 culture-independent projection preserves engine state, requests and recordings and scopes messages to visible data", () =>
            CheckCulture().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult());
        yield return ("PRS-15 PRS-12 event identity uses engine sequence and publication revision, with typed category, severity and redacted messages", CheckEvents);
    }

    private static void VerifyProperty(Type type, Assembly owner)
    {
        if (type.IsArray) { VerifyProperty(type.GetElementType()!, owner); return; }
        if (type.IsGenericType) foreach (var argument in type.GetGenericArguments()) VerifyProperty(argument, owner);
        Check.True(type.Assembly == owner || !type.Assembly.GetName().Name!.StartsWith("PocketEngine", StringComparison.Ordinal), "Engine type in presentation property: " + type);
        Check.True(type.Namespace?.StartsWith("System.Windows", StringComparison.Ordinal) != true && type.Namespace?.StartsWith("System.Drawing", StringComparison.Ordinal) != true);
    }
    private static MessageArgument SampleArgument(string name, Type type) => type == typeof(TextArgument) ? new TextArgument(name, "visible")
        : type == typeof(NumberArgument) ? new NumberArgument(name, 3)
        : type == typeof(EnergyArgument) ? new EnergyArgument(name, PocketEngine.Presentation.EnergyType.Water)
        : type == typeof(StatusArgument) ? new StatusArgument(name, PocketEngine.Presentation.StatusCondition.Poisoned)
        : type == typeof(ReasonArgument) ? new ReasonArgument(name, PocketEngine.Presentation.WinReason.Points)
        : type == typeof(NestedMessageArgument) ? new NestedMessageArgument(name, MessageRef.Empty)
        : type == typeof(MessageListArgument) ? new MessageListArgument(name, [], MessageListStyle.Comma)
        : type == typeof(StandingEffectArgument) ? new StandingEffectArgument(name, "Damage", 10, "detail", 2, true)
        : throw new Exception("Uncovered message argument type: " + type);

    private static async Task CheckCulture()
    {
        string root = World.RepoRoot();
        var cards = TestData.Released;
        var rules = Ruleset.LoadFromFile(Path.Combine(root, "data/rulesets/pocket-v2.json"));
        LocalSeat Seat(string player, string deckId)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(root, "data/decks", deckId + ".json"));
            return new(new PlayerSetup(player, deck.EnergyTypes, deck.Resolve(cards)), SeatController.Human);
        }
        await using var session = LocalGameSession.Start(rules, cards, "locale-proof", 1122, Seat("A", "honey-gather"), Seat("B", "mega-greninja-ex"));
        var progress = await session.AdvanceAsync();
        string viewer = progress.WaitingPlayerId!;
        var update = await session.ReadSeatAsync(viewer);
        var recording = (await session.CaptureAsync()).ToJson();
        var en = new BattlefieldProjector(cards, 3, culture: CultureInfo.GetCultureInfo("en"));
        var es = new BattlefieldProjector(cards, 3, culture: CultureInfo.GetCultureInfo("es"));
        var fr = new BattlefieldProjector(cards, 3, culture: CultureInfo.GetCultureInfo("fr"));
        string snapshot = JsonSerializer.Serialize(update.View);
        var first = en.Project(update, revision: 7);
        var second = fr.Project(update, revision: 7);
        Check.Eq(JsonSerializer.Serialize(InvariantFaceFields(first)), JsonSerializer.Serialize(InvariantFaceFields(second)),
            "a language without a message catalog falls back to English messages, and every nonlocalized face field stays invariant; only printed names/rules may translate");
        var spanish = es.Project(update, revision: 7);
        Check.Eq(JsonSerializer.Serialize(first.Decision!.PromptMessage), JsonSerializer.Serialize(spanish.Decision!.PromptMessage), "the message keys and arguments are the same in every language");
        Check.True(spanish.Decision.Prompt.StartsWith("Elige tu Pokémon Activo", StringComparison.Ordinal), "Spanish words them: " + spanish.Decision.Prompt);
        Check.Eq(first.Decision.Token, spanish.Decision.Token);
        Check.Eq(recording, (await session.CaptureAsync()).ToJson()); Check.Eq(snapshot, JsonSerializer.Serialize(update.View));
        var repeated = (await session.ReadSeatAsync(viewer)).Decision;
        Check.Eq(JsonSerializer.Serialize(update.Decision), JsonSerializer.Serialize(repeated));
        Check.True(!ReferenceEquals(update.Decision, repeated), "delivered decisions are owned copies with stable values");
        Check.True(first.Decision!.PromptMessage.Key == "decision.opening" && first.Hand.Cards.All(card => card.DescriptionMessage.Key == "card.description"));
        Check.Eq(7L, first.Revision);
        var original = CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ja"); Check.Eq(JsonSerializer.Serialize(first), JsonSerializer.Serialize(en.Project(update, revision: 7))); }
        finally { CultureInfo.CurrentCulture = original; }
    }

    private static BattlefieldPresentation InvariantFaceFields(BattlefieldPresentation model)
    {
        CardPresentation Card(CardPresentation card) => card.Face is not { } face ? card : card with
        {
            Face = face with
            {
                Name = "", RulesText = "",
                Attacks = face.Attacks.Select(row => row with { Name = "", Text = "" }).ToImmutableArray(),
                Abilities = face.Abilities.Select(row => row with { Name = "", Text = "" }).ToImmutableArray(),
                Tools = face.Tools.Select(tool => tool with { Name = "", Text = "" }).ToImmutableArray(),
            },
        };
        PokemonSlotPresentation Slot(PokemonSlotPresentation slot) => slot with { Pokemon = slot.Pokemon is { } card ? Card(card) : null };
        PlayerBoardPresentation Board(PlayerBoardPresentation board) => board with
        {
            Active = Slot(board.Active), Bench = board.Bench.Select(Slot).ToImmutableArray(), Discard = board.Discard.Select(Card).ToImmutableArray(),
        };
        return model with
        {
            Player = Board(model.Player), Opponent = Board(model.Opponent), Hand = new(model.Hand.Cards.Select(Card).ToImmutableArray()),
            Stadium = model.Stadium is { } stadium ? stadium with { Card = Card(stadium.Card) } : null,
            Decision = model.Decision is { } decision ? decision with
            {
                Opening = decision.Opening is { } opening ? opening with { Candidates = opening.Candidates.Select(Card).ToImmutableArray() } : null,
            } : null,
        };
    }

    private static void CheckEvents()
    {
        var cards = new CardDatabase().Add(World.Mon("Visible", "fire", 80));
        var view = new GameView("history", "A", GameStatus.InProgress, TurnPhase.Action, 2, "A", null, null, ["A", "B"], null,
            new Dictionary<string, PlayerView>
            {
                ["A"] = new("A", [EnergyType.Fire], 0, null, [], [], 0, 10, [], [], null, true, []),
                ["B"] = new("B", [EnergyType.Water], 0, null, [], [], 1, 10, [], [], null, true, []),
            }, null);
        var bus = new EventBus();
        bus.Emit(CardDrawn.Of("B", "secret-instance"));
        bus.Emit(new TurnStarted("A", 2, "fire"));
        var history = new MatchHistory(cards, CultureInfo.GetCultureInfo("es"));
        history.Add(new SeatUpdate(view, bus.GetLogFor("A"), bus.Count, null), 12);
        var frame = history.Snapshot();
        Check.Seq(bus.GetLog().Select(e => e.Seq), frame.PresentedEvents.Select(e => e.EventSequence));
        Check.True(frame.PresentedEvents.All(e => e.Revision == 12));
        Check.Eq(EventCategory.Turn, frame.PresentedEvents[1].Category);
        Check.Eq("B robó una carta.", frame.History[0]);
        Check.Eq("B drew a card.", MatchHistory.Localize(frame, new EnglishTextResolver(CultureInfo.GetCultureInfo("en"))).History[0]);
        Check.True(!JsonSerializer.Serialize(frame).Contains("secret-instance", StringComparison.Ordinal));
        var resolver = new EnglishTextResolver(CultureInfo.GetCultureInfo("es"));
        foreach (var row in frame.Rows) Check.Eq(row.Text, resolver.Resolve(row.Message));
    }
}
