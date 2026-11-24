using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Tier D Trainers (design note: claude/trainer-tier-d-design.md): Acerola (MoveDamage `amount`), Hiker and Morty (ArrangeDeckTop), Cheren (an incoming modifier that reads the attacker).</summary>
public static class TrainerTierDTests
{
    private const string Acerola = "A3:A3-148";

    private static CardDefinition Mon(string name, string type, int hp, string? weakness = null) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = new(), RetreatCost = 0, Weakness = weakness },
    };

    /// <summary>A Pokemon with one free attack `hit`: `damage` to the opponent's Active, or (`bench`) to their one Benched Pokemon.</summary>
    private static CardDefinition Hitter(string name, int damage, bool bench = false)
    {
        var def = Mon(name, "colorless", 200);
        var target = bench ? new EffectTarget { Spec = TargetSpecs.BenchChoice("opponent", SelectionModes.Controller, "Choose a Benched Pokemon") } : EffectTarget.OfKeyword("activeOpponent");
        def.Pokemon!.Attacks.Add(new AttackDefinition { Id = "hit", Name = LocalizedText.FromPlainString("Hit"), Cost = new(), Damage = bench ? null : damage, Effects = bench ? new() { new EffectData { Type = "Damage", Amount = NumberOrKeyword.OfNumber(damage), Target = target } } : new() });
        return def;
    }

    private static World ReadyUsing(Action<World> setup, bool desugared, params CardDefinition[] extra)
    {
        var w = new World(db =>
        {
            if (desugared) db.AddSharedFrom(TestData.Desugared);
            else LoadRealCards(db);
            foreach (var m in new[] { Mon("Dummy", "colorless", 1000), Mon("Large", "colorless", 100), Mon("Palossand", "psychic", 120), Mon("Mimikyu", "psychic", 70), Mon("Fragile", "colorless", 100, "psychic"), Mon("Brawler", "fighting", 100), Mon("Mystic", "psychic", 100), Mon("Tag1", "colorless", 100), Mon("Tag2", "colorless", 100), Mon("Tag3", "colorless", 100), Mon("Watchog", "colorless", 200), Hitter("Striker ex", 150), Hitter("Weak ex", 50), Hitter("Mid ex", 120), Mon("Sturdy", "colorless", 300), Hitter("Striker", 150), Hitter("Sniper ex", 150, bench: true) }.Concat(extra)) db.Add(m);
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static CardInstance Play(World w, string player, string key)
    {
        var card = Real(w, player, key, "hand"); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction(player, card.InstanceId, null));
        return card;
    }

    private const string Cheren = "B3:B3-151", Stoutland = "A3a:A3a-056";
    private const string Hiker = "A4:A4-161", Morty = "A4a:A4a-071";

    /// <summary>Cards in the deck in this order (index 0 is the top), after clearing it; the four Dummy cards the world adds come below them.</summary>
    private static List<CardInstance> Stack(World w, string player, params string[] keys) { w.S.Player(player).Deck.Clear(); return keys.Select(k => Real(w, player, k, "deck")).ToList(); }

    private static void Order(World w, string player, params CardInstance[] order) =>
        w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstances(w.S.PendingChoice!.ContextId, order.Select(c => c.InstanceId).ToList())));

    private static List<string> Top(PlayerState p, int n) => p.Deck.Take(n).Select(c => c.InstanceId).ToList();

    private static void Answer(World w, string player, CardInstance chosen) =>
        w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, chosen.InstanceId)));

    public static IEnumerable<(string, Action)> All()
    {
        foreach (bool desugared in new[] { false, true })
            foreach (var (name, run) in ForData(desugared))
                yield return ($"{(desugared ? "generated" : "authored")} {name}", run);
    }

    private static IEnumerable<(string, Action)> ForData(bool desugared)
    {
        World Ready(Action<World> setup, params CardDefinition[] extra) => ReadyUsing(setup, desugared, extra);

        // ---- G22 Acerola: "Choose 1 of your Palossand or Mimikyu that has damage on it, and move 40 of its damage to your opponent's Active Pokemon."
        yield return ("Acerola: 40 of the chosen Pokemon's damage moves to the opponent's Active; the rest stays where it was", () =>
        {
            CardInstance mimikyu = null!, foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); foe = Real(w, "p2", "t:Large", "active"); });
            mimikyu.Damage = 60; foe.Damage = 10;
            var card = Play(w, "p1", Acerola);
            Check.Eq(null, w.S.PendingChoice, "one Pokemon qualifies, so there is nothing to choose");
            Check.Eq(20, mimikyu.Damage, "60 - 40"); Check.Eq(50, foe.Damage, "10 + 40");
            Check.Eq(1, w.Log("DamageMoved").Count(), "one move, as for Dusknoir");
            Check.True(w.P1.Discard.Any(c => c.InstanceId == card.InstanceId), "the Supporter is discarded");
        });
        yield return ("Acerola: a Pokemon holding less than 40 damage moves all of it (the owner's ruling) and keeps none - even a single 10", () =>
        {
            foreach (int held in new[] { 30, 10 })
            {
                CardInstance palossand = null!, foe = null!;
                var w = Ready(w => { Real(w, "p1", "t:Large", "active"); palossand = Real(w, "p1", "t:Palossand", "bench"); foe = Real(w, "p2", "t:Large", "active"); });
                palossand.Damage = held; Play(w, "p1", Acerola);
                Check.Eq(0, palossand.Damage, $"{held}: nothing left"); Check.Eq(held, foe.Damage, "what it held, not 40");
            }
        });
        yield return ("Acerola: exactly 40 damage moves all of it; the offer is only a Palossand or Mimikyu with damage on it (an undamaged one and a damaged Pokemon of another name are not choices)", () =>
        {
            CardInstance palossand = null!, mimikyu = null!, clean = null!, large = null!, foe = null!;
            var w = Ready(w =>
            {
                large = Real(w, "p1", "t:Large", "active"); palossand = Real(w, "p1", "t:Palossand", "bench"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); clean = Real(w, "p1", "t:Mimikyu", "bench");
                foe = Real(w, "p2", "t:Large", "active");
            });
            large.Damage = 50; palossand.Damage = 40; mimikyu.Damage = 90 - 30;
            Play(w, "p1", Acerola);
            var offered = w.S.PendingChoice!.Candidates.Select(c => c.Id).ToList();
            Check.Eq(2, offered.Count, "Palossand and the damaged Mimikyu only");
            Check.Eq("p1", w.S.PendingChoice.PlayerId);
            Check.Throws<RuleViolation>(() => Answer(w, "p1", clean));
            Check.Throws<RuleViolation>(() => Answer(w, "p1", large));
            string saved = w.Engine.Save();
            Answer(w, "p1", palossand);
            Check.Eq(0, palossand.Damage); Check.Eq(40, foe.Damage); Check.Eq(60, mimikyu.Damage, "the Pokemon that was not chosen is untouched"); Check.Eq(50, large.Damage); Check.Eq(0, clean.Damage);
            string direct = w.Engine.Save(); w.Engine.Load(saved); Answer(w, "p1", palossand);
            Check.Eq(direct, w.Engine.Save(), "the saved damage selection resumes exactly once");
        });
        yield return ("Acerola: moved damage is not dealt - the opponent's Weakness does not add to it", () =>
        {
            CardInstance mimikyu = null!, foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); foe = Real(w, "p2", "t:Fragile", "active"); });
            mimikyu.Damage = 50; Play(w, "p1", Acerola);
            Check.Eq(40, foe.Damage, "40, not 40 + the Weakness bonus");
        });
        yield return ("Acerola: the moved damage can Knock the opponent's Active Out, and the points are Acerola's player's", () =>
        {
            CardInstance mimikyu = null!, foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); foe = Real(w, "p2", "t:Large", "active"); Real(w, "p2", "t:Large", "bench"); });
            mimikyu.Damage = 60; foe.Damage = 70; Play(w, "p1", Acerola);
            Check.Eq(1, w.P1.Points, "a point for the player who played Acerola");
            Check.True(w.P2.Discard.Any(c => c.InstanceId == foe.InstanceId), "the Knocked Out Pokemon is in its owner's discard pile");
        });
        yield return ("Acerola: with no Palossand or Mimikyu that has damage on it the Supporter cannot be played", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Mimikyu", "active"); Real(w, "p1", "t:Large", "bench").Damage = 30; Real(w, "p2", "t:Large", "active"); });
            var card = Real(w, "p1", Acerola, "hand"); w.Engine.RebaselineInvariants();
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId, null)));
        });
        yield return ("MoveDamage `amount`: a positive number loads; zero, a negative number and a reference are refused (Dusknoir, which moves all, has none)", () =>
        {
            string Card(string body) => $$"""{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "T", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "MoveDamage", "target": "chooseOwn", "destination": "activeOpponent", {{body}} } ], "text": {} } } ] }""";
            void Load(string body) { var p = Path.GetTempFileName(); File.WriteAllText(p, Card(body)); try { new CardDatabase().LoadSetFile(p); } finally { File.Delete(p); } }
            Load("\"amount\": 40");
            Check.Throws<InvalidDataException>(() => Load("\"amount\": 0"));
            Check.Throws<InvalidDataException>(() => Load("\"amount\": -10"));
            Check.Throws<JsonException>(() => Load("\"amount\": 40.5")); // the card reader already refuses a fraction
            Check.Throws<InvalidDataException>(() => Load("\"amount\": { \"ref\": \"x\", \"of\": \"count\" }"));
        });

        // ---- G21 Hiker: "For each of your [F] Pokemon in play, look at that many cards from the top of your deck and put them back in any order."
        yield return ("Hiker: one [F] Pokemon for each card - Active and Bench both count, a Pokemon of another type does not; the player orders that many top cards and nothing is shuffled", () =>
        {
            CardInstance a = null!, b = null!, c = null!; List<CardInstance> deck = null!;
            var w = Ready(w => { Real(w, "p1", "t:Brawler", "active"); Real(w, "p1", "t:Brawler", "bench"); Real(w, "p1", "t:Mystic", "bench"); Real(w, "p2", "t:Large", "active"); deck = Stack(w, "p1", "t:Tag1", "t:Tag2", "t:Tag3", "t:Large"); (a, b, c) = (deck[0], deck[1], deck[2]); });
            int shuffles = w.Rng.ShuffleCalls; var card = Play(w, "p1", Hiker);
            var pc = w.S.PendingChoice!;
            Check.Eq("order", pc.Kind); Check.Eq("p1", pc.PlayerId); Check.Seq(new[] { a.InstanceId, b.InstanceId }, pc.Options, "the top TWO cards (two [F] Pokemon), not three");
            Check.Eq("chooserOnly", pc.Visibility, "the order question is shown to the chooser only");
            Check.Throws<RuleViolation>(() => Order(w, "p1", a, c));
            Check.Throws<RuleViolation>(() => Order(w, "p2", b, a));
            string saved = w.Engine.Save();
            Order(w, "p1", b, a);
            Check.Seq(new[] { b.InstanceId, a.InstanceId, c.InstanceId }, Top(w.P1, 3), "the two are back in the chosen order, the third untouched");
            Check.Eq(4 + 4, w.P1.Deck.Count, "no card left the deck");
            Check.Eq(shuffles, w.Rng.ShuffleCalls, "the deck is not shuffled");
            Check.True(w.P1.Discard.Any(x => x.InstanceId == card.InstanceId), "the Supporter is discarded");
            var looked = w.Log("DeckLooked").Single();
            Check.Eq("p1", (string?)looked.Payload["playerId"]); Check.Eq("p1", (string?)looked.Payload["viewerId"]); Check.Eq(2, (int)looked.Payload["count"]!);
            Check.Seq(new[] { b.InstanceId, a.InstanceId }, ((IEnumerable<Dictionary<string, string>>)looked.Payload["cards"]!).Select(x => x["instanceId"]), "told in the order the cards now lie, so what a viewer remembers of the top is the real top");
            Check.False(EventRedaction.Project(looked.Payload, "p2").ContainsKey("cards"), "the opponent does not see the cards");
            string direct = w.Engine.Save(); w.Engine.Load(saved); Order(w, "p1", b, a);
            Check.Eq(direct, w.Engine.Save(), "the saved order resumes without looking again");
        });
        yield return ("Hiker: three [F] Pokemon, three cards: the player decides all three positions", () =>
        {
            CardInstance a = null!, b = null!, c = null!; List<CardInstance> deck = null!;
            var w = Ready(w => { Real(w, "p1", "t:Brawler", "active"); Real(w, "p1", "t:Brawler", "bench"); Real(w, "p1", "t:Brawler", "bench"); Real(w, "p2", "t:Large", "active"); deck = Stack(w, "p1", "t:Tag1", "t:Tag2", "t:Tag3"); (a, b, c) = (deck[0], deck[1], deck[2]); });
            Play(w, "p1", Hiker); Check.Eq(3, w.S.PendingChoice!.Options.Count);
            Order(w, "p1", c, a, b);
            Check.Seq(new[] { c.InstanceId, a.InstanceId, b.InstanceId }, Top(w.P1, 3));
        });
        yield return ("Hiker: with ONE [F] Pokemon there is no order to choose: no question, the top card is shown to the player, the deck is unchanged", () =>
        {
            List<CardInstance> deck = null!;
            var w = Ready(w => { Real(w, "p1", "t:Brawler", "active"); Real(w, "p2", "t:Large", "active"); deck = Stack(w, "p1", "t:Tag1", "t:Tag2"); });
            Play(w, "p1", Hiker);
            Check.Eq(null, w.S.PendingChoice); Check.Seq(deck.Select(x => x.InstanceId), Top(w.P1, 2));
            var looked = w.Log("DeckLooked").Single(); Check.Eq(1, (int)looked.Payload["count"]!);
            Check.Seq(new[] { deck[0].InstanceId }, ((IEnumerable<Dictionary<string, string>>)looked.Payload["cards"]!).Select(x => x["instanceId"]));
        });
        yield return ("Hiker: with NO [F] Pokemon nothing is looked at (no question, no event) and the Supporter is still spent", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Mystic", "active"); Real(w, "p2", "t:Large", "active"); Stack(w, "p1", "t:Tag1", "t:Tag2"); });
            var card = Play(w, "p1", Hiker);
            Check.Eq(null, w.S.PendingChoice); Check.Eq(0, w.Log("DeckLooked").Count()); Check.True(w.P1.Discard.Any(x => x.InstanceId == card.InstanceId));
        });
        yield return ("Hiker: more [F] Pokemon than cards in the deck looks at the whole deck, no more", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Brawler", "active"); for (int i = 0; i < 3; i++) Real(w, "p1", "t:Brawler", "bench"); Real(w, "p2", "t:Large", "active"); Stack(w, "p1", "t:Tag1", "t:Tag2"); });
            w.P1.Deck.RemoveRange(2, w.P1.Deck.Count - 2); w.Engine.RebaselineInvariants(); // the world added four cards below the two
            var top = w.P1.Deck.ToList();
            Play(w, "p1", Hiker);
            Check.Eq(2, w.S.PendingChoice!.Options.Count, "four [F] Pokemon, a deck of two: two are offered");
            Order(w, "p1", top[1], top[0]);
            Check.Eq(null, w.S.PendingChoice, "answering the two completes it"); Check.Seq(new[] { top[1].InstanceId, top[0].InstanceId }, Top(w.P1, 2));
        });

        // ---- G21 Morty: "For each of your [P] Pokemon in play, look at that many cards from the top of your opponent's deck and put them back in any order."
        yield return ("Morty: the player counts THEIR [P] Pokemon, orders the top of the OPPONENT's deck, and their own deck is untouched", () =>
        {
            CardInstance a = null!, b = null!; List<CardInstance> mine = null!;
            var w = Ready(w =>
            {
                Real(w, "p1", "t:Mystic", "active"); Real(w, "p1", "t:Mystic", "bench"); Real(w, "p1", "t:Brawler", "bench");
                for (int i = 0; i < 3; i++) Real(w, "p2", "t:Mystic", i == 0 ? "active" : "bench"); // the opponent's own [P] Pokemon do not count
                mine = Stack(w, "p1", "t:Tag1", "t:Tag2"); var theirs = Stack(w, "p2", "t:Tag3", "t:Large", "t:Large"); (a, b) = (theirs[0], theirs[1]);
            });
            var mineBefore = Top(w.P1, 2); int shuffles = w.Rng.ShuffleCalls; Play(w, "p1", Morty);
            var pc = w.S.PendingChoice!;
            Check.Eq("p1", pc.PlayerId, "the player who played Morty chooses"); Check.Seq(new[] { a.InstanceId, b.InstanceId }, pc.Options, "two cards (two of THEIR [P] Pokemon), from the opponent's deck"); Check.Eq("chooserOnly", pc.Visibility);
            Check.Throws<RuleViolation>(() => Order(w, "p1", a, mine[0]));
            Check.Throws<RuleViolation>(() => Order(w, "p2", b, a));
            string saved = w.Engine.Save();
            Order(w, "p1", b, a);
            Check.Seq(new[] { b.InstanceId, a.InstanceId }, Top(w.P2, 2), "the opponent's deck is reordered"); Check.Seq(mineBefore, Top(w.P1, 2), "the player's own deck is untouched");
            Check.Eq(shuffles, w.Rng.ShuffleCalls, "nothing is shuffled");
            string direct = w.Engine.Save(); w.Engine.Load(saved); Order(w, "p1", b, a);
            Check.Eq(direct, w.Engine.Save(), "the saved opposing deck order resumes exactly once");
        });
        yield return ("Morty: the opponent is told their deck was looked at and by whom, and NOTHING about which cards or in what order; the player who looked is told the cards", () =>
        {
            CardInstance a = null!, b = null!;
            var w = Ready(w => { Real(w, "p1", "t:Mystic", "active"); Real(w, "p1", "t:Mystic", "bench"); Real(w, "p2", "t:Large", "active"); var t = Stack(w, "p2", "t:Tag1", "t:Tag2", "t:Tag3"); (a, b) = (t[0], t[1]); });
            Play(w, "p1", Morty); Order(w, "p1", b, a);
            var looked = w.Log("DeckLooked").Single();
            Check.Eq("p2", (string?)looked.Payload["playerId"], "it is p2's deck"); Check.Eq("p1", (string?)looked.Payload["viewerId"], "p1 looked"); Check.Eq(2, (int)looked.Payload["count"]!);
            var forOpponent = EventRedaction.Project(looked.Payload, "p2");
            Check.Eq("p2", (string?)forOpponent["playerId"], "the opponent still sees that THEIR deck was looked at"); Check.Eq("p1", (string?)forOpponent["viewerId"], "and by whom"); Check.False(forOpponent.ContainsKey("cards"), "but not which cards, so not their order either");
            var forActor = EventRedaction.Project(looked.Payload, "p1");
            Check.Seq(new[] { b.InstanceId, a.InstanceId }, ((IEnumerable<Dictionary<string, string>>)forActor["cards"]!).Select(x => x["instanceId"]), "the player who looked sees the cards in the order they were put back");
        });
        yield return ("Morty: with ONE [P] Pokemon the player is only shown the opponent's top card (no order to choose); with none, nothing happens", () =>
        {
            CardInstance top = null!;
            var w = Ready(w => { Real(w, "p1", "t:Mystic", "active"); Real(w, "p2", "t:Mystic", "active"); Real(w, "p2", "t:Mystic", "bench"); top = Stack(w, "p2", "t:Tag1", "t:Tag2")[0]; });
            Play(w, "p1", Morty);
            Check.Eq(null, w.S.PendingChoice); var looked = w.Log("DeckLooked").Single(); Check.Eq("p2", (string?)looked.Payload["playerId"]);
            Check.Seq(new[] { top.InstanceId }, ((IEnumerable<Dictionary<string, string>>)looked.Payload["cards"]!).Select(x => x["instanceId"]));
            var w0 = Ready(w => { Real(w, "p1", "t:Brawler", "active"); Real(w, "p2", "t:Mystic", "active"); Stack(w, "p2", "t:Tag1", "t:Tag2"); });
            Play(w0, "p1", Morty); Check.Eq(0, w0.Log("DeckLooked").Count(), "none of THEIR [P] Pokemon in play: nobody looks");
        });
        yield return ("ArrangeDeckTop: refused at load with both `count` and `per`, with a count of 0, and with a target that is not a player keyword", () =>
        {
            string Card(string body) => $$"""{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "T", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "ArrangeDeckTop", {{body}} } ], "text": {} } } ] }""";
            void Load(string body) { var p = Path.GetTempFileName(); File.WriteAllText(p, Card(body)); try { new CardDatabase().LoadSetFile(p); } finally { File.Delete(p); } }
            const string Per = "\"per\": { \"subject\": \"player\", \"count\": \"boardSize\" }";
            Load("\"count\": 3"); Load(Per); Load("\"target\": \"allOpponent\", " + Per); Load("\"target\": \"self\", \"count\": 2");
            Check.Throws<InvalidDataException>(() => Load("\"count\": 3, " + Per));
            Check.Throws<InvalidDataException>(() => Load("\"count\": 0"));
            Check.Throws<InvalidDataException>(() => Load("\"target\": \"activeOpponent\", \"count\": 2"));
            Check.Throws<InvalidDataException>(() => Load("\"target\": { \"query\": { \"entity\": \"pokemon\", \"zone\": { \"location\": \"bench\" }, \"owner\": \"opponent\" }, \"selection\": { \"cardinality\": { \"mode\": \"exactly\", \"value\": 1 } } }, \"count\": 2"));
        });

        // ---- G20 Cheren: "During your opponent's next turn, all of your Watchog and Stoutland take -100 damage from attacks from your opponent's Pokemon ex."
        foreach (var (defender, key, attacker, taken, why) in new[]
        {
            ("Watchog", "t:Watchog", "t:Striker ex", 50, "an ex's 150-damage attack: 100 less"),
            ("Stoutland", Stoutland, "t:Mid ex", 20, "Stoutland too: 120 - 100"),
            ("Watchog", "t:Watchog", "t:Striker", 150, "an attacker that is not an ex: no reduction"),
            ("Sturdy", "t:Sturdy", "t:Striker ex", 150, "a Pokemon that is neither Watchog nor Stoutland: no reduction"),
        })
            yield return ($"Cheren: a {defender} hit by {attacker.Replace("t:", "")} takes {taken} ({why})", () =>
            {
                CardInstance mine = null!;
                var w = Ready(w => { mine = Real(w, "p1", key, "active"); Real(w, "p2", attacker, "active", "colorless"); }); // an Energy: the real Stoutland's Guard Dog Visage makes the opponent's attacks cost 1 more
                Play(w, "p1", Cheren); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit"));
                Check.Eq(taken, mine.Damage);
            });
        yield return ("Cheren: damage never goes below 0 (an ex's 50-damage attack on a Watchog does nothing)", () =>
        {
            CardInstance mine = null!;
            var w = Ready(w => { mine = Real(w, "p1", "t:Watchog", "active"); Real(w, "p2", "t:Weak ex", "active"); });
            Play(w, "p1", Cheren); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit")); Check.Eq(0, mine.Damage);
        });
        yield return ("Cheren: a Benched Watchog is protected too (an ex's attack that hits the Bench)", () =>
        {
            CardInstance bench = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); bench = Real(w, "p1", "t:Watchog", "bench"); Real(w, "p2", "t:Sniper ex", "active"); });
            Play(w, "p1", Cheren); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit"));
            Check.Eq(50, bench.Damage, "150 - 100");
        });
        yield return ("Cheren: the reduction is about the Pokemon that ATTACKS - an ex on the opponent's Bench does not count", () =>
        {
            CardInstance mine = null!;
            var w = Ready(w => { mine = Real(w, "p1", "t:Watchog", "active"); Real(w, "p2", "t:Striker", "active"); Real(w, "p2", "t:Striker ex", "bench"); });
            Play(w, "p1", Cheren); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit"));
            Check.Eq(150, mine.Damage);
        });
        yield return ("Cheren: only the opponent's NEXT turn - the turn after that the reduction is gone", () =>
        {
            CardInstance mine = null!;
            var w = Ready(w => { mine = Real(w, "p1", "t:Watchog", "active"); Real(w, "p2", "t:Striker ex", "active"); });
            Play(w, "p1", Cheren); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit"));
            Check.Eq(150, mine.Damage);
        });
    }
}
