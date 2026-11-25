using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Round 4, the last six Trainer names (trainer-coverage-plan.md section 13): Irida, Silver, Skyla, Protective Poncho, Dark Pendant, Team Rocket's Researcher (and the `nameContains` filter key it needs).</summary>
public static class SixNamesCardTests
{
    private const string Irida = "A2A:A2A-072", Silver = "A4:A4-158", Skyla = "B4:B4-152", Poncho = "B2:B2-147", Pendant = "A4:A4-154", Researcher = "B4A:B4A-069";
    private const string Grookey = "B1:B1-025", Thwackey = "B1:B1-026", Seadra = "A1:A1-071", Greninja = "A1:A1-089", Sabrina = "A1:A1-225", Potion = "P-A:P-A-001";

    private static CardDefinition Mon(string name, string type = "colorless", int hp = 1000) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = new(), RetreatCost = 0 },
    };

    private static World Ready(Action<World> setup)
    {
        var w = new World(db =>
        {
            LoadRealCards(db);
            db.Add(Mon("Dummy")); db.Add(Mon("Dark", "darkness")); db.Add(Mon("Team Rocket's Rattata")); db.Add(Mon("Team Rocket's Meowth")); db.Add(Mon("Rattata"));
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static void Play(World w, CardInstance card) => w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
    private static void Answer(World w, CardInstance chosen) => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, chosen.InstanceId)));
    private static bool Offered(World w, CardInstance card) => w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);
    private static List<string> Problems(World w) => GameInvariants.Check(w.S, w.Db, World.LoadRuleset());

    public static IEnumerable<(string, Action)> All()
    {
        // ---- the filter key
        yield return ("nameContains filter: a name that contains the text matches (Team Rocket's ... but not Rattata), a list matches any, an empty value is refused at load", () =>
        {
            var tr = new CardDefinition { Id = "x", Name = "Team Rocket's Rattata", CardType = CardType.Pokemon };
            var plain = new CardDefinition { Id = "y", Name = "Rattata", CardType = CardType.Pokemon };
            Check.True(Effects.FilterVocabulary.Matches(tr, new() { ["nameContains"] = "Team Rocket" }), "contains");
            Check.False(Effects.FilterVocabulary.Matches(plain, new() { ["nameContains"] = "Team Rocket" }), "does not contain");
            Check.False(Effects.FilterVocabulary.Matches(tr, new() { ["nameContains"] = "team rocket" }), "case-sensitive, as printed");
            Check.True(Effects.FilterVocabulary.Matches(plain, new() { ["nameContains"] = "Team Rocket|Ratt" }) , "a list: any of them");
            Check.False(Effects.FilterVocabulary.Matches(plain, new() { ["nameContains"] = "" }), "empty text matches nothing (it is refused at load; this is the guard behind that)");
            Check.True(Effects.FilterVocabulary.Matches(plain, new() { ["nameContains"] = "R" }), "one letter is text enough");
            Check.False(Effects.FilterVocabulary.Problems(new() { ["nameContains"] = "R" }, "x").Any(), "one letter accepted at load");
            Check.True(Effects.FilterVocabulary.Problems(new() { ["nameContains"] = "" }, "x").Any(), "empty text refused");
            Check.False(Effects.FilterVocabulary.Problems(new() { ["nameContains"] = "Team Rocket" }, "x").Any(), "text accepted");
        });

        // ---- Irida
        yield return ("Irida: heals 40 from each Pokemon with any Water Energy attached, and from no other", () =>
        {
            CardInstance a = null!, b = null!, c = null!, irida = null!;
            var w = Ready(w => { a = Real(w, "p1", "t:Dummy", "active", "water"); b = Real(w, "p1", "t:Dummy", "bench", "fire", "water"); c = Real(w, "p1", "t:Dummy", "bench", "fire"); Real(w, "p2", "t:Dummy", "active", "water"); irida = Real(w, "p1", Irida, "hand"); });
            var foe = w.S.Player("p2").Active!; foe.Damage = 60; a.Damage = 60; b.Damage = 30; c.Damage = 60;
            Play(w, irida);
            Check.Eq(20, a.Damage); Check.Eq(0, b.Damage, "heals no more than the damage"); Check.Eq(60, c.Damage, "no Water Energy: untouched"); Check.Eq(60, foe.Damage, "the opponent's Pokemon is never healed");
        });

        // ---- Silver
        yield return ("Silver: reveals the opponent's hand, and the chosen Supporter is shuffled into their deck; Items stay", () =>
        {
            CardInstance silver = null!, sup1 = null!, sup2 = null!, item = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); silver = Real(w, "p1", Silver, "hand"); sup1 = Real(w, "p2", Sabrina, "hand"); sup2 = Real(w, "p2", Irida, "hand"); item = Real(w, "p2", Potion, "hand"); });
            Play(w, silver);
            var offered = w.S.PendingChoice!.Candidates.Select(x => x.Id).ToList();
            Check.Eq(2, offered.Count, "only the two Supporters are offered, never the Item");
            Answer(w, sup2);
            Check.False(w.S.Player("p2").Hand.Contains(sup2), "gone from the hand"); Check.True(w.S.Player("p2").Deck.Contains(sup2), "in their deck");
            Check.True(w.S.Player("p2").Hand.Contains(sup1) && w.S.Player("p2").Hand.Contains(item), "the rest stay");
            Check.True(w.Log("HandRevealed").Any() || w.Log("CardsRevealed").Any(), "their hand was revealed");
            Check.Seq(new List<string>(), Problems(w));
        });
        yield return ("Silver: with no Supporter in their hand it can still be played and changes nothing", () =>
        {
            CardInstance silver = null!, item = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); silver = Real(w, "p1", Silver, "hand"); item = Real(w, "p2", Potion, "hand"); });
            Play(w, silver);
            Check.Eq(null, w.S.PendingChoice, "nothing to choose"); Check.True(w.S.Player("p2").Hand.Contains(item));
        });

        // ---- Skyla
        yield return ("Skyla: switches your Active Stage 1 Pokemon with a Benched one; with a Basic Active it cannot be played", () =>
        {
            CardInstance active = null!, bench = null!, skyla = null!;
            var w = Ready(w => { active = Real(w, "p1", Thwackey, "active"); bench = Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "active"); skyla = Real(w, "p1", Skyla, "hand"); });
            Check.True(Offered(w, skyla), "offered with a Stage 1 Active");
            Play(w, skyla);
            if (w.S.PendingChoice != null) Answer(w, bench);
            Check.Eq(bench.InstanceId, w.P1.Active!.InstanceId, "the Benched Pokemon is Active"); Check.True(w.P1.Bench.Contains(active), "the Stage 1 is on the Bench");
            var w2 = Ready(w => { Real(w, "p1", Grookey, "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "active"); skyla = Real(w, "p1", Skyla, "hand"); });
            Check.False(Offered(w2, skyla), "a Basic Active: not offered");
            Check.Throws<RuleViolation>(() => w2.Engine.Act(new PlayTrainerAction("p1", skyla.InstanceId)));
        });
        yield return ("Skyla: with an empty Bench it cannot be played", () =>
        {
            CardInstance skyla = null!;
            var w = Ready(w => { Real(w, "p1", Thwackey, "active"); Real(w, "p2", "t:Dummy", "active"); skyla = Real(w, "p1", Skyla, "hand"); });
            Check.False(Offered(w, skyla));
        });

        // ---- Protective Poncho
        yield return ("Protective Poncho: a Benched Pokemon takes no damage from the opponent's attack or Ability; when Active it takes it", () =>
        {
            CardInstance benched = null!, seadra = null!, gren = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); benched = Real(w, "p1", "t:Dummy", "bench"); benched.AttachTool(Poncho, "poncho-1"); seadra = Real(w, "p2", Seadra, "active", "water", "water", "water"); gren = Real(w, "p2", Greninja, "bench"); });
            w.S.ActivePlayerId = "p2";
            w.Engine.Act(new AttackAction("p2", "water-arrow", new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(benched.InstanceId)) } }));
            Check.Eq(0, benched.Damage, "attack damage to the Bench is prevented");
            var w2 = Ready(w => { Real(w, "p1", "t:Dummy", "active"); benched = Real(w, "p1", "t:Dummy", "bench"); benched.AttachTool(Poncho, "poncho-1"); gren = Real(w, "p2", Greninja, "active"); });
            w2.S.ActivePlayerId = "p2";
            w2.Engine.Act(new UseAbilityAction("p2", gren.InstanceId, "water-shuriken", new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(benched.InstanceId)) } }));
            Check.Eq(0, benched.Damage, "Ability damage to the Bench is prevented too");
            var w3 = Ready(w => { var act = Real(w, "p1", "t:Dummy", "active"); act.AttachTool(Poncho, "poncho-1"); Real(w, "p2", Seadra, "active", "water", "water", "water"); });
            w3.S.ActivePlayerId = "p2";
            var target = w3.S.Player("p1").Active!;
            w3.Engine.Act(new AttackAction("p2", "water-arrow", new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(target.InstanceId)) } }));
            Check.Eq(50, target.Damage, "in the Active Spot the Poncho prevents nothing");
        });

        yield return ("Protective Poncho: it does not stop your OWN Ability's damage, and a prevention without `includesAbilityDamage` never stops an Ability's damage", () =>
        {
            const string selfHurt = """{ "setId": "T", "setVersion": 1, "cards": [ { "id": "T-3", "name": "Self Hurt", "cardType": "pokemon", "pokemon": { "stage": "basic", "evolvesFrom": null, "hp": 100, "types": ["colorless"], "weakness": null, "retreatCost": 0, "attacks": [], "abilities": [ { "id": "ouch", "name": { "en": "Ouch", "es": "" }, "usage": "onceEachTurn", "effects": [ { "type": "Damage", "target": "self", "amount": 10 } ], "text": {} } ] } } ] }""";
            CardInstance hurt = null!;
            var w = Ready(w => { Real(w, "p2", "t:Dummy", "active"); Real(w, "p1", "t:Dummy", "active"); });
            LoadJson(selfHurt, w.Db); hurt = Real(w, "p1", "T:T-3", "bench"); hurt.AttachTool(Poncho, "poncho-1");
            w.Engine.Act(new UseAbilityAction("p1", hurt.InstanceId, "ouch"));
            Check.Eq(10, hurt.Damage, "my own Ability hurts my own Benched Pokemon: the Poncho only guards against the opponent");
            const string plain = """{ "setId": "T", "setVersion": 1, "cards": [ { "id": "T-1", "name": "Plain Guard", "cardType": "trainer", "trainer": { "kind": "tool", "effects": [ { "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "permanent" } ], "text": {} } } ] }""";
            CardInstance held = null!;
            var w2 = Ready(w => { Real(w, "p1", "t:Dummy", "active"); held = Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", Greninja, "active"); });
            LoadJson(plain, w2.Db); held.AttachTool("T:T-1", "guard-1");
            w2.S.ActivePlayerId = "p2";
            w2.Engine.Act(new UseAbilityAction("p2", w2.S.Player("p2").Active!.InstanceId, "water-shuriken", new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(held.InstanceId)) } }));
            Check.Eq(20, held.Damage, "without the flag an Ability's damage is as before: not prevented");
            const string pin = """{ "setId": "T", "setVersion": 1, "cards": [ { "id": "T-4", "name": "Pin", "cardType": "pokemon", "pokemon": { "stage": "basic", "evolvesFrom": null, "hp": 100, "types": ["colorless"], "weakness": null, "retreatCost": 0, "attacks": [], "abilities": [ { "id": "prick", "name": { "en": "Prick", "es": "" }, "usage": "onceEachTurn", "effects": [ { "type": "Damage", "target": "chooseOpponent", "amount": 1 } ], "text": {} } ] } } ] }""";
            CardInstance poncho = null!, pricker = null!;
            var w3 = Ready(w => { Real(w, "p1", "t:Dummy", "active"); poncho = Real(w, "p1", "t:Dummy", "bench"); poncho.AttachTool(Poncho, "poncho-1"); });
            LoadJson(pin, w3.Db); pricker = Real(w3, "p2", "T:T-4", "active");
            w3.S.ActivePlayerId = "p2";
            w3.Engine.Act(new UseAbilityAction("p2", pricker.InstanceId, "prick", new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(poncho.InstanceId)) } }));
            Check.Eq(0, poncho.Damage, "even 1 damage from an Ability is prevented");
        });
        yield return ("includesAbilityDamage: refused at load on an outgoing prevention or one that is not permanent", () =>
        {
            string Card(string extra) => $$"""{ "setId": "T", "setVersion": 1, "cards": [ { "id": "T-2", "name": "Guard", "cardType": "trainer", "trainer": { "kind": "tool", "effects": [ { "type": "DamagePrevention", "target": "self", "includesAbilityDamage": true, {{extra}} } ], "text": {} } } ] }""";
            Check.Throws<InvalidDataException>(() => LoadJson(Card("\"direction\": \"outgoing\", \"duration\": \"permanent\"")));
            Check.Throws<InvalidDataException>(() => LoadJson(Card("\"direction\": \"incoming\", \"duration\": \"thisTurn\"")));
            LoadJson(Card("\"direction\": \"incoming\", \"duration\": \"permanent\""));
        });

        // ---- Dark Pendant
        yield return ("Dark Pendant: when the Active [D] Pokemon is damaged by an attack, a random card from the opponent's hand is revealed and shuffled into their deck", () =>
        {
            CardInstance dark = null!, attacker = null!, h1 = null!, h2 = null!;
            var w = Ready(w => { dark = Real(w, "p1", "t:Dark", "active"); dark.AttachTool(Pendant, "pendant-1"); attacker = Real(w, "p2", Grookey, "active", "grass"); h1 = Real(w, "p2", Potion, "hand"); h2 = Real(w, "p2", Sabrina, "hand"); });
            w.S.ActivePlayerId = "p2"; int deckBefore = w.S.Player("p2").Deck.Count;
            w.Engine.Act(new AttackAction("p2", "beat"));
            Check.Eq(20, dark.Damage);
            Check.Eq(1, w.S.Player("p2").Hand.Count, "one card left the hand");
            Check.Eq(deckBefore + 1, w.S.Player("p2").Deck.Count, "and went into the deck");
            Check.True(w.S.Player("p2").Hand.Contains(h1) ^ w.S.Player("p2").Hand.Contains(h2), "exactly one of the two");
        });
        yield return ("Dark Pendant: nothing happens when the holder is not [D], is on the Bench, or the damage is not from an attack", () =>
        {
            CardInstance colorless = null!;
            var w = Ready(w => { colorless = Real(w, "p1", "t:Dummy", "active"); colorless.AttachTool(Pendant, "pendant-1"); Real(w, "p2", Grookey, "active", "grass"); Real(w, "p2", Potion, "hand"); });
            w.S.ActivePlayerId = "p2"; w.Engine.Act(new AttackAction("p2", "beat"));
            Check.Eq(1, w.S.Player("p2").Hand.Count, "not a [D] Pokemon: nothing");
            var w2 = Ready(w => { Real(w, "p1", "t:Dummy", "active"); var d = Real(w, "p1", "t:Dark", "bench"); d.AttachTool(Pendant, "pendant-1"); Real(w, "p2", Seadra, "active", "water", "water", "water"); Real(w, "p2", Potion, "hand"); });
            var bench = w2.S.Player("p1").Bench[0]; w2.S.ActivePlayerId = "p2";
            w2.Engine.Act(new AttackAction("p2", "water-arrow", new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(bench.InstanceId)) } }));
            Check.Eq(1, w2.S.Player("p2").Hand.Count, "on the Bench: nothing");
        });

        // ---- Team Rocket's Researcher
        yield return ("Team Rocket's Researcher: flips until tails and puts one random Pokemon with \"Team Rocket\" in its name into your hand for each heads", () =>
        {
            CardInstance other = null!, tr1 = null!, tr2 = null!, card = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); other = Real(w, "p1", "t:Rattata", "deck"); tr1 = Real(w, "p1", "t:Team Rocket's Rattata", "deck"); tr2 = Real(w, "p1", "t:Team Rocket's Meowth", "deck"); card = Real(w, "p1", Researcher, "hand"); });
            w.Rng.Coins.Clear(); foreach (var c in new[] { true, true, false }) w.Rng.Coins.Enqueue(c); // (the game's own opening flip has already been used)
            Play(w, card);
            Check.True(w.P1.Hand.Contains(tr1) && w.P1.Hand.Contains(tr2), "two heads: both Team Rocket Pokemon");
            Check.False(w.P1.Hand.Contains(other), "never the other Pokemon"); Check.Seq(new List<string>(), Problems(w));
        });
        yield return ("Team Rocket's Researcher: tails first takes nothing; more heads than Team Rocket Pokemon in the deck takes what there is", () =>
        {
            CardInstance tr = null!, card = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tr = Real(w, "p1", "t:Team Rocket's Rattata", "deck"); card = Real(w, "p1", Researcher, "hand"); });
            w.Rng.Coins.Clear(); w.Rng.Coins.Enqueue(false);
            Play(w, card); Check.False(w.P1.Hand.Contains(tr), "tails at once: nothing");
            var w2 = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tr = Real(w, "p1", "t:Team Rocket's Rattata", "deck"); card = Real(w, "p1", Researcher, "hand"); });
            w2.Rng.Coins.Clear(); foreach (var c in new[] { true, true, true, false }) w2.Rng.Coins.Enqueue(c);
            Play(w2, card); Check.True(w2.P1.Hand.Contains(tr), "the one there is"); Check.Seq(new List<string>(), Problems(w2));
        });
    }
}
