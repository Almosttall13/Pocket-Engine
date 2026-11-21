using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G1: `ReturnTrainerToHand` ("put this card into your hand instead of the discard pile"). Lucky Ice Pop, played as its real file: heal 20, and if any damage was
/// healed, flip a coin; heads and the card comes back to the hand. Also loaded (every place it is refused), saved with a paused coin question, and checked against the card registers.
/// </summary>
public static class TrainerLuckyIcePopTests
{
    private static World Table(int damage, params bool[] coins)
    {
        var w = NewWorld(db => db.Add(new CardDefinition
        {
            Id = "Dummy", Name = "Dummy", CardType = CardType.Pokemon,
            Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 1, Attacks = new(), Abilities = new() },
        }));
        var me = Real(w, "p1", "t:Dummy", "active"); me.Damage = damage; Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        foreach (var c in coins) w.Rng.Coins.Enqueue(c);
        return w;
    }

    private static CardInstance Play(World w)
    {
        var pop = Real(w, "p1", "B2:B2-145", "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", pop.InstanceId));
        return pop;
    }

    private static string Load(string cardType, string effect)
    {
        var path = Path.GetTempFileName();
        var body = cardType == "pokemon"
            ? $$"""{ "id": "C-1", "name": "Card", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["colorless"], "retreatCost": 1, "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": 10, "effects": [ {{effect}} ] } ] } }"""
            : $$"""{ "id": "C-1", "name": "Card", "cardType": "trainer", "trainer": { "kind": "{{cardType}}", "effects": [ {{effect}} ], "text": { "en": "x" } } }""";
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{body}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static bool InHand(World w, CardInstance c) => w.P1.Hand.Any(h => h.InstanceId == c.InstanceId);

    private const string Ret = """{ "type": "ReturnTrainerToHand" }""";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Lucky Ice Pop: damage healed and heads: the card comes back to the hand (same card), not the discard pile", () =>
        {
            var w = Table(50, true); var pop = Play(w);
            Check.Eq(30, w.P1.Active!.Damage, "healed 20");
            Check.True(InHand(w, pop), "the very same card is in the hand");
            Check.False(w.P1.Discard.Any(c => c.InstanceId == pop.InstanceId), "and not in the discard pile");
            Check.Eq(1, w.Log("TrainerReturnedToHand").Count(), "an event says so"); Check.Eq(pop.InstanceId, w.Log("TrainerReturnedToHand").Single().Payload["instanceId"]?.ToString(), "naming the card");
        });

        yield return ("Lucky Ice Pop: tails: the card is discarded as usual", () =>
        {
            var w = Table(50, false); var pop = Play(w);
            Check.Eq(30, w.P1.Active!.Damage, "still healed");
            Check.False(InHand(w, pop), "not in hand"); Check.True(w.P1.Discard.Any(c => c.InstanceId == pop.InstanceId), "in the discard pile");
        });

        yield return ("Lucky Ice Pop: nothing to heal: no coin is flipped and the card is discarded, even if the coin would have been heads", () =>
        {
            var w = Table(0, true); var pop = Play(w);
            Check.Eq(1, w.Rng.Coins.Count, "the coin was not used");
            Check.True(w.P1.Discard.Any(c => c.InstanceId == pop.InstanceId), "discarded"); Check.False(InHand(w, pop), "not returned");
        });

        yield return ("Lucky Ice Pop: healing less than 20 still counts as healing (10 damage on the Pokemon)", () =>
        {
            var w = Table(10, true); var pop = Play(w);
            Check.Eq(0, w.P1.Active!.Damage, "all 10 healed"); Check.True(InHand(w, pop), "returned");
        });

        yield return ("Lucky Ice Pop: it can be played again the same turn (Items have no per-turn limit) and heals again", () =>
        {
            var w = Table(60, true, true); var pop = Play(w);
            w.Engine.Act(new PlayTrainerAction("p1", pop.InstanceId));
            Check.Eq(20, w.P1.Active!.Damage, "healed twice"); Check.True(InHand(w, pop), "returned again");
        });

        yield return ("Lucky Ice Pop: with a re-flip on offer (Gholdengo), the question comes first; saved there and resumed, the card still returns on the new heads and not on the old tails", () =>
        {
            var w = NewWorld(db =>
            {
                db.Add(new CardDefinition { Id = "Dummy", Name = "Dummy", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 1, Attacks = new(), Abilities = new() } });
                db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "random-copy-coins.json"));
            });
            var me = Real(w, "p1", "t:Dummy", "active"); me.Damage = 50; Real(w, "p2", "t:Dummy", "active");
            w.P1.Bench.Add(new CardInstance(w.Db.All().First(d => d.Name == "Gholdengo Coin").Key, "p1"));
            for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            w.Rng.Coins.Enqueue(false); w.Rng.Coins.Enqueue(true);
            var pop = Play(w);
            Check.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "asked whether to flip again");
            var json = w.Engine.Save(); w.Engine.Load(json);
            Check.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "still asked after Load");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, RulesEngine.ConfirmYes)));
            Check.True(InHand(w, pop), "the second flip was heads: the card returned"); Check.Eq(30, w.P1.Active!.Damage, "healed once");
        });

        yield return ("ReturnTrainerToHand: the wish survives a save taken while a LATER effect of the same card is asking something", () =>
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path, """{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "C-1", "name": "Boomerang", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "ReturnTrainerToHand" } ] }, { "type": "Discard", "target": { "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } } ], "text": { "en": "x" } } } ] }""");
            World w;
            try { w = NewWorld(db => { db.Add(new CardDefinition { Id = "Dummy", Name = "Dummy", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 1, Attacks = new(), Abilities = new() } }); db.LoadSetFile(path); }); } finally { File.Delete(path); }
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            Real(w, "p1", "t:Dummy", "hand"); Real(w, "p1", "t:Dummy", "hand"); // two to choose from: one would be picked without asking
            w.Rng.Coins.Enqueue(true);
            var card = Real(w, "p1", "probe:C-1", "hand");
            w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Check.True(w.S.PendingChoice != null, "asked which card to discard");
            w.Engine.Load(w.Engine.Save());
            var q = w.S.PendingChoice!;
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(q.ContextId, new[] { new Candidate(q.Candidates!.First().Id) })));
            Check.True(InHand(w, card), "after the save and the answer the card is in the hand, not the discard pile");
        });

        yield return ("ReturnTrainerToHand: allowed in an Item (top level, or a coin flip branch); refused in a Supporter, Tool, Stadium, attack, or Choose option", () =>
        {
            Check.Eq("", Load("item", Ret), "an Item, top level");
            Check.Eq("", Load("item", $$"""{ "type": "FlipCoins", "coins": 1, "onHeads": [ {{Ret}} ], "onTails": [ {{Ret}} ] }"""), "an Item, in both branches");
            foreach (var kind in new[] { "supporter", "tool", "stadium" })
                Check.True(Load(kind, Ret).Contains("ReturnTrainerToHand"), kind + " is refused: " + Load(kind, Ret));
            Check.True(Load("pokemon", Ret).Contains("ReturnTrainerToHand"), "an attack is refused");
            Check.True(Load("item", $$"""{ "type": "Choose", "options": [ { "id": "a", "label": { "en": "A" }, "effects": [ {{Ret}} ] }, { "id": "b", "label": { "en": "B" }, "effects": [ { "type": "Draw", "amount": 1 } ] } ] }""").Contains("ReturnTrainerToHand"), "a Choose option is refused");
        });
    }
}
