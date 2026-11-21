using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G2: `Choose` ("Choose 1: ① ... ②", Eevee Bag). The player picks one option; the option's effects run in a frame of their own once the list is over, so an
/// option may itself ask the player to choose. Loaded (every refusal), played (every outcome), saved mid-question, and read through the view and the legal actions.
/// </summary>
public static class TrainerChooseTests
{
    private static string Opt(string id, string effects, string? condition = null) =>
        $$"""{ "id": "{{id}}", "label": { "en": "Option {{id}}" }, {{(condition == null ? "" : $"\"condition\": [ {condition} ], ")}}"effects": [ {{effects}} ] }""";

    private static string Choose(params string[] options) => $$"""{ "type": "Choose", "options": [ {{string.Join(", ", options)}} ] }""";
    private static string Draw(int n) => $$"""{ "type": "Draw", "amount": {{n}} }""";
    private static string Card(string id, string kind, string effects) => $$"""{ "id": "{{id}}", "name": "Card {{id}}", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effects}} ] } }""";
    private const string DiscardOneFromHand = """{ "type": "Discard", "target": { "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller", "required": true } } }""";

    private static string Load(string cards)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{cards}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static readonly CardDefinition Dummy = new() { Id = "Dummy", Name = "Dummy", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 1, Attacks = new(), Abilities = new() } };

    private static CardDefinition EeveeEvolution(string name, List<AttackDefinition>? attacks = null) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Stage1, EvolvesFrom = "Eevee", Types = new() { "water" }, RetreatCost = 1, Attacks = attacks ?? new(), Abilities = new() },
    };

    private static World Table(string cards, int hand = 0, Action<World>? setup = null)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{cards}} ] }""");
        World w;
        try { w = NewWorld(db => { db.Add(Dummy); db.LoadSetFile(path); }); } finally { File.Delete(path); }
        foreach (var who in new[] { "p1", "p2" }) { Real(w, who, "t:Dummy", "active"); for (int i = 0; i < 6; i++) Real(w, who, "t:Dummy", "deck"); }
        for (int i = 0; i < hand; i++) Real(w, "p1", "t:Dummy", "hand");
        setup?.Invoke(w);
        return w;
    }

    private static CardInstance InHand(World w, string key)
    {
        var card = Real(w, "p1", key, "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return card;
    }

    private static void Answer(World w, string optionId) =>
        w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, optionId)));

    private static void Refused(string name, string cards, string expected)
    {
        var message = Load(cards);
        Check.True(message.Contains(expected), $"{name}: expected a refusal mentioning '{expected}', got: {message}");
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Choose: a card with two options loads", () =>
            Check.Eq("", Load(Card("C-1", "supporter", Choose(Opt("a", Draw(1)), Opt("b", Draw(2))))), "loads"));

        yield return ("Choose: every refusal - too few or too many options, a duplicate or missing id, no label, every option empty, not last, wrong card kind, inside an option", () =>
        {
            Refused("one option", Card("C-1", "item", Choose(Opt("a", Draw(1)))), "2 to 4");
            Refused("five options", Card("C-1", "item", Choose(Opt("a", Draw(1)), Opt("b", Draw(1)), Opt("c", Draw(1)), Opt("d", Draw(1)), Opt("e", Draw(1)))), "2 to 4");
            Refused("duplicate id", Card("C-1", "item", Choose(Opt("a", Draw(1)), Opt("a", Draw(2)))), "duplicate option id");
            Refused("bad id", Card("C-1", "item", Choose(Opt("1 x", Draw(1)), Opt("b", Draw(2)))), "`id`");
            Refused("no label", Card("C-1", "item", Choose("""{ "id": "a", "effects": [ { "type": "Draw", "amount": 1 } ] }""", Opt("b", Draw(2)))), "`label`");
            Refused("no effects at all", Card("C-1", "item", Choose(Opt("a", ""), Opt("b", ""))), "at least one option with an effect"); // (one empty option beside a real one is the "decline" of a "you may": Rotom Dex)
            Refused("not last", Card("C-1", "item", Choose(Opt("a", Draw(1)), Opt("b", Draw(2))) + ", " + Draw(1)), "LAST");
            Refused("a Tool", Card("C-1", "tool", Choose(Opt("a", Draw(1)), Opt("b", Draw(2)))), "LAST top-level");
            Refused("inside an option", Card("C-1", "item", Choose(Opt("a", Choose(Opt("x", Draw(1)), Opt("y", Draw(1)))), Opt("b", Draw(2)))), "LAST top-level");
            Refused("EndTurn in an option", Card("C-1", "supporter", Choose(Opt("a", """{ "type": "EndTurn" }"""), Opt("b", Draw(2)))), "EndTurn");
            Refused("unknown member", Card("C-1", "item", """{ "type": "Choose", "pick": 1, "options": [ """ + Opt("a", Draw(1)) + ", " + Opt("b", Draw(1)) + " ] }"), "pick");
            Refused("an option's own effect is checked too", Card("C-1", "item", Choose(Opt("a", """{ "type": "Nonsense" }"""), Opt("b", Draw(1)))), "Nonsense");
        });

        yield return ("Eevee Bag (real file): asks which mode, offers both, labels travel with the question, and both players can see it", () =>
        {
            var w = Table("");
            var bag = InHand(w, "A3B:A3B-066");
            Check.True(w.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == bag.InstanceId), "playable");
            w.Engine.Act(new PlayTrainerAction("p1", bag.InstanceId));
            var pc = w.S.PendingChoice!;
            Check.Eq("mode", pc.Kind, "a mode choice"); Check.Seq(new[] { "boost", "heal" }, pc.Options, "both options");
            Check.Eq(2, pc.OptionLabels!.Count, "a label for each");
            foreach (var viewer in new[] { "p1", "p2" })
            {
                var view = w.Engine.ViewFor(viewer).PendingChoice!;
                Check.Eq(ChoiceKind.Mode, view.Kind, "the view says Mode"); Check.Seq(pc.OptionLabels, view.OptionLabels!, $"{viewer} sees the labels");
            }
            var legal = w.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().ToList();
            Check.Eq(2, legal.Count, "one legal answer per option");
            Check.True(!w.Engine.TryPerformAction(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pc.ContextId, "nonsense")), out _, out _), "an id that is not an option is refused");
            Check.True(!w.Engine.TryPerformAction(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(pc.ContextId, "boost")), out _, out _), "and only the player who played it may answer");
        });

        yield return ("Eevee Bag, option 1: +10 damage this turn, only for Pokemon that evolve from Eevee", () =>
        {
            int Damage(string attackerName)
            {
                var w = NewWorld(db =>
                {
                    db.Add(Dummy);
                    var attack = new AttackDefinition { Id = "hit", Name = LocalizedText.FromPlainString("Hit"), Cost = new(), Damage = 50 };
                    db.Add(World.Mon("Eevee", "colorless", 60, new() { attack }));
                    db.Add(EeveeEvolution("Vaporeon", new() { attack }));
                    db.Add(World.Mon("Other", "colorless", 100, new() { attack }));
                });
                var attacker = Real(w, "p1", "t:" + attackerName, "active"); var foe = Real(w, "p2", "t:Dummy", "active");
                var bag = InHand(w, "A3B:A3B-066");
                w.Engine.Act(new PlayTrainerAction("p1", bag.InstanceId)); Answer(w, "boost");
                Check.True(w.S.PendingChoice == null, "nothing more is asked");
                w.Engine.Act(new AttackAction("p1", "hit"));
                return foe.Damage;
            }
            Check.Eq(60, Damage("Vaporeon"), "a Pokemon that evolves from Eevee: 50 + 10");
            Check.Eq(50, Damage("Other"), "any other Pokemon: 50");
        });

        yield return ("Eevee Bag, option 2: heals 20 from each of your Pokemon that evolves from Eevee and nobody else; the card is discarded once; the other option does not run", () =>
        {
            var w = NewWorld(db =>
            {
                db.Add(Dummy);
                db.Add(EeveeEvolution("Vaporeon"));
            });
            var a = Real(w, "p1", "t:Vaporeon", "active"); var b = Real(w, "p1", "t:Vaporeon", "bench"); var other = Real(w, "p1", "t:Dummy", "bench"); var foe = Real(w, "p2", "t:Vaporeon", "active");
            a.Damage = 50; b.Damage = 10; other.Damage = 40; foe.Damage = 40;
            var bag = InHand(w, "A3B:A3B-066");
            w.Engine.Act(new PlayTrainerAction("p1", bag.InstanceId)); Answer(w, "heal");
            Check.Eq(30, a.Damage, "Active healed 20"); Check.Eq(0, b.Damage, "Bench healed (only 10 to heal)"); Check.Eq(40, other.Damage, "a Pokemon that does not evolve from Eevee is not healed"); Check.Eq(40, foe.Damage, "nor is the opponent's");
            Check.Eq(1, w.P1.Discard.Count(c => c.InstanceId == bag.InstanceId), "Eevee Bag is in the discard pile once");
            Check.True(w.P1.Hand.All(c => c.InstanceId != bag.InstanceId), "and not in the hand");
            var chosen = w.Log("ModeChosen").Single();
            Check.Eq("heal", (string)chosen.Payload["optionId"]!, "the log says which mode"); Check.Eq(true, (bool)chosen.Payload["asked"]!, "and that the player was asked");
            Check.Eq(0, w.Log("DamageModifierApplied").Count(), "option 1's effect did not run");
        });

        yield return ("Choose: one option on offer is taken without asking (and logged as not asked); none on offer does nothing, and the card is still played and discarded", () =>
        {
            string cards = Card("C-1", "supporter", Choose(Opt("a", Draw(1), condition: """{ "subject": "player", "check": "pokemonInPlay", "value": "Nobody" }"""), Opt("b", Draw(2))))
                + ", " + Card("C-2", "supporter", Choose(Opt("a", Draw(1), condition: """{ "subject": "player", "check": "pokemonInPlay", "value": "Nobody" }"""), Opt("b", Draw(2), condition: """{ "subject": "player", "check": "pokemonInPlay", "value": "Nobody" }""")));
            var w = Table(cards); var one = InHand(w, "probe:C-1");
            w.Engine.Act(new PlayTrainerAction("p1", one.InstanceId));
            Check.True(w.S.PendingChoice == null, "no question");
            Check.Eq(2, w.P1.Hand.Count, "option b drew 2 (the played card left the hand)");
            var chosen = w.Log("ModeChosen").Single();
            Check.Eq("b", (string)chosen.Payload["optionId"]!, "b"); Check.Eq(false, (bool)chosen.Payload["asked"]!, "not asked");

            var w2 = Table(cards); var none = InHand(w2, "probe:C-2");
            Check.True(w2.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == none.InstanceId), "still playable with nothing on offer");
            w2.Engine.Act(new PlayTrainerAction("p1", none.InstanceId));
            Check.True(w2.S.PendingChoice == null, "no question"); Check.Eq(0, w2.P1.Hand.Count, "nothing drawn");
            Check.Eq(1, w2.P1.Discard.Count(c => c.InstanceId == none.InstanceId), "but the card was played and discarded"); Check.Eq(0, w2.Log("ModeChosen").Count(), "no mode chosen");
        });

        yield return ("Choose: an option that asks its own question pauses and resumes like any effect, runs only the picked option, and the follow-up (discarding the card) runs exactly once, after it", () =>
        {
            string cards = Card("C-1", "item", Choose(Opt("ask", DiscardOneFromHand), Opt("draw", Draw(3))));
            var w = Table(cards, hand: 3); var card = InHand(w, "probe:C-1");
            int deckBefore = w.P1.Deck.Count;
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Check.Eq("mode", w.S.PendingChoice!.Kind, "first the mode"); Answer(w, "ask");
            var second = w.S.PendingChoice!;
            Check.True(second.Kind != "mode", "then the option's own question: " + second.Kind); Check.Eq(3, second.Candidates!.Count, "which of the 3 other cards to discard");
            Check.Eq(0, w.P1.Discard.Count, "nothing is discarded yet, not even the Item");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(second.ContextId, new[] { new Candidate(second.Candidates!.First().Id) })));
            Check.True(w.S.PendingChoice == null, "done");
            Check.Eq(2, w.P1.Hand.Count, "one card left the hand"); Check.Eq(2, w.P1.Discard.Count, "the chosen card and the Item");
            Check.Eq(1, w.P1.Discard.Count(c => c.InstanceId == card.InstanceId), "the Item exactly once");
            Check.Eq(deckBefore, w.P1.Deck.Count, "the other option (draw 3) did not run");
        });

        yield return ("Choose: saved while the mode question is open, and again while an option's own question is open - loading and answering gives the same game as not pausing", () =>
        {
            string cards = Card("C-1", "item", Choose(Opt("ask", DiscardOneFromHand), Opt("draw", Draw(3))));
            foreach (bool deep in new[] { false, true })
            {
                var w = Table(cards, hand: 3); var card = InHand(w, "probe:C-1");
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                if (deep) Answer(w, "ask");
                var save = w.Engine.Save();
                void Finish(World x)
                {
                    if (!deep) Answer(x, "ask");
                    var q = x.S.PendingChoice!;
                    x.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(q.ContextId, new[] { new Candidate(q.Candidates!.First().Id) })));
                }
                Finish(w); var straight = w.Engine.Save();
                w.Engine.Load(save); Finish(w);
                Check.Eq(straight, w.Engine.Save(), deep ? "saved inside the option's question" : "saved at the mode question");
            }
        });

        yield return ("Choose: copied through CopySupporter, the copier is asked and the copied option runs for them", () =>
        {
            string cards = Card("C-1", "supporter", Choose(Opt("a", Draw(1)), Opt("b", Draw(2))))
                + ", " + Card("C-2", "supporter", """{ "type": "CopySupporter", "source": "opponentHand" }""");
            var w = Table(cards, setup: x => Real(x, "p2", "probe:C-1", "hand"));
            var copier = InHand(w, "probe:C-2");
            w.Engine.Act(new PlayTrainerAction("p1", copier.InstanceId));
            for (int i = 0; i < 3 && w.S.PendingChoice is { Kind: not "mode" } other; i++)
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(other.ContextId, new[] { new Candidate(other.Candidates!.First().Id) })));
            Check.Eq("mode", w.S.PendingChoice?.Kind, "the copier is asked which option"); Check.Eq("p1", w.S.PendingChoice!.PlayerId, "the copier answers");
            Answer(w, "b");
            Check.Eq(2, w.P1.Hand.Count, "option b drew 2 for the copier"); Check.Eq(1, w.P1.Discard.Count(c => c.InstanceId == copier.InstanceId), "the copier is discarded once");
        });
    }
}
