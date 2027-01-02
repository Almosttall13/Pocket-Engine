using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The engine work behind seven cards, each written here from its PRINTED text and played through real actions: the three Unown (A2a-034, A4-084, A4-085), Comfey (A3-080), Teal Mask Ogerpon ex (B2-017),
/// Revavroom (B4-115) and Team Rocket's Kecleon (B4a-062). The "X" cards are plain helpers.
/// </summary>
public static class StandingAbilityCardTests
{
    private const string Cards = """
    { "setId": "SA", "setVersion": 1, "cards": [
      {"id": "A2a-034", "name": "Unown", "displayName": {"en": "Unown CHECK"}, "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 60, "types": ["psychic"], "retreatCost": 1, "attacks": [{"id": "hidden-power", "name": {"en": "Hidden Power"}, "cost": [], "damage": 20, "text": {}, "effects": []}],
        "abilities": [{"id": "check", "name": {"en": "CHECK"}, "usage": "onceEachTurn", "text": {}, "effects": [{"type": "Choose", "options": [
          {"id": "you", "label": {"en": "Your deck"}, "effects": [{"type": "LookAtDeck", "target": "self", "count": 1}]},
          {"id": "opponent", "label": {"en": "Your opponent's deck"}, "effects": [{"type": "LookAtDeck", "target": "allOpponent", "count": 1}]}]}]}]}},
      {"id": "A4-084", "name": "Unown", "displayName": {"en": "Unown GUARD"}, "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 60, "types": ["psychic"], "retreatCost": 1, "attacks": [{"id": "hidden-power", "name": {"en": "Hidden Power"}, "cost": [], "damage": 20, "text": {}, "effects": []}],
        "abilities": [{"id": "guard", "name": {"en": "GUARD"}, "usage": "passive", "text": {}, "effects": [{"type": "DamageModifier", "direction": "incoming", "binding": "team", "target": "self", "amount": -10, "duration": "permanent", "condition": [{"subject": "player", "check": "pokemonWithOtherAbilityInPlay", "value": "Unown"}]}]}]}},
      {"id": "A4-085", "name": "Unown", "displayName": {"en": "Unown POWER"}, "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 60, "types": ["psychic"], "retreatCost": 1, "attacks": [{"id": "hidden-power", "name": {"en": "Hidden Power"}, "cost": [], "damage": 20, "text": {}, "effects": []}],
        "abilities": [{"id": "power", "name": {"en": "POWER"}, "usage": "passive", "text": {}, "effects": [{"type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": "self", "amount": 10, "duration": "permanent", "condition": [{"subject": "player", "check": "pokemonWithOtherAbilityInPlay", "value": "Unown"}]}]}]}},
      {"id": "A3-080", "name": "Comfey", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 70, "types": ["psychic"], "retreatCost": 1, "attacks": [],
        "abilities": [{"id": "flower-shield", "name": {"en": "Flower Shield"}, "usage": "passive", "text": {}, "effects": [{"type": "Denial", "deny": "specialCondition", "binding": "team", "duration": "permanent", "appliesWhen": [{"subject": "self", "check": "energyAttached", "operator": ">=", "value": 1, "energyType": "psychic"}]}]}]}},
      {"id": "B2-017", "name": "Teal Mask Ogerpon ex", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 130, "types": ["grass"], "retreatCost": 1, "knockoutPoints": 2, "attacks": [],
        "abilities": [{"id": "soothing-wind", "name": {"en": "Soothing Wind"}, "usage": "passive", "text": {}, "effects": [{"type": "Denial", "deny": "specialCondition", "binding": "team", "duration": "permanent", "appliesWhen": [{"subject": "self", "check": "energyAttached", "operator": ">=", "value": 1}]}]}]}},
      {"id": "X-7", "name": "Varoom", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 70, "types": ["metal"], "retreatCost": 1, "attacks": [], "abilities": []}},
      {"id": "B4-115", "name": "Revavroom", "cardType": "pokemon", "pokemon": {"stage": "stage1", "evolvesFrom": "Varoom", "hp": 120, "types": ["metal"], "retreatCost": 2, "attacks": [],
        "abilities": [{"id": "dual-customization", "name": {"en": "Dual Customization"}, "usage": "passive", "text": {}, "effects": [{"type": "ToolSlots", "binding": "instance", "amount": 2}]}]}},
      {"id": "B4a-062", "name": "Team Rocket's Kecleon", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 70, "types": ["colorless"], "retreatCost": 1, "attacks": [],
        "abilities": [{"id": "spy-ops", "name": {"en": "Spy Ops"}, "usage": "onceEachTurn", "text": {}, "effects": [{"type": "RevealHand", "count": 1}]}]}},
      {"id": "X-1", "name": "Dummy", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [
        {"id": "h50", "name": {"en": "h50"}, "cost": [], "damage": 50, "text": {}, "effects": []},
        {"id": "poison", "name": {"en": "poison"}, "cost": [], "damage": 0, "text": {}, "effects": [{"type": "ApplyStatus", "target": "activeOpponent", "status": "poisoned"}]},
        {"id": "same", "name": {"en": "same"}, "cost": [], "damage": 40, "text": {}, "effects": [{"type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 40, "duration": "instant", "condition": [{"subject": "player", "check": "handSize", "operator": "==", "value": {"subject": "opponent", "count": "handSize"}}]}]},
        {"id": "devolve", "name": {"en": "devolve"}, "cost": [], "damage": 0, "text": {}, "effects": [{"type": "Devolve", "target": "activeOpponent"}]}], "abilities": []}},
      {"id": "X-2", "name": "Silencer", "cardType": "pokemon", "pokemon": {"stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [{"id": "s", "name": {"en": "Silence"}, "usage": "passive", "text": {}, "effects": [{"type": "Denial", "deny": "abilities", "binding": "opponent", "duration": "permanent"}]}]}},
      {"id": "X-3", "name": "Cape", "cardType": "trainer", "trainer": {"kind": "tool", "text": "", "effects": [{"type": "HpModifier", "binding": "instance", "target": "self", "amount": 20, "duration": "permanent"}]}},
      {"id": "X-4", "name": "Padding", "cardType": "trainer", "trainer": {"kind": "tool", "text": "", "effects": [{"type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -10, "duration": "permanent"}]}}
    ] }
    """;

