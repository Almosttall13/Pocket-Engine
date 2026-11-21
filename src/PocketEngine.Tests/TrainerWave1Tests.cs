using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, wave 1 (Phase 4a): 7 Fossils and 12 other Items and Tools, each PLAYED as its real file from `data/cards/review-needed`.
/// Rows follow the PRINTED text (data/reference/cards.json), not the encoding.
/// </summary>
public static class TrainerWave1Tests
{
    private static readonly string[] Fossils = { "A2:A2-145", "B1:B1-214", "B1:B1-216", "B2:B2-144", "B2:B2-146", "B4:B4-146", "B4:B4-147" };
    private const string FishingNet = "A3:A3-143", LeafCape = "A3:A3-147", Leftovers = "A3B:A3B-067", Boat = "A4a:A4a-067", PrankSpinner = "B1:B1-213", Hammer = "B1:B1-215",
        Mittens = "B1:B1-220", Backpack = "B1a:B1a-066", Barrier = "B2:B2-148", Balloon = "B2A:B2A-087", OrderPad = "B4:B4-145", Goozooka = "B4A:B4A-068";

    private static CardDefinition Mon(string name, string type, int hp, int retreat = 0, int damage = 0)
    {
        var attacks = damage > 0 ? new List<AttackDefinition> { new() { Id = "hit", Name = LocalizedText.FromPlainString("Hit"), Cost = new(), Damage = damage } } : new();
        return new() { Id = name, Name = name, CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = attacks, RetreatCost = retreat } };
    }

    private static World Table() => new(db =>
    {
        LoadRealCards(db);
        db.Add(Mon("Dummy", "colorless", 1000)); db.Add(Mon("Splash", "water", 60)); db.Add(Mon("Ember", "fire", 60));
        db.Add(Mon("Grassy", "grass", 60, damage: 50)); db.Add(Mon("Rocky", "fighting", 60)); db.Add(Mon("Steelix", "metal", 100)); db.Add(Mon("Fireling", "fire", 100));
        db.Add(Mon("Magneton", "lightning", 100, damage: 50)); db.Add(Mon("Heliolisk", "lightning", 100, damage: 50)); db.Add(Mon("Striker", "colorless", 100, damage: 50)); db.Add(Mon("Slugger", "colorless", 100, damage: 80));
        db.Add(Mon("Swimmer", "water", 100, retreat: 1)); db.Add(Mon("Burner", "fire", 100, retreat: 1)); db.Add(Mon("Free", "colorless", 100, retreat: 0));
    });

    private static World Ready(Action<World>? setup = null, string player = "p1")
    {
        var w = Table();
        setup?.Invoke(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static string RealKey(World w, string name) => w.Db.All().First(d => d.Name == name && d.SetId != "t").Key;
    private static void ToDiscard(World w, string player, string key) => w.S.Player(player).Discard.Add(new CardInstance(w.Db.Get(key).Key, player));
    private static bool CanRetreat(World w, string p) => w.Engine.GenerateLegalActions(p).OfType<RetreatAction>().Any();
    private static void Settle(World w) { for (int i = 0; i < 10 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First()); }

    public static IEnumerable<(string, Action)> All()
    {
        // ---- the seven Fossils: one shape, every key checked
        foreach (var key in Fossils)
            yield return ($"Fossil {key}: plays as a 40-HP Basic that can't retreat, with its one ability, and lands on the Bench", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
                var def = w.Db.Get(key); var asMon = def.Trainer!.PlayAsPokemon!;
                Check.Eq(40, asMon.Hp); Check.False(asMon.CanRetreat); Check.Eq(1, asMon.Abilities.Count);
                var card = Real(w, "p1", key, "hand"); w.Engine.RebaselineInvariants();
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                Check.True(w.P1.Bench.Any(b => b.InstanceId == card.InstanceId), "on the Bench");
                Check.False(w.P1.Hand.Any(h => h.InstanceId == card.InstanceId), "no longer in hand");
            });

        // ---- Fishing Net: a random Basic [W] Pokemon from the discard pile
        yield return ("Fishing Net: puts a random Basic [W] Pokemon from your discard pile into your hand - never a Fire Basic or a Stage 1", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
            ToDiscard(w, "p1", "t:Ember"); w.P1.Discard.Add(new CardInstance(RealKey(w, "Wartortle"), "p1")); var water = new CardInstance(w.Db.Get("t:Splash").Key, "p1"); w.P1.Discard.Add(water);
            var net = Real(w, "p1", FishingNet, "hand"); w.Engine.RebaselineInvariants();
            w.Engine.Act(new PlayTrainerAction("p1", net.InstanceId));
            Check.True(w.P1.Hand.Any(c => c.InstanceId == water.InstanceId), "the Water Basic came to hand");
            Check.Eq(1, w.P1.Hand.Count(c => c.DefinitionKey == water.DefinitionKey), "just one");
            Check.Eq(2, w.P1.Discard.Count(c => c.DefinitionKey != net.DefinitionKey), "the Fire Basic and the Stage 1 stay (the Net itself is in the pile too)");
        });
        yield return ("Fishing Net: with no Basic [W] Pokemon in the discard pile it does nothing", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
            ToDiscard(w, "p1", "t:Ember"); var net = Real(w, "p1", FishingNet, "hand"); w.Engine.RebaselineInvariants(); int before = w.P1.Hand.Count;
            w.Engine.Act(new PlayTrainerAction("p1", net.InstanceId));
            Check.Eq(before - 1, w.P1.Hand.Count, "only the Net left the hand");
        });

        // ---- Hitting Hammer: 2 coins, both heads: discard a random Energy from the opponent's Active
        foreach (var (flips, expected) in new[] { (new[] { true, true }, 1), (new[] { true, false }, 2), (new[] { false, false }, 2) })
            yield return ($"Hitting Hammer: coins {string.Join(",", flips)} leave {expected} Energy on the opponent's Active", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active", "fire", "water"); });
                foreach (var f in flips) w.Rng.Coins.Enqueue(f);
                var h = Real(w, "p1", Hammer, "hand"); w.Engine.RebaselineInvariants();
                w.Engine.Act(new PlayTrainerAction("p1", h.InstanceId));
                Check.Eq(expected, w.P2.Active!.AttachedEnergy.Count);
            });

        // ---- Order Pad: flip a coin; heads: a random Item from the deck
        yield return ("Order Pad: heads puts a random Item card from your deck into your hand; tails does nothing", () =>
        {
            foreach (var heads in new[] { true, false })
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
                var item = Real(w, "p1", "B4:B4-146", "deck"); w.Engine.RebaselineInvariants(); w.Rng.Coins.Enqueue(heads);
                var pad = Real(w, "p1", OrderPad, "hand"); w.Engine.RebaselineInvariants(); int before = w.P1.Hand.Count;
                w.Engine.Act(new PlayTrainerAction("p1", pad.InstanceId));
                Check.Eq(heads, w.P1.Hand.Any(c => c.InstanceId == item.InstanceId), heads ? "the Item came to hand" : "tails: it stayed in the deck");
                Check.Eq(heads ? before : before - 1, w.P1.Hand.Count);
                Check.Eq(0, w.P1.Hand.Count(c => w.Db.Get(c.DefinitionKey).Trainer?.Kind == TrainerKind.Item && c.InstanceId != item.InstanceId && c.DefinitionKey != item.DefinitionKey), "no other Item taken");
            }
        });

        // ---- Prank Spinner: ONE card from among both hands, shuffled into ITS OWNER's deck
        yield return ("Prank Spinner: exactly one card leaves the two hands and goes into its owner's deck", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 2; i++) { Real(w, "p1", "t:Splash", "hand"); Real(w, "p2", "t:Ember", "hand"); } });
            var spin = Real(w, "p1", PrankSpinner, "hand"); w.Engine.RebaselineInvariants();
            int h1 = w.P1.Hand.Count - 1, h2 = w.P2.Hand.Count, d1 = w.P1.Deck.Count, d2 = w.P2.Deck.Count;
            w.Engine.Act(new PlayTrainerAction("p1", spin.InstanceId));
            Check.Eq(h1 + h2 - 1, w.P1.Hand.Count + w.P2.Hand.Count, "one card fewer in the two hands");
            Check.Eq(d1 + d2 + 1, w.P1.Deck.Count + w.P2.Deck.Count, "one more in the two decks");
            Check.Eq(h1 - w.P1.Hand.Count, w.P1.Deck.Count - d1, "each card goes to its owner's deck");
            var told = w.Log("CardsShuffledIntoDeck").ToList(); Check.True(told.Count >= 1, "told");
            foreach (var e in told) Check.True(e.ProjectFor("p1").Payload.ContainsKey("cards") && e.ProjectFor("p2").Payload.ContainsKey("cards"), "the card is shown to BOTH players");
        });
        yield return ("Prank Spinner: when only the opponent has cards in hand, the card comes from the opponent's hand", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 3; i++) Real(w, "p2", "t:Ember", "hand"); });
            var spin = Real(w, "p1", PrankSpinner, "hand"); w.Engine.RebaselineInvariants(); w.P1.Hand.RemoveAll(c => c.InstanceId != spin.InstanceId); w.Engine.RebaselineInvariants();
            int d2 = w.P2.Deck.Count;
            w.Engine.Act(new PlayTrainerAction("p1", spin.InstanceId));
            Check.Eq(2, w.P2.Hand.Count, "one left the opponent's hand"); Check.Eq(d2 + 1, w.P2.Deck.Count, "and went into the opponent's deck");
        });

        // ---- Clemont's Backpack: +20 damage from Magneton / Heliolisk this turn
        foreach (var (name, extra) in new[] { ("Magneton", 20), ("Heliolisk", 20), ("Striker", 0) })
            yield return ($"Clemont's Backpack: {name}'s attack does +{extra} to the opponent's Pokemon", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active"); Real(w, "p2", "t:Dummy", "active"); });
                var bag = Real(w, "p1", Backpack, "hand"); w.Engine.RebaselineInvariants();
                w.Engine.Act(new PlayTrainerAction("p1", bag.InstanceId)); w.Engine.Act(new AttackAction("p1", "hit"));
                Check.Eq(50 + extra, w.P2.Active!.Damage);
            });
        yield return ("Clemont's Backpack: lasts this turn only", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Magneton", "active"); Real(w, "p2", "t:Dummy", "active"); });
            var bag = Real(w, "p1", Backpack, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", bag.InstanceId));
            w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(50, w.P2.Active!.Damage, "no bonus on a later turn");
        });

        // ---- Team Rocket's Goo-zooka: the opponent's Active Retreat Cost is 1 more during their next turn
        yield return ("Team Rocket's Goo-zooka: the opponent's Active can't pay a Retreat Cost of 1 + 1 with one Energy, but can without the Goo-zooka", () =>
        {
            foreach (var played in new[] { true, false })
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Swimmer", "active", "water"); Real(w, "p2", "t:Free", "bench"); });
                if (played) { var z = Real(w, "p1", Goozooka, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", z.InstanceId)); }
                w.Engine.Act(new EndTurnAction("p1"));
                Check.Eq(!played, CanRetreat(w, "p2"), played ? "cost 2, one Energy: no retreat" : "cost 1, one Energy: retreat");
            }
        });

        // ---- Leaf Cape: +30 HP to a [G] Pokemon
        foreach (var (name, survives) in new[] { ("Grassy", true), ("Rocky", false) })
            yield return ($"Leaf Cape: on {name} (60 HP) an 80-damage attack {(survives ? "leaves it with 10 HP" : "Knocks it Out - no bonus for a non-[G] Pokemon")}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Slugger", "active"); Real(w, "p2", "t:" + name, "active"); Real(w, "p2", "t:Dummy", "bench"); }, "p2");
                var cape = Real(w, "p2", LeafCape, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p2", cape.InstanceId, Pick(w.P2.Active!)));
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction("p1", "hit")); Settle(w);
                if (survives) Check.Eq(80, w.P2.Active!.Damage, "alive with 10 HP left"); else Check.True(w.P2.Discard.Any(c => c.DefinitionKey == w.Db.Get("t:Rocky").Key), "Knocked Out");
            });

        // ---- Leftovers: at the end of YOUR turn, heal 10 from the Active holder
        yield return ("Leftovers: heals 10 from its Active holder at the end of your turn, and not at the end of the opponent's turn", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Free", "active"); Real(w, "p2", "t:Dummy", "active"); });
            var tool = Real(w, "p1", Leftovers, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", tool.InstanceId));
            w.P1.Active!.Damage = 30; w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1")); Check.Eq(20, w.P1.Active!.Damage, "healed 10 at the end of its own turn");
            w.Engine.Act(new EndTurnAction("p2")); Check.Eq(20, w.P1.Active!.Damage, "nothing at the end of the opponent's turn");
        });
        yield return ("Leftovers: a Benched holder is not healed", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Free", "active"); Real(w, "p2", "t:Dummy", "active"); });
            var tool = Real(w, "p1", Leftovers, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", tool.InstanceId));
            var holder = w.P1.Active!; Real(w, "p1", "t:Free", "bench"); w.Engine.RebaselineInvariants();
            w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId)); Check.True(w.P1.Bench.Any(b => b.InstanceId == holder.InstanceId), "the holder is on the Bench");
            holder.Damage = 30; w.Engine.RebaselineInvariants(); w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(30, holder.Damage);
        });

        // ---- Inflatable Boat / Big Air Balloon
        foreach (var (name, can) in new[] { ("Swimmer", true), ("Burner", false) })
            yield return ($"Inflatable Boat: a {name} (Retreat Cost 1, no Energy) {(can ? "can" : "can't")} retreat with it", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Dummy", "active"); });
                Check.False(CanRetreat(w, "p1"), "no Boat: can't");
                var boat = Real(w, "p1", Boat, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", boat.InstanceId, Pick(w.P1.Active!)));
                Check.Eq(can, CanRetreat(w, "p1"));
            });
        yield return ("Inflatable Boat: only the holder benefits - the opponent's own [W] Pokemon still can't retreat", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Swimmer", "active"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Swimmer", "active"); Real(w, "p2", "t:Free", "bench"); });
            var boat = Real(w, "p1", Boat, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", boat.InstanceId, Pick(w.P1.Active!)));
            Check.True(CanRetreat(w, "p1"), "the holder can"); w.Engine.Act(new EndTurnAction("p1"));
            Check.False(CanRetreat(w, "p2"), "the opponent's [W] Pokemon, with no Boat, cannot");
        });
        foreach (var (name, can) in new[] { ("Charizard", true), ("Charmeleon", false) })
            yield return ($"Big Air Balloon: on a {name} (no Energy) retreating {(can ? "is free - a Stage 2 has no Retreat Cost" : "is still refused - only a Stage 2 benefits")}", () =>
            {
                var w = Ready(w => { Real(w, "p1", name, "active"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Dummy", "active"); });
                var b = Real(w, "p1", Balloon, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", b.InstanceId, Pick(w.P1.Active!)));
                Check.Eq(can, CanRetreat(w, "p1"));
            });

        // ---- Lucky Mittens: draw a card when the holder's attack Knocks Out
        yield return ("Lucky Mittens: the holder's attack Knocking Out an opposing Pokemon draws a card; an attack that does not, draws none", () =>
        {
            foreach (var ko in new[] { true, false })
            {
                var w = Ready(w => { Real(w, "p1", "t:Striker", "active"); Real(w, "p2", ko ? "t:Dummy" : "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench"); });
                if (ko) { w.P2.Active!.Damage = 990; }
                var mit = Real(w, "p1", Mittens, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", mit.InstanceId));
                int before = w.P1.Hand.Count; w.Engine.Act(new AttackAction("p1", "hit")); Settle(w);
                Check.Eq(ko ? before + 1 : before, w.P1.Hand.Count);
            }
        });

        // ---- Metal Core Barrier: -50 from attacks for a [M] Pokemon; discarded at the end of the opponent's turn
        foreach (var (name, taken) in new[] { ("Steelix", 0), ("Fireling", 50) })
            yield return ($"Metal Core Barrier: a {name} takes {taken} from a 50-damage attack", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Striker", "active"); Real(w, "p2", "t:" + name, "active"); }, "p2");
                var bar = Real(w, "p2", Barrier, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p2", bar.InstanceId));
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction("p1", "hit"));
                Check.Eq(taken, w.P2.Active!.Damage);
            });
        yield return ("Metal Core Barrier: stays through your own turn end and is discarded at the end of your opponent's turn", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Steelix", "active"); }, "p2");
            var bar = Real(w, "p2", Barrier, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p2", bar.InstanceId));
            w.Engine.Act(new EndTurnAction("p2")); Check.Eq(1, w.P2.Active!.AttachedTools.Count, "still attached after its own turn");
            w.Engine.Act(new EndTurnAction("p1")); Check.Eq(0, w.P2.Active!.AttachedTools.Count, "discarded at the end of the opponent's turn");
            Check.True(w.P2.Discard.Any(c => c.InstanceId == bar.InstanceId), "in the discard pile");
        });
    }
}
