using System.Globalization;
using System.Text.RegularExpressions;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;
using ModelEnergy = PocketEngine.Model.EnergyType;

namespace PocketEngine.Tests;

/// <summary>
/// Prompts and the Battle Log in Spanish. The engine gives every choice it raises a message key and arguments (PendingChoice.PromptMessage); the App words those keys,
/// and the Battle Log's, from data/locales/messages.es.json; card, attack and Ability names come from the card data in the same language. English reads as before.
/// </summary>
public static class SpanishMessagesTests
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es"), En = CultureInfo.GetCultureInfo("en");

    private static CardDefinition Translated(string id, string en, string es) => new()
    {
        Id = id, Name = en, CardType = CardType.Pokemon,
        DisplayName = new(new Dictionary<string, string> { ["en"] = en, ["es"] = es }),
        Pokemon = new PokemonDefinition
        {
            Hp = 70, Types = ["lightning"], RetreatCost = 1,
            Attacks = [new AttackDefinition { Id = "spark", Name = new(new Dictionary<string, string> { ["en"] = "Spark", ["es"] = "Chispa" }), Cost = ["lightning"], Damage = 20 }],
        },
    };

    private static GameView View(PendingChoiceView? pending = null) => new("history", "A", GameStatus.InProgress, TurnPhase.Action, 2, "A", null, null, ["A", "B"], null,
        new Dictionary<string, PlayerView>
        {
            ["A"] = new("A", [ModelEnergy.Lightning], 0, null, [], [], 0, 10, [], [], null, true, []),
            ["B"] = new("B", [ModelEnergy.Water], 0, null, [], [], 1, 10, [], [], null, true, []),
        }, pending);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("the Spanish catalog words every English message that has words, with exactly its placeholders, and names every Energy type, Special Condition and win reason", () =>
        {
            var es = MessageCatalog.For("es");
            Check.True(es != null, "messages.es.json is embedded in the App");
            Check.True(MessageCatalog.For("en") == null, "English is the templates themselves");
            var wordless = new Regex(@"^[\s\p{P}\p{S}]*$");
            var missing = EnglishTextResolver.Templates
                .Where(t => !wordless.IsMatch(EnglishTextResolver.Placeholder().Replace(t.Value.Pattern, "")) && !es!.Messages.ContainsKey(t.Key))
                .Select(t => t.Key).ToList();
            Check.True(missing.Count == 0, "keys without Spanish: " + string.Join(", ", missing));
            foreach (var type in Enum.GetValues<PocketEngine.Presentation.EnergyType>()) Check.True(es!.Names.ContainsKey("energy." + type), "energy." + type);
            foreach (var status in Enum.GetValues<PocketEngine.Presentation.StatusCondition>()) Check.True(es!.Names.ContainsKey("status." + status), "status." + status);
            foreach (var reason in Enum.GetValues<PocketEngine.Presentation.WinReason>()) Check.True(es!.Names.ContainsKey("reason." + reason), "reason." + reason);
        });

        yield return ("a catalog that names an unknown key, changes a message's placeholders or leaves a wording empty is refused", () =>
        {
            Stream Json(string text) => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
            Check.Throws<InvalidDataException>(() => MessageCatalog.Parse("xx", Json("""{ "messages": { "history.nope": "x" } }""")));
            Check.Throws<InvalidDataException>(() => MessageCatalog.Parse("xx", Json("""{ "messages": { "history.knockout": "{carta} KO" } }""")));
            foreach (string section in new[] { "messages", "names", "texts" })
                foreach (string empty in new[] { "", " " })
                    Check.Throws<InvalidDataException>(() => MessageCatalog.Parse("xx", Json($$"""{ "{{section}}": { "choice.yes": "{{empty}}" } }""")));
            Check.Eq("{card} KO", MessageCatalog.Parse("xx", Json("""{ "messages": { "history.knockout": "{card} KO" } }""")).Messages["history.knockout"]);
        });

        yield return ("the Battle Log is worded again in Spanish, with the card and attack names the card data prints in Spanish, and reads as before in English", () =>
        {
            var cards = new CardDatabase().Add(Translated("Mouse", "Mouse", "Ratón"));
            string mouse = cards.All().Single().Key;
            var bus = new EventBus();
            bus.Emit(new TurnStarted(PlayerId: "A", TurnNumber: 2, EnergyGenerated: null));
            bus.Emit(new PokemonPlayed(PlayerId: "A", InstanceId: "m1", DefinitionKey: mouse));
            bus.Emit(new EnergyAttached(PlayerId: "A", InstanceId: "m1", EnergyType: "lightning", Source: "zone"));
            bus.Emit(new AttackDeclared(PlayerId: "A", AttackerInstanceId: "m1", AttackId: "spark"));
            bus.Emit(new StatusApplied(PlayerId: "B", InstanceId: "unknown", Status: "poisoned"));
            var history = new MatchHistory(cards, En);
            history.Add(new SeatUpdate(View(), bus.GetLogFor("A"), bus.Count, null), 1);
            var english = history.Snapshot();
            Check.Seq(new[] { "Turn 2 — A", "A put Mouse into play.", "A attached Lightning Energy to Mouse.", "A used Spark.", "a Pokémon became Poisoned." }, english.History);
            var spanish = MatchHistory.Localize(english, new EnglishTextResolver(Es));
            Check.Seq(new[] { "Turno 2 — A", "A puso en juego a Ratón.", "A unió Energía Rayo a Ratón.", "A usó Chispa.", "un Pokémon ahora está Envenenado." }, spanish.History);
            Check.Seq(spanish.History, spanish.Rows.Select(r => r.Text));
            Check.True(spanish.Recent.Contains("Chispa"), "recent: " + spanish.Recent);
            Check.Seq(english.History, MatchHistory.Localize(spanish, new EnglishTextResolver(En)).History);
            Check.Seq(english.History, MatchHistory.Localize(english, new EnglishTextResolver(CultureInfo.GetCultureInfo("fr"))).History);
        });

        yield return ("an engine choice carries its prompt as a key: Switch's 'Choose your new Active Pokemon' reads 'Elige tu nuevo Pokémon Activo' in Spanish", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            var (last, _) = w.Run(w.Ctx("p1", me.InstanceId), E("Switch", "activeOpponent", chooser: "opponent"));
            Check.Eq("Choose your new Active Pokemon", last.PendingChoice!.Prompt);
            Check.Eq("prompt.switch-active", last.PendingChoice.PromptMessage!.Key);
            w.S.PendingChoice = last.PendingChoice;
            var view = w.Engine.ViewFor("p2");
            Check.Eq("Elige tu nuevo Pokémon Activo", new BattlefieldProjector(w.Db, 3, Es).ProjectChoice(view)!.Prompt);
            Check.Eq("Choose your new Active Pokemon", new BattlefieldProjector(w.Db, 3, En).ProjectChoice(view)!.Prompt);
        });

        yield return ("prompts with values word them in Spanish: counts, Energy types, entity kinds and printed names", () =>
        {
            var cards = new CardDatabase().Add(Translated("Mouse", "Mouse", "Ratón"));
            string Prompt(ChoicePrompt prompt, CultureInfo culture) => new BattlefieldProjector(cards, 3, culture)
                .ProjectChoice(View(new PendingChoiceView("A", "c1", ChoiceKind.Select, "English", [], 1, 1) { PromptMessage = prompt }))!.Prompt!;
            Check.Eq("Reparte 3 Energía Rayo entre tus Pokémon", Prompt(ChoicePrompt.Of("prompt.energy.divide", PromptArg.Number("count", 3), PromptArg.Energy("energy", "lightning")), Es));
            Check.Eq("Divide 3 Lightning Energy among your Pokemon", Prompt(ChoicePrompt.Of("prompt.energy.divide", PromptArg.Number("count", 3), PromptArg.Energy("energy", "lightning")), En));
            Check.Eq("Elige 2 Herramientas o Estadios", Prompt(ChoicePrompt.Of("prompt.choose.exactly", PromptArg.Number("count", 2), PromptArg.Kinds("kinds", ["tool", "stadium"])), Es));
            Check.Eq("Choose 2 Tools or Stadiums", Prompt(ChoicePrompt.Of("prompt.choose.exactly", PromptArg.Number("count", 2), PromptArg.Kinds("kinds", ["tool", "stadium"])), En));
            Check.Eq("Elige uno de los ataques de Ratón para usarlo como este ataque", Prompt(ChoicePrompt.Of("prompt.attack.of", PromptArg.Named("card", cards.All().Single().LocalizedName)), Es));
            // A key the App does not know yet, or arguments that do not fit it, fall back to the engine's English sentence instead of failing.
            Check.Eq("English", Prompt(ChoicePrompt.Of("prompt.from-a-newer-engine"), Es));
            Check.Eq("English", Prompt(ChoicePrompt.Of("prompt.hand", PromptArg.Energy("count", "lightning")), Es));
        });

        yield return ("a prompt card data writes in several languages ({\"en\", \"es\"}) is shown in the viewer's language; an English-only one stays English", () =>
        {
            var spec = (QueryTarget)TargetSpecParser.Parse(System.Text.Json.JsonDocument.Parse("""{ "query": { "entity": "pokemon", "zone": { "location": ["bench"] }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller", "prompt": { "en": "Choose a friend", "es": "Elige un amigo" } } }""").RootElement);
            Check.Eq("Choose a friend", spec.Selection.Prompt);
            var message = TargetSelector.DescribeMessage(spec);
            var cards = new CardDatabase();
            string Prompt(ChoicePrompt prompt, CultureInfo culture) => new BattlefieldProjector(cards, 3, culture)
                .ProjectChoice(View(new PendingChoiceView("A", "c1", ChoiceKind.Select, "Choose a friend", [], 1, 1) { PromptMessage = prompt }))!.Prompt!;
            Check.Eq("Elige un amigo", Prompt(message, Es));
            Check.Eq("Choose a friend", Prompt(message, En));
            Check.Eq("Choose a friend", Prompt(ChoicePrompt.Authored(LocalizedText.FromPlainString("Choose a friend")), Es));
        });

        yield return ("Yes/No and a Choose 1's options are worded in the viewer's language", () =>
        {
            var cards = new CardDatabase();
            var confirm = new BattlefieldProjector(cards, 3, Es).ProjectChoice(View(new PendingChoiceView("A", "c1", ChoiceKind.Confirm, "Use Zap?", ["yes", "no"], 1, 1)
                { PromptMessage = ChoicePrompt.Of("prompt.ability.named", PromptArg.Named("ability", new(new Dictionary<string, string> { ["en"] = "Zap", ["es"] = "Zas" }))) }))!;
            Check.Eq("¿Usar Zas?", confirm.Prompt);
            Check.Seq(new[] { "Sí", "No" }, confirm.Options.Select(o => o.Label));
            var mode = new BattlefieldProjector(cards, 3, Es).ProjectChoice(View(new PendingChoiceView("A", "c2", ChoiceKind.Mode, "Choose 1", ["heal", "draw"], 1, 1, OptionLabels: ["Heal 30", "Draw 1"])
                { PromptMessage = ChoicePrompt.Of("prompt.mode"), LocalizedOptionLabels = [new(new Dictionary<string, string> { ["en"] = "Heal 30", ["es"] = "Cura 30" }), LocalizedText.FromPlainString("Draw 1")] }))!;
            Check.Eq("Elige 1", mode.Prompt);
            Check.Seq(new[] { "Cura 30", "Draw 1" }, mode.Options.Select(o => o.Label));
        });
    }
}