    internal static CardDatabase AddTo(CardDatabase db)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Cards);
        try { db.LoadSetFile(path); return db; } finally { File.Delete(path); }
    }
    private static World Table() => new(db => AddTo(db));

    /// <summary>A card by its name, or by its display name where several cards share one ("Unown GUARD").</summary>
    private static CardInstance Place(World w, string owner, string name, string zone, params string[] energy)
    {
        var c = new CardInstance(w.Db.All().First(d => d.DisplayName?.English == name || d.Name == name).Key, owner);
        c.AttachedEnergy.AddRange(energy);
        var p = w.S.Player(owner);
        switch (zone)
        {
            case "active": p.Active = c; break;
            case "bench": p.Bench.Add(c); break;
            case "hand": p.Hand.Add(c); break;
            case "top": p.Deck.Insert(0, c); break;
        }
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static void Attack(World w, string attack) => w.Engine.Act(new AttackAction("p1", attack));
    private static void Use(World w, CardInstance c, string ability) => w.Engine.Act(new UseAbilityAction("p1", c.InstanceId, ability));
    private static bool CanUse(World w, CardInstance c) => w.Engine.GenerateLegalActions("p1").OfType<UseAbilityAction>().Any(a => a.SourceInstanceId == c.InstanceId);
    private static PlayTrainerAction Put(CardInstance tool, CardInstance on) => new("p1", tool.InstanceId, new ChoiceData { TargetInstanceId = on.InstanceId });
    /// <summary>The Pokemon this Tool can be attached to: each one is tried in a copy of the game.</summary>
    private static List<string> ToolTargets(World w, CardInstance tool) => w.P1.AllBoardPokemon().Where(on =>
    {
        try { w.Engine.Fork().Act(Put(tool, on)); return true; } catch (RuleViolation) { return false; }
    }).Select(on => on.InstanceId).ToList();

    public static void RegisterAll()
    {
        Test("standing cards: CHECK looks at the top card of the deck of the player you choose, once a turn (Unown)", () =>
        {
            foreach (var (option, owner) in new[] { ("you", "p1"), ("opponent", "p2") })
            {
                var w = Table();
                var unown = Place(w, "p1", "Unown CHECK", "active"); Place(w, "p2", "Dummy", "active");
                Place(w, "p1", "Cape", "top"); Place(w, "p2", "Padding", "top");
                int mine = w.P1.Deck.Count, theirs = w.P2.Deck.Count;
                Use(w, unown, "check");
                var ask = w.S.PendingChoice!;
                Assert.Equal("p1", ask.PlayerId); Check.Seq(["you", "opponent"], ask.Options);
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(ask.ContextId, option)));
                var look = w.Events.GetLog().Select(e => e.Data).OfType<DeckLooked>().Single();
                Assert.Equal((owner, "p1", 1), (look.PlayerId, look.ViewerId, look.Count), option);
                Assert.Equal((mine, theirs), (w.P1.Deck.Count, w.P2.Deck.Count), "nothing moved");
                Assert.False(CanUse(w, unown), "once during your turn");
                Assert.True(w.S.PendingChoice == null && w.S.ActivePlayerId == "p1", "the turn goes on");
            }
        });
        Test("standing cards: a Choose ending an Ability can be saved while it waits, and a passive Ability may not hold one", () =>
        {
            var w = Table();
            var unown = Place(w, "p1", "Unown CHECK", "active"); Place(w, "p2", "Dummy", "active");
            Use(w, unown, "check");
            var ask = w.S.PendingChoice!;
            var fork = w.Engine.Fork();
            fork.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(ask.ContextId, "opponent")));
            Assert.True(fork.State.PendingChoice == null && w.S.PendingChoice != null, "the copy went on, the game still waits");
            var path = Path.GetTempFileName();
            File.WriteAllText(path, Cards.Replace("\"usage\": \"onceEachTurn\", \"text\": {}, \"effects\": [{\"type\": \"Choose\"", "\"usage\": \"passive\", \"text\": {}, \"effects\": [{\"type\": \"Choose\""));
            try { Check.Throws<Exception>(() => new CardDatabase().LoadSetFile(path)); } finally { File.Delete(path); }
        });

        Test("standing cards: GUARD takes 10 off for all of your Pokemon only beside an Unown with another Ability (Unown)", () =>
        {
            foreach (var (beside, expected) in new[] { ("", 50), ("Unown GUARD", 50), ("Unown CHECK", 40), ("Unown POWER", 40), ("Comfey", 50) })
            {
                var w = Table();
                Place(w, "p1", "Dummy", "active"); var foe = Place(w, "p2", "Dummy", "active"); Place(w, "p2", "Unown GUARD", "bench");
                if (beside != "") Place(w, "p2", beside, "bench");
                Attack(w, "h50");
                Assert.Equal(expected, foe.Damage, beside == "" ? "alone" : beside);
            }
            var other = Table();
            Place(other, "p1", "Dummy", "active"); Place(other, "p1", "Unown CHECK", "bench"); var guarded = Place(other, "p2", "Dummy", "active"); Place(other, "p2", "Unown GUARD", "bench");
            Attack(other, "h50");
            Assert.Equal(50, guarded.Damage, "the opponent's Unown is not one you have in play");
        });
        Test("standing cards: POWER adds 10 for your Pokemon only beside an Unown with another Ability, and works with GUARD (Unown)", () =>
        {
            foreach (var (beside, expected) in new[] { ("", 50), ("Unown POWER", 50), ("Unown CHECK", 60), ("Unown GUARD", 60) })
            {
                var w = Table();
                Place(w, "p1", "Dummy", "active"); Place(w, "p1", "Unown POWER", "bench"); var foe = Place(w, "p2", "Dummy", "active");
                if (beside != "") Place(w, "p1", beside, "bench");
                Attack(w, "h50");
                Assert.Equal(expected, foe.Damage, beside == "" ? "alone" : beside);
            }
        });

        Test("standing cards: a Pokemon with the Energy recovers at once and can't be given a Special Condition; one without is not covered (Comfey, Teal Mask Ogerpon ex)", () =>
        {
            foreach (var (name, energy, covered) in new[] { ("Comfey", "psychic", true), ("Comfey", "fire", false), ("Comfey", "", false), ("Teal Mask Ogerpon ex", "fire", true), ("Teal Mask Ogerpon ex", "", false) })
            {
                var w = Table();
                Place(w, "p1", "Dummy", "active"); var foe = Place(w, "p2", "Dummy", "active", energy == "" ? [] : [energy]); Place(w, "p2", name, "bench");
                Attack(w, "poison");
                Assert.Equal(!covered, foe.StatusConditions.Contains(StatusCondition.Poisoned), $"{name}, {energy}");
            }
        });
        Test("standing cards: attaching the Energy, or playing the Pokemon, cures the Special Conditions already there (Comfey, Teal Mask Ogerpon ex)", () =>
        {
            foreach (var (name, type) in new[] { ("Comfey", "psychic"), ("Teal Mask Ogerpon ex", "fire") })
            {
                var w = Table();
                var mon = Place(w, "p1", "Dummy", "active"); Place(w, "p1", name, "bench"); Place(w, "p2", "Dummy", "active");
                mon.StatusConditions.Add(StatusCondition.Poisoned); mon.StatusConditions.Add(StatusCondition.Asleep); w.P1.NextEnergy = type; w.Engine.RebaselineInvariants();
                w.Engine.Act(new AttachEnergyAction("p1", mon.InstanceId));
                Assert.Equal(0, mon.StatusConditions.Count, $"{name}: an Energy was attached");
                Assert.Equal(1, w.Events.GetLog().Count(e => e.Data is StatusRemoved r && r.InstanceId == mon.InstanceId), "both in one event");

                var late = Table();
                var sick = Place(late, "p1", "Dummy", "active", type); var hand = Place(late, "p1", name, "hand"); Place(late, "p2", "Dummy", "active");
                sick.StatusConditions.Add(StatusCondition.Burned); late.Engine.RebaselineInvariants();
                late.Engine.Act(new PlayBasicPokemonAction("p1", hand.InstanceId));
                Assert.Equal(0, sick.StatusConditions.Count, $"{name}: it came into play");
            }
            var off = Table();
            var still = Place(off, "p1", "Dummy", "active", "psychic"); var comfey = Place(off, "p1", "Comfey", "hand"); Place(off, "p2", "Silencer", "active");
            still.StatusConditions.Add(StatusCondition.Burned); off.Engine.RebaselineInvariants();
            off.Engine.Act(new PlayBasicPokemonAction("p1", comfey.InstanceId));
            Assert.Equal(1, still.StatusConditions.Count, "an Ability that is switched off cures nothing");
        });

        Test("standing cards: Revavroom holds two Tools, both working, and no third; other Pokemon hold one (Dual Customization)", () =>
        {
            var w = Table();
            var car = Place(w, "p1", "Revavroom", "active"); var mate = Place(w, "p1", "Dummy", "bench"); Place(w, "p2", "Dummy", "active");
            var cape = Place(w, "p1", "Cape", "hand"); var pad = Place(w, "p1", "Padding", "hand"); var spare = Place(w, "p1", "Cape", "hand"); var last = Place(w, "p1", "Cape", "hand");
            w.Engine.Act(Put(cape, car));
            Check.Seq([car.InstanceId, mate.InstanceId], ToolTargets(w, pad));
            w.Engine.Act(Put(pad, car));
            Check.Seq([cape.InstanceId, pad.InstanceId], car.AttachedTools.Select(t => t.InstanceId));
            Check.Seq([mate.InstanceId], ToolTargets(w, spare));
            w.Engine.Act(Put(spare, mate));
            Assert.Equal(0, ToolTargets(w, last).Count, "everyone is full");
        });
        Test("standing cards: without its Ability Revavroom takes no second Tool but keeps the one it has; devolved, the second is discarded", () =>
        {
            var w = Table();
            var car = Place(w, "p1", "Revavroom", "active"); Place(w, "p2", "Silencer", "active");
            var cape = Place(w, "p1", "Cape", "hand"); var pad = Place(w, "p1", "Padding", "hand");
            w.Engine.Act(Put(cape, car));
            Assert.Equal(0, ToolTargets(w, pad).Count, "the Ability is switched off");

            var d = Table();
            Place(d, "p1", "Dummy", "active");
            var varoom = Place(d, "p2", "Varoom", "active"); var top = new CardInstance(d.Db.FindByName("Revavroom").First().Key, "p2");
            varoom.Under.Add(new CardRef(varoom.TopCardId, varoom.DefinitionKey)); varoom.TopCardId = top.InstanceId; varoom.DefinitionKey = top.DefinitionKey;
            foreach (var name in new[] { "Cape", "Padding" }) { var t = new CardInstance(d.Db.FindByName(name).First().Key, "p2"); varoom.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); }
            string second = varoom.AttachedTools[1].InstanceId;
            d.Engine.RebaselineInvariants();
            Attack(d, "devolve");
            Assert.Equal(1, varoom.AttachedTools.Count, "Varoom holds one"); Assert.True(d.P2.Discard.Any(c => c.InstanceId == second), "the last one attached went to the discard pile");
        });

        Test("standing cards: Spy Ops shows one random card of the opponent's hand, to you alone (Team Rocket's Kecleon)", () =>
        {
            var w = Table();
            var spy = Place(w, "p1", "Team Rocket's Kecleon", "bench"); Place(w, "p1", "Dummy", "active"); Place(w, "p2", "Dummy", "active");
            var hand = new[] { "Cape", "Padding", "Dummy" }.Select(n => Place(w, "p2", n, "hand")).ToList();
            int shuffles = w.Rng.ShuffleCalls;
            Use(w, spy, "spy-ops");
            var seen = w.Events.GetLog().Last(e => e.Data is HandRevealed); var data = (HandRevealed)seen.Data!;
            Assert.Equal(("p2", "p1", 1, true), (data.PlayerId, data.ViewerId, data.Count, data.Partial == true)); Assert.True(w.Rng.ShuffleCalls > shuffles, "picked at random");
            Assert.Equal("p1", data.Audience); Assert.True(data.Redact!.Contains("cards"), "the other player is not told which card");
            Check.Seq(hand.Select(c => c.InstanceId), w.P2.Hand.Select(c => c.InstanceId)); // the hand is as it was
            Assert.False(CanUse(w, spy), "once during your turn");
        });
        Test("standing cards: a condition can compare the two players' hands (Chimecho's Extrasensory)", () =>
        {
            foreach (var (mine, theirs) in new[] { (0, 0), (2, 2), (2, 1), (1, 2) })
            {
                var w = Table();
                Place(w, "p1", "Dummy", "active"); var foe = Place(w, "p2", "Dummy", "active");
                for (int i = 0; i < mine; i++) Place(w, "p1", "Cape", "hand");
                for (int i = 0; i < theirs; i++) Place(w, "p2", "Cape", "hand");
                Attack(w, "same");
                Assert.Equal(mine == theirs ? 80 : 40, foe.Damage, $"{mine} and {theirs}");
            }
        });
        Test("standing cards: a second look at a random card adds to what is known of the hand", () =>
        {
            var w = Table();
            using var known = new Determinizer(w.Engine, "p1");
            var first = Place(w, "p1", "Team Rocket's Kecleon", "bench"); var second = Place(w, "p1", "Team Rocket's Kecleon", "bench"); Place(w, "p1", "Dummy", "active"); Place(w, "p2", "Dummy", "active");
            foreach (var n in new[] { "Cape", "Padding", "Dummy" }) Place(w, "p2", n, "hand");
            bool Always(CardInstance card) => Enumerable.Range(0, 12).All(i => known.Sample(new PocketEngine.Util.Rng(i)).State.Player("p2").Hand.Any(c => c.DefinitionKey == card.DefinitionKey));
            var (a, b, c) = (w.P2.Hand[0], w.P2.Hand[1], w.P2.Hand[2]);
            Assert.False(Always(a), "nothing known yet");
            Use(w, first, "spy-ops");
            Assert.True(Always(a) && !Always(b) && !Always(c), "the card that was shown, and only it");
            w.P2.Hand.Reverse(); w.Engine.RebaselineInvariants(); // the scripted pick takes the first card: another one this time
            Use(w, second, "spy-ops");
            Assert.True(Always(a) && Always(c) && !Always(b), "both cards that were shown");
        });
    }
}
