using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// G3, the Weakness cards: Hitmonchan ex ("isn't affected by Weakness"), Ledian / Staryu / Starmie ("... or by any effects on your opponent's Active Pokemon"), Steelix / Mega Steelix ex ("has no Weakness"
/// for a turn) and Bounded Field (Weakness is x2, applied after the attacker's other bonuses and before the defender's reductions). See docs: damage-modifier-schema.
/// </summary>
public static class WeaknessCardTests
{
    private const string Hitmonchan = "B1:B1-124", Ledian = "B2:B2-002", Staryu = "B4:B4-032", Starmie = "B4:B4-033", Steelix = "B1a:B1a-051", MegaSteelix = "B1a:B1a-052";
    private static readonly string[] BoundedFields = { "B3:B3-155", "B4B:B4B-230", "B4B:B4B-396" };

    private static CardDefinition Mon(string name, string type, int hp, string? weakness, params AttackDefinition[] attacks) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Weakness = weakness, Attacks = attacks.ToList(), RetreatCost = 0 },
    };

    private static AttackDefinition Free(string id, int damage) => new() { Id = id, Cost = new(), Damage = damage };

    private static World Ready(Action<World> setup, string? stadium = null)
    {
        var w = new World(db =>
        {
            LoadRealCards(db);
            db.Add(Mon("Torch", "fire", 300, null, Free("burn", 50)));             // a free 50-damage Fire attack
            db.Add(Mon("Mega Torch ex", "fire", 300, null, Free("burn", 50)));     // the same, as a Mega ex
            db.Add(Mon("Slasher", "grass", 300, null, Free("slash", 40)));         // a free 40-damage Grass attack
            db.Add(Mon("WeakToGrass", "colorless", 1000, "grass"));
            db.Add(Mon("WeakToFire", "colorless", 1000, "fire"));
            db.Add(Mon("WeakToFighting", "colorless", 1000, "fighting"));
            db.Add(Mon("WeakToWater", "colorless", 1000, "water"));
            db.Add(Mon("Dummy", "colorless", 1000, null));
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        if (stadium != null) PlayStadium(w, stadium);
        return w;
    }

    private static void PlayStadium(World w, string key)
    {
        var card = Real(w, "p1", key, "hand"); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        Check.Eq(card.InstanceId, w.S.StadiumInPlay!.InstanceId, "the exact Stadium print was played");
        Check.False(w.P1.Hand.Contains(card), "it left the hand");
    }

    private static void P2Attacks(World w, string id) { w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction("p2", id)); }
    private static ModifierTag Permanent(int amount) => new() { Amount = amount, Permanent = true };

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var key in BoundedFields)
            foreach (var (name, run) in ForPrint(key))
                yield return ($"{key} {name}", run);
    }

    private static IEnumerable<(string, Action)> ForPrint(string BoundedField)
    {
        // ---- the ordinary rule, as the control for everything below
        yield return ("Weakness control: a 40-damage Grass attack on a Pokemon weak to Grass deals 60 without Bounded Field", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:WeakToGrass", "active"); });
            P1Attacks(w, "slash"); Check.Eq(60, foe.Damage);
        });

        // ---- Hitmonchan ex: Quick Straight isn't affected by Weakness
        yield return ("Hitmonchan ex: Quick Straight deals its printed 50 with no Weakness bonus, even under Bounded Field; it is worth 2 points", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", Hitmonchan, "active", "fighting"); foe = Real(w, "p2", "t:WeakToFighting", "active"); });
            P1Attacks(w, "quick-straight"); Check.Eq(50, foe.Damage, "no Weakness");
            var b = Ready(w => { Real(w, "p1", Hitmonchan, "active", "fighting"); foe = Real(w, "p2", "t:WeakToFighting", "active"); }, BoundedField);
            P1Attacks(b, "quick-straight"); Check.Eq(50, foe.Damage, "Bounded Field does not double it");
            Check.Eq(2, b.Db.Get(Hitmonchan).Pokemon!.KnockoutPoints);
        });

        // ---- Ledian / Staryu / Starmie: Swift
        yield return ("Ledian: Swift is 40 against a Pokemon weak to Grass, with or without Bounded Field; Giovanni's +10 on the attacker's side still applies", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", Ledian, "active", "colorless"); foe = Real(w, "p2", "t:WeakToGrass", "active"); });
            P1Attacks(w, "swift"); Check.Eq(40, foe.Damage, "no Weakness");
            var b = Ready(w => { Real(w, "p1", Ledian, "active", "colorless"); foe = Real(w, "p2", "t:WeakToGrass", "active"); }, BoundedField);
            P1Attacks(b, "swift"); Check.Eq(40, foe.Damage, "Bounded Field does not touch Swift");
            var g = Ready(w => { Real(w, "p1", Ledian, "active", "colorless"); foe = Real(w, "p2", "t:WeakToGrass", "active"); }, BoundedField);
            g.S.Player("p1").TeamOutgoingDamageModifiers.Add(Permanent(10)); P1Attacks(g, "swift"); Check.Eq(50, foe.Damage, "the player's own +10 still counts, and is not doubled");
        });
        yield return ("Ledian / Staryu / Starmie: the defender's -20 reduction and its 'prevent all damage' do nothing to Swift", () =>
        {
            foreach (var (card, attacker, dmg) in new[] { (Ledian, "colorless", 40), (Staryu, "water", 20), (Starmie, "water", 60) })
            {
                CardInstance foe = null!;
                var w = Ready(w => { Real(w, "p1", card, "active", attacker, "colorless"); foe = Real(w, "p2", "t:Dummy", "active"); foe.IncomingDamageModifiers.Add(Permanent(-20)); foe.IncomingDamageImmunities.Add(Permanent(0)); });
                P1Attacks(w, "swift"); Check.Eq(dmg, foe.Damage, card);
            }
        });
        yield return ("Staryu / Starmie: Swift ignores Water Weakness with and without Bounded Field", () =>
        {
            foreach (var (key, energy, damage) in new[] { (Staryu, new[] { "water" }, 20), (Starmie, new[] { "water", "grass" }, 60) })
                foreach (var stadium in new[] { (string?)null, BoundedField })
                {
                    CardInstance foe = null!;
                    var w = Ready(w => { Real(w, "p1", key, "active", energy); foe = Real(w, "p2", "t:WeakToWater", "active"); }, stadium);
                    P1Attacks(w, "swift"); Check.Eq(damage, foe.Damage, key);
                    Check.Eq(null, w.S.PendingChoice);
                }
        });
        yield return ("Control: the same reduction and immunity do stop an ordinary attack (so the test above proves something)", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:Dummy", "active"); foe.IncomingDamageModifiers.Add(Permanent(-20)); });
            P1Attacks(w, "slash"); Check.Eq(20, foe.Damage);
            var i = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:Dummy", "active"); foe.IncomingDamageImmunities.Add(Permanent(0)); });
            P1Attacks(i, "slash"); Check.Eq(0, foe.Damage);
        });

        // ---- Steelix / Mega Steelix ex: "during your opponent's next turn, this Pokemon has no Weakness"
        yield return ("Steelix: after Metal Defender the opponent's Fire attack does not get Weakness (50, not 70); without it Fire does 70", () =>
        {
            CardInstance steelix = null!;
            var w = Ready(w => { steelix = Real(w, "p1", Steelix, "active", "metal", "metal", "colorless", "colorless"); Real(w, "p2", "t:Torch", "active"); });
            P1Attacks(w, "metal-defender"); Check.Eq(100, w.P2.Active!.Damage);
            P2Attacks(w, "burn"); Check.Eq(50, steelix.Damage, "no Weakness for the opponent's next turn");
            var c = Ready(w => { steelix = Real(w, "p1", Steelix, "active"); Real(w, "p2", "t:Torch", "active"); });
            P2Attacks(c, "burn"); Check.Eq(70, steelix.Damage, "control: Steelix is weak to Fire");
        });
        yield return ("Mega Steelix ex: Adamantine Rolling makes the next Fire attack deal 50 - 20 = 30; it is worth 3 points", () =>
        {
            CardInstance mega = null!;
            var w = Ready(w => { mega = Real(w, "p1", MegaSteelix, "active", "metal", "metal", "colorless", "colorless"); Real(w, "p2", "t:Torch", "active"); });
            Check.Eq(3, w.Db.Get(MegaSteelix).Pokemon!.KnockoutPoints);
            P1Attacks(w, "adamantine-rolling"); Check.Eq(120, w.P2.Active!.Damage);
            P2Attacks(w, "burn"); Check.Eq(30, mega.Damage);
        });
        yield return ("Steelix: the no-Weakness tag is gone two turns later", () =>
        {
            CardInstance steelix = null!;
            var w = Ready(w => { steelix = Real(w, "p1", Steelix, "active", "metal", "metal", "colorless", "colorless"); Real(w, "p2", "t:Torch", "active"); });
            P1Attacks(w, "metal-defender");
            w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1"));
            P2Attacks(w, "burn"); Check.Eq(70, steelix.Damage);
        });
        yield return ("Mega Steelix ex: both reduction and no-Weakness expire after the opponent's next turn", () =>
        {
            CardInstance mega = null!;
            var w = Ready(w => { mega = Real(w, "p1", MegaSteelix, "active", "metal", "metal", "colorless", "colorless"); Real(w, "p2", "t:Torch", "active"); });
            P1Attacks(w, "adamantine-rolling");
            w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1"));
            P2Attacks(w, "burn"); Check.Eq(70, mega.Damage);
            Check.Eq(0, w.P1.Points);
        });

        // ---- Bounded Field
        yield return ("Bounded Field: a 40 attack on a Pokemon weak to its type deals 80 (x2) instead of 60", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:WeakToGrass", "active"); }, BoundedField);
            P1Attacks(w, "slash"); Check.Eq(80, foe.Damage);
        });
        yield return ("Bounded Field: doubles the attacker's other bonuses too ((40 + 10) x 2 = 100), and applies to the OPPONENT's attackers as well", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:WeakToGrass", "active"); }, BoundedField);
            w.S.Player("p1").TeamOutgoingDamageModifiers.Add(Permanent(10)); P1Attacks(w, "slash"); Check.Eq(100, foe.Damage);
            CardInstance mine = null!;
            var o = Ready(w => { mine = Real(w, "p1", "t:WeakToFire", "active"); Real(w, "p2", "t:Torch", "active"); }, BoundedField);
            P2Attacks(o, "burn"); Check.Eq(100, mine.Damage, "the Stadium's owner's Pokemon is hit for double too");
        });
        yield return ("Bounded Field: the defender's reduction comes AFTER the doubling ((40 x 2) - 20 = 60)", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:WeakToGrass", "active"); foe.IncomingDamageModifiers.Add(Permanent(-20)); }, BoundedField);
            P1Attacks(w, "slash"); Check.Eq(60, foe.Damage);
        });
        yield return ("Bounded Field: a Mega Evolution Pokemon ex's attacks keep the ordinary +20 (70, not 100)", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Mega Torch ex", "active"); foe = Real(w, "p2", "t:WeakToFire", "active"); }, BoundedField);
            P1Attacks(w, "burn"); Check.Eq(70, foe.Damage);
        });
        yield return ("Weakness applies once per attack: an attack's printed 40 and a second 30-damage hit on the same Active get +20 once (40 + 20 + 30 = 90), or under Bounded Field (40 x 2 + 30 = 110)", () =>
        {
            const string Json = "{\"setId\":\"tw\",\"setVersion\":1,\"cards\":[{\"id\":\"TW-1\",\"name\":\"TwoHits\",\"cardType\":\"pokemon\",\"pokemon\":{\"stage\":\"basic\",\"hp\":100,\"types\":[\"grass\"],"
                + "\"attacks\":[{\"id\":\"two\",\"cost\":[],\"damage\":40,\"effects\":[{\"type\":\"Damage\",\"amount\":30,\"target\":\"activeOpponent\"}]}],\"abilities\":[]}}]}";
            foreach (var (stadium, expected) in new[] { ((string?)null, 90), (BoundedField, 110) })
            {
                CardInstance foe = null!;
                var w = new World(db => { LoadRealCards(db); LoadJson(Json, db); db.Add(Mon("WeakToGrass", "colorless", 1000, "grass")); db.Add(Mon("Dummy", "colorless", 1000, null)); });
                Real(w, "p1", "tw:TW-1", "active"); foe = Real(w, "p2", "t:WeakToGrass", "active");
                for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
                w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                if (stadium != null) PlayStadium(w, stadium);
                P1Attacks(w, "two"); Check.Eq(expected, foe.Damage, stadium ?? "no Stadium");
            }
        });
        yield return ("Bounded Field: nothing changes for a Pokemon that is not weak to the attacker (40 stays 40), and without the Stadium the ordinary rule holds", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:Dummy", "active"); }, BoundedField);
            P1Attacks(w, "slash"); Check.Eq(40, foe.Damage);
        });
    }
}
