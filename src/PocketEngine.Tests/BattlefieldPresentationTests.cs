using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Tests;

public static class BattlefieldPresentationTests
{
    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Battlefield presentation: disclosed raw choice cards are inspectable only by the requested viewer", () =>
        {
            var (projector, view, _, _) = Fixture();
            var pending = new PendingChoiceView("A", "disclosed", ChoiceKind.Instance, "Choose a card", ["hidden-card"], 1, 1,
                CardKeys: new Dictionary<string, string> { ["hidden-card"] = World.K("Sample") });
            var current = view with { PendingChoice = pending };
            var card = projector.ProjectChoice(current)!.Options.Single().Card;
            Check.Eq("hidden-card", card!.InstanceId);
            Check.Eq(World.K("Sample"), card.DefinitionKey);
            Check.True(projector.ProjectChoice(view with { PendingChoice = pending with { PlayerId = "B" } }) == null);
            Check.True(projector.ProjectChoice(current with { PendingChoice = pending with { CardKeys = null } })!.Options.Single().Card == null);
        });

        yield return ("Battlefield presentation: the table's shape comes from the ruleset, so a Bench-5, 4-point ruleset projects 5 slots and a 4-point target", () =>
        {
            var (_, view, _, _) = Fixture();
            var rules = new Ruleset
            {
                RulesetId = "table-shape", Board = new BoardConfig { BenchSize = 5, ToolsPerPokemon = 2 }, Win = new WinConfig { PointsToWin = 4 },
                Turn = new TurnConfig { EnergyPreview = true, StadiumsPerTurn = 0, MaxTurns = 40 }, Hand = new HandConfig { MaxSize = 9 },
            };
            var cards = new CardDatabase().Add(World.Mon("Sample", "fire", 90, [new AttackDefinition { Id = "sample-hit", Cost = ["fire", "colorless"] }]));
            var projected = new BattlefieldProjector(cards, rules).Project(new SeatUpdate(view, [], 0, null));
            Check.Eq(new PocketEngine.Presentation.TableShape("table-shape", 5, 4, 9, true, false, 2, 40), projected.Table);
            Check.Eq(5, projected.Player.Bench.Length);
            Check.Eq(5, projected.Opponent.Bench.Length);
            Check.Eq<int?>(4, projected.PointsToWin);
            Check.True(new BattlefieldProjector(cards, 3).Project(new SeatUpdate(view, [], 0, null)).Table == null,
                "a projector built without a ruleset claims no table");
            var standard = PresentationAdapter.ToTable(Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json")));
            Check.Eq(new PocketEngine.Presentation.TableShape("pocket-v4", 3, 3, 10, true, true, 1, 30), standard);
        });

        yield return ("Battlefield presentation: typed card faces localize with English fallback and copy printed data without inventing offers", () =>
        {
            var (_, view, _, _) = Fixture();
            var printed = new CardDefinition
            {
                Id = "Sample", Name = "Sample", CardType = CardType.Pokemon,
                DisplayName = new(new Dictionary<string, string> { ["en"] = "Sample name", ["es"] = "Nombre acentuado" }),
                Pokemon = new PokemonDefinition
                {
                    Hp = 90, Types = ["fire"], Weakness = "water", RetreatCost = 2,
                    Attacks = [new AttackDefinition { Id = "printed", Name = new(new Dictionary<string, string> { ["en"] = "English move", ["es"] = "Ataque" }),
                        Text = LocalizedText.FromPlainString("English fallback rules"), Cost = ["fire", "colorless"], Damage = 30 }],
                },
            };
            var database = new CardDatabase().Add(printed);
            var projected = new BattlefieldProjector(database, 3, System.Globalization.CultureInfo.GetCultureInfo("es"), 8)
                .Project(new SeatUpdate(view, [], 0, null));
            var card = projected.Player.Active.Pokemon!;
            Check.Eq("Nombre acentuado", card.Face!.Name);
            Check.Eq("Ataque", card.Face.Attacks.Single().Name);
            Check.Eq("English fallback rules", card.Face.Attacks.Single().Text);
            Check.Eq<int?>(90, card.Face.PrintedHp);
            Check.Eq<int?>(100, card.MaxHp);
            Check.Eq(30, card.Damage);
            Check.Eq<int?>(8, projected.PointsToWin);
            Check.True(projected.Decision == null, "printed rows never manufacture executable offers");
            printed.Pokemon.Attacks[0].Cost.Add("water");
            Check.Eq(2, card.Face.Attacks[0].Cost.Length, "projection owns an immutable copy of definition lists");
            var fallback = new BattlefieldProjector(database, 3, System.Globalization.CultureInfo.GetCultureInfo("fr"))
                .Project(new SeatUpdate(view, [], 0, null));
            Check.Eq("Sample name", fallback.Hand.Cards.Single().Face!.Name);
        });

        yield return ("Battlefield presentation: a card face carries its Weakness as a type, the ruleset's Weakness bonus and its ex trait", () =>
        {
            var (_, view, _, _) = Fixture();
            var printed = new CardDefinition
            {
                Id = "Sample", Name = "Sample ex", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition { Hp = 90, Types = ["lightning"], Weakness = "fighting", RetreatCost = 1, KnockoutPoints = 2, Tags = ["ultra_beasts"] },
            };
            var database = new CardDatabase().Add(printed);
            var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json"));
            var face = new BattlefieldProjector(database, rules).Project(new SeatUpdate(view, [], 0, null)).Player.Active.Pokemon!.Face!;
            Check.Eq<PocketEngine.Presentation.EnergyType?>(PocketEngine.Presentation.EnergyType.Fighting, face.Weakness);
            Check.Eq<int?>(rules.Weakness.DefaultValue, face.WeaknessBonus);
            Check.Eq(20, rules.Weakness.DefaultValue, "pocket rules add 20 against a Weakness");
            Check.True(face.Traits.SequenceEqual(["ex", "ultra_beasts"]), "traits: " + string.Join(",", face.Traits));
            var unruled = new BattlefieldProjector(database, 3).Project(new SeatUpdate(view, [], 0, null)).Player.Active.Pokemon!.Face!;
            Check.True(unruled.WeaknessBonus == null, "a projector without a ruleset claims no Weakness bonus");
            var none = new BattlefieldProjector(new CardDatabase().Add(new CardDefinition { Id = "Sample", Name = "Plain", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition { Hp = 60, Types = ["water"] } }), rules).Project(new SeatUpdate(view, [], 0, null)).Player.Active.Pokemon!.Face!;
            Check.True(none.Weakness == null && none.WeaknessBonus == null && none.Traits.IsEmpty, "no Weakness, no bonus, no traits");
        });

        yield return ("Battlefield presentation: projects board, hand, inspection, and projected events from supplied data", () =>
        {
            var (projector, view, active, drawn) = Fixture();
            var events = new EventBus();
            events.Emit(CardDrawn.Of("A", drawn.InstanceId));
            var displayed = projector.Project(new SeatUpdate(view, events.GetLogFor("A"), events.Count, null));
            Check.Eq(active.InstanceId, displayed.Player.Active.Pokemon!.InstanceId);
            Check.Eq<int?>(100, displayed.Player.Active.Pokemon!.MaxHp);
            Check.True(displayed.Player.Active.Pokemon!.Description.Contains("HP 70/100"));
            Check.Seq([PocketEngine.Presentation.EnergyType.Fire], displayed.Player.EnergyZone.Queue);
            Check.Seq([PocketEngine.Presentation.StatusCondition.Poisoned], displayed.Player.Active.Pokemon!.StatusConditions);
            Check.Seq(["Attack damage +10"], displayed.Player.Active.Pokemon!.StandingEffects);
            Check.Eq(3, displayed.Player.Bench.Length);
            Check.Eq(drawn.DefinitionKey, displayed.Hand.Cards.Single().ArtworkKey);
            Check.Eq(4, displayed.Opponent.HandCount);
            Check.Eq("A drew Sample.", displayed.Events.History.Single());
            var redacted = view with
            {
                ViewerId = "B",
                Players = new Dictionary<string, PlayerView> { ["A"] = view.Player("A") with { Hand = [] }, ["B"] = view.Player("B") },
            };
            var other = projector.Project(new SeatUpdate(redacted, events.GetLogFor("B"), events.Count, null));
            Check.True(other.Hand.Cards.IsEmpty);
            Check.Eq("A drew a card.", other.Events.History.Single());
        });

        yield return ("PRS-2 PRS-6 Battlefield presentation: rejects full-table views and hides requests from other seats", () =>
        {
            var (projector, view, _, drawn) = Fixture();
            Check.Throws<ArgumentException>(() => projector.Project(new SeatUpdate(view with { ViewerId = null }, [], 0, null)));
            Check.Throws<ArgumentException>(() => projector.Project(new SeatUpdate(view with { ViewerId = "B" }, [], 0, null)));
            var pending = new PendingChoiceView("B", "choice-1", ChoiceKind.Select, "Private choice", [drawn.InstanceId], 1, 1,
                [new(CandidateIds.Card(drawn.InstanceId))], new PlayerChoiceCardinality(1, 1));
            var current = view with { PendingChoice = pending };
            var wrongSeat = new LocalDecision(new DecisionToken(new SessionId(1), 7, current.ViewerId!), new DecisionRequest(DecisionKind.PendingChoice, current, []));
            var displayed = projector.Project(new SeatUpdate(current, [], 0, wrongSeat));
            Check.True(displayed.Decision == null);
            Check.True(projector.ProjectChoice(current) == null);
        });

        yield return ("Battlefield presentation: keeps canonical action identity and choice identifiers", () =>
        {
            var (projector, view, _, drawn) = Fixture();
            var offered = new LocalDecision(new DecisionToken(new SessionId(1), 3, view.ViewerId!), new DecisionRequest(DecisionKind.Action, view,
                [new EndTurnAction("B"), new PlayBasicPokemonAction("A", drawn.InstanceId)]));
            var action = projector.Project(new SeatUpdate(view, [], 0, offered)).Decision!.Actions.Single();
            Check.Eq(ActionIdentity.For(offered.Request.Legal[1]), action.Id);
            Check.Eq(drawn.InstanceId, action.HandCardId);
            var id = CandidateIds.Pokemon("active");
            var allocation = new DistributeCardinality(3, 2);
            var pending = new PendingChoiceView("A", "choice-2", ChoiceKind.Distribute, null, ["active"], 0, 0, [new(id)], allocation);
            var current = view with { PendingChoice = pending };
            var choice = new LocalDecision(new DecisionToken(new SessionId(1), 4, current.ViewerId!), new DecisionRequest(DecisionKind.PendingChoice, current, []));
            var displayed = projector.Project(new SeatUpdate(current, [], 0, choice)).Decision!.Choice!;
            Check.Eq("choice-2", displayed.ContextId);
            Check.Eq(id, displayed.Candidates.Single().Id);
            Check.Eq("active", displayed.Candidates.Single().CardId);
            Check.Eq(2, displayed.Candidates.Single().Limit);
            Check.Eq(PresentationAdapter.ToView(allocation), displayed.Allocation);
        });

        yield return ("Battlefield presentation: offers attack costs and targets from the supplied request", () =>
        {
            var (projector, view, active, drawn) = Fixture();
            var offered = new LocalDecision(new DecisionToken(new SessionId(1), 9, view.ViewerId!), new DecisionRequest(DecisionKind.Action, view,
                [new AttackAction("A", "sample-hit"), new EvolvePokemonAction("A", active.InstanceId, drawn.InstanceId)]));
            var actions = projector.Project(new SeatUpdate(view, [], 0, offered)).Decision!.Actions;
            Check.Eq(2, actions.Length, "an attack present in the definition does not add an action to the request");
            Check.Eq(active.InstanceId, actions[0].SourceCardId);
            Check.Eq("fire, colorless", actions[0].EnergyCost);
            Check.Eq("attack:sample-hit", actions[0].DisplayRowId);
            Check.Eq(active.InstanceId, actions[1].TargetCardId);
            Check.Eq(drawn.InstanceId, actions[1].HandCardId);
        });

        yield return ("Battlefield presentation: italics tags split into runs, and plain text drops them", () =>
        {
            Check.Eq("A |i:(b)| c", string.Join("|", PocketEngine.Presentation.CardMarkup.Runs("A <i>(b)</i> c").Select(r => (r.Italic ? "i:" : "") + r.Text)));
            Check.Eq("A (b) c", PocketEngine.Presentation.CardMarkup.Plain("A <i>(b)</i> c"));
            Check.Eq("no tags", PocketEngine.Presentation.CardMarkup.Plain("no tags"));
        });

        yield return ("Battlefield presentation: no card's text has markup other than closed italics, in any language", () =>
        {
            var texts = Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "cards"), "*.json", SearchOption.AllDirectories)
                .SelectMany(file => Texts(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file)), false).Select(text => (file, text))).ToArray();
            Check.True(texts.Any(t => t.text.Contains("<i>", StringComparison.Ordinal)), "no card has italics; this test reads nothing");
            foreach (var (file, text) in texts)
                Check.True(!System.Text.RegularExpressions.Regex.IsMatch(PocketEngine.Presentation.CardMarkup.Plain(text), "</?[a-z]"), Path.GetFileName(file) + ": " + text);
        });
    }

    /// <summary>Every string under a "text" property of a card file: a plain string, or one per language.</summary>
    private static IEnumerable<string> Texts(System.Text.Json.Nodes.JsonNode? node, bool inText) => node switch
    {
        System.Text.Json.Nodes.JsonObject o => o.SelectMany(p => Texts(p.Value, inText || p.Key == "text")),
        System.Text.Json.Nodes.JsonArray a => a.SelectMany(item => Texts(item, inText)),
        System.Text.Json.Nodes.JsonValue v when inText && v.TryGetValue<string>(out var text) => [text],
        _ => [],
    };

    private static (BattlefieldProjector, GameView, CardView, CardView) Fixture()
    {
        var cards = new CardDatabase().Add(World.Mon("Sample", "fire", 90,
            [new AttackDefinition { Id = "sample-hit", Cost = ["fire", "colorless"] }, new AttackDefinition { Id = "other" }]));
        string key = World.K("Sample");
        var active = new CardView("active", key, "A", 30, [EnergyType.Fire], [], [StatusCondition.Poisoned], [])
        {
            MaxHp = 100, StandingEffects = [new("Attack damage", 10, null)],
        };
        var drawn = new CardView("drawn", key, "A", 0, [], [], [], []);
        var view = new GameView("presentation", "A", GameStatus.InProgress, TurnPhase.Action, 3, "A", null, null, ["A", "B"], null,
            new Dictionary<string, PlayerView>
            {
                ["A"] = new PlayerView("A", [EnergyType.Fire], 1, active, [], [drawn], 1, 16, [], [], null, true, [])
                    { QueuedEnergy = [EnergyType.Fire] },
                ["B"] = new("B", [EnergyType.Water], 0, null, [], [], 4, 15, [], [], null, true, []),
            }, null);
        return (new BattlefieldProjector(cards, 3), view, active, drawn);
    }
}
