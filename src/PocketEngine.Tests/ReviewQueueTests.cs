using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;

namespace PocketEngine.Tests;

public static class ReviewQueueTests
{
    private static World Table(string key = "P-C:P-C-002", params string[] energy)
    {
        var w = NewWorld(db => db.Add(World.Mon("Review Dummy", "psychic", 2000)));
        Real(w, "p1", key, "active", energy);
        Real(w, "p2", "t:Review Dummy", "active");
        Real(w, "p2", "t:Review Dummy", "bench");
        for (int i = 0; i < 10; i++) { Real(w, "p1", "t:Review Dummy", "deck"); Real(w, "p2", "t:Review Dummy", "deck"); }
        Ready(w);
        return w;
    }

    private static void Ready(World w)
    {
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
    }

    private static void Settle(World w)
    {
        while (w.S.PendingChoice != null) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var key in new[] { "A2:A2-145", "B1:B1-214", "B1:B1-216", "B2:B2-144", "B2:B2-146", "B4:B4-146", "B4:B4-147" })
            yield return ($"Review Fossil {key}: is Colorless in play and discards itself without awarding points", () =>
            {
                var w = Table(); var card = Real(w, "p1", key, "hand"); Ready(w);
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                Check.Seq(new[] { "colorless" }, w.Db.Get(key).InPlayPokemon!.Types);
                Check.True(w.P1.Bench.Any(c => c.InstanceId == card.InstanceId));
                w.Engine.Act(new UseAbilityAction("p1", card.InstanceId, "discard-from-play"));
                Check.True(w.P1.Discard.Any(c => c.InstanceId == card.InstanceId));
                Check.Eq(0, w.P2.Points);
            });

        foreach (var name in new[] { "Magneton", "Heliolisk", "Other" })
            yield return ($"Review Clemont's Backpack: {name} spread attack boosts the Bench only for a named attacker", () =>
            {
                var w = Table();
                var mon = World.Mon("Review " + name, "lightning", 2000, new() { new() { Id = "spread", Damage = 50, Cost = new(), Effects = new() { new() { Type = "Damage", Amount = NumberOrKeyword.OfNumber(20), Target = "benchOpponent" } } } });
                // The printed restriction reads the attacker's name, not its set or collector number.
                mon = new CardDefinition { Id = mon.Id, Name = name, CardType = CardType.Pokemon, Pokemon = mon.Pokemon };
                w.Db.Add(mon);
                Real(w, "p1", mon.Key, "active");
                var card = Real(w, "p1", "B1a:B1a-066", "hand"); Ready(w);
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                w.Engine.Act(new AttackAction("p1", "spread"));
                int bonus = name == "Other" ? 0 : 20;
                Check.Eq(50 + bonus, w.P2.Active!.Damage);
                Check.Eq(20 + bonus, w.P2.Bench[0].Damage);
            });

        yield return ("Review Genome Converter Y: chooses one Psychic donor, rejects an invalid answer, and resumes after a save", () =>
        {
            var w = Table();
            var first = Real(w, "p1", "t:Review Dummy", "bench", "psychic");
            var second = Real(w, "p1", "t:Review Dummy", "bench", "psychic", "psychic", "fire");
            var card = Real(w, "p1", "P-C:P-C-009", "hand"); Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Check.True(w.S.PendingChoice != null);
            Check.Eq("p1", w.S.PendingChoice!.PlayerId);
            Check.Eq(0, w.P1.Active!.AttachedEnergy.Count);
            var save = w.Engine.Save();
            Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, w.P2.Active!.InstanceId))));
            Check.Eq(save, w.Engine.Save());
            w.Engine.Load(save);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.Engine.State.PendingChoice!.ContextId, second.InstanceId)));
            Check.Seq(new[] { "psychic", "psychic" }, w.Engine.State.Player("p1").Active!.AttachedEnergy);
            Check.Seq(new[] { "psychic" }, w.Engine.State.Player("p1").Bench.Single(c => c.InstanceId == first.InstanceId).AttachedEnergy);
            Check.Seq(new[] { "fire" }, w.Engine.State.Player("p1").Bench.Single(c => c.InstanceId == second.InstanceId).AttachedEnergy);
        });

        yield return ("Review P-C-003 Deoxys: Psycho Boost deals 100 then 50 on its next turn", () =>
        {
            var w = Table("P-C:P-C-003", "psychic", "psychic", "fire");
            w.Engine.Act(new AttackAction("p1", "psycho-boost")); Check.Eq(100, w.P2.Active!.Damage);
            w.Engine.Act(new EndTurnAction("p2"));
            w.Engine.Act(new AttackAction("p1", "psycho-boost")); Check.Eq(150, w.P2.Active!.Damage);
        });
        yield return ("Review Genome Converter Y: source selection rejects shapes requiring another decision", () =>
        {
            string Card(string amount, string destination, string extra = "") => $$"""{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "Donor", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "MoveEnergy", "source": "benchSelf", "target": { "query": { "entity": "pokemon", "owner": "self", "zone": { "location": "bench" } }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }, "energyType": "psychic", "amount": {{amount}}, "destination": {{destination}} {{extra}} } ], "text": {} } } ] }""";
            void Load(string amount, string destination, string extra = "")
            {
                var path = Path.GetTempFileName();
                try { File.WriteAllText(path, Card(amount, destination, extra)); new CardDatabase().LoadSetFile(path); }
                finally { File.Delete(path); }
            }
            Load("\"all\"", "\"activeSelf\"");
            Check.Throws<InvalidDataException>(() => Load("1", "\"activeSelf\""));
            Check.Throws<InvalidDataException>(() => Load("\"all\"", "\"chooseOwn\""));
            Check.Throws<InvalidDataException>(() => Load("\"all\"", "\"benchSelf\"", ", \"distribution\": \"playerChoice\""));
        });
        yield return ("Review P-C-006 Cosmog: Dust Gathering draws one card from its own deck", () =>
        {
            var w = Table("P-C:P-C-006", "fire"); int hand = w.P1.Hand.Count, deck = w.P1.Deck.Count;
            w.Engine.Act(new AttackAction("p1", "dust-gathering"));
            Check.Eq(hand + 1, w.P1.Hand.Count); Check.Eq(deck - 1, w.P1.Deck.Count);
        });
        yield return ("Review P-C-008 Lunala: Wings of the Moone hits for 110 and distributes all Energy to its Bench", () =>
        {
            var w = Table("P-C:P-C-008", "psychic", "psychic", "fire");
            Real(w, "p1", "t:Review Dummy", "bench"); Real(w, "p1", "t:Review Dummy", "bench"); Ready(w);
            w.Engine.Act(new AttackAction("p1", "wings-of-the-moone")); Settle(w);
            Check.Eq(110, w.P2.Active!.Damage); Check.Eq(0, w.P1.Active!.AttachedEnergy.Count);
            Check.Seq(new[] { "fire", "psychic", "psychic" }, w.P1.Bench.SelectMany(c => c.AttachedEnergy).Order());
        });
        yield return ("Review P-C-013 Mega Dragonite ex: Draconic Meteor deals 250 to exactly one opposing Pokemon", () =>
        {
            var w = Table("P-C:P-C-013", "water", "lightning", "fire", "fire", "fire");
            w.Engine.Act(new AttackAction("p1", "draconic-meteor"));
            Check.Eq(250, w.P2.AllBoardPokemon().Sum(c => c.Damage));
            Check.Eq(1, w.P2.AllBoardPokemon().Count(c => c.Damage == 250));
            Check.Eq(3, w.Db.Get("P-C:P-C-013").Pokemon!.KnockoutPoints);
        });
    }
}
