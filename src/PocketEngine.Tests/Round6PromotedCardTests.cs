using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The last fifteen Review-Needed prints, reviewed on 2026-12-08: Irida, Silver, Skyla, Protective Poncho, Dark Pendant, Team Rocket's Researcher and Team Rocket's Thieving Machine.
/// Every print plays its OWN key here (the reprints included), played from the hand the way a player would; <see cref="SixNamesCardTests"/> and <see cref="ThievingMachineTests"/> cover the rest.
/// </summary>
public static class Round6PromotedCardTests
{
    public static readonly (string Key, string Name, bool Trainer)[] Cards =
    {
        ("A2A:A2A-072", "Irida", true),
        ("A4:A4-154", "Dark Pendant", true),
        ("A4:A4-158", "Silver", true),
        ("A4B:A4B-330", "Irida", true),
        ("A4B:A4B-331", "Irida", true),
        ("A4B:A4B-336", "Silver", true),
        ("A4B:A4B-337", "Silver", true),
        ("B2:B2-147", "Protective Poncho", true),
        ("B4:B4-152", "Skyla", true),
        ("B4A:B4A-067", "Team Rocket's Thieving Machine", true),
        ("B4A:B4A-069", "Team Rocket's Researcher", true),
        ("B4B:B4B-209", "Protective Poncho", true),
        ("B4B:B4B-221", "Skyla", true),
        ("B4B:B4B-375", "Protective Poncho", true),
        ("B4B:B4B-387", "Skyla", true),
    };

    internal static readonly string[] Iridas = { "A2A:A2A-072", "A4B:A4B-330", "A4B:A4B-331" };
    internal static readonly string[] Silvers = { "A4:A4-158", "A4B:A4B-336", "A4B:A4B-337" };
    internal static readonly string[] Skylas = { "B4:B4-152", "B4B:B4B-221", "B4B:B4B-387" };
    internal static readonly string[] Ponchos = { "B2:B2-147", "B4B:B4B-209", "B4B:B4B-375" };
    private const string Pendant = "A4:A4-154", Researcher = "B4A:B4A-069", Machine = "B4A:B4A-067";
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
            db.Add(Mon("Dummy")); db.Add(Mon("Dark", "darkness")); db.Add(Mon("Frail Dark", "darkness", 10)); db.Add(Mon("Team Rocket's Rattata")); db.Add(Mon("Rattata"));
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static bool Offered(World w, CardInstance card) => w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);
    private static void Answer(World w, string player, CardInstance chosen) => w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, chosen.InstanceId)));
    private static List<string> Problems(World w) => GameInvariants.Check(w.S, w.Db, World.LoadRuleset());
    private static ChoiceData Target(CardInstance c) => new() { Selected = new[] { new Candidate(CandidateIds.Pokemon(c.InstanceId)) } };

    /// <summary>`tool` played from p1's hand onto `holder`, as a player would.</summary>
    private static CardInstance PlayTool(World w, string tool, CardInstance holder)
    {
        var card = Real(w, "p1", tool, "hand"); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId, Pick(holder)));
        Check.True(holder.AttachedTools.Any(t => t.InstanceId == card.InstanceId), $"{tool} is attached to the chosen Pokemon");
        return card;
    }

    public static void RegisterAll()
    {
        Test("promoted Round 6 cards: every reviewed print is released under its printed name", () =>
        {
            foreach (var (key, name, _) in Cards)
                Assert.Equal(name, TestData.Released.Get(key).Name, key);
        });

        foreach (var key in Iridas) { var irida = key; Test($"{irida} Irida: played from the hand, heals 40 from each of your Pokemon with any [W] Energy (Active and Bench), and from no other", () =>
        {
            CardInstance a = null!, b = null!, c = null!, foe = null!, card = null!;
            var w = Ready(w => { a = Real(w, "p1", "t:Dummy", "active", "water"); b = Real(w, "p1", "t:Dummy", "bench", "fire", "water"); c = Real(w, "p1", "t:Dummy", "bench", "fire"); foe = Real(w, "p2", "t:Dummy", "active", "water"); card = Real(w, "p1", irida, "hand"); });
            a.Damage = 60; b.Damage = 30; c.Damage = 60; foe.Damage = 60; w.Engine.RebaselineInvariants();
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.Equal(20, a.Damage, "the Active with [W] is healed 40");
            Assert.Equal(0, b.Damage, "the Benched one with [W] among other Energy is healed, never below 0");
            Assert.Equal(60, c.Damage, "no [W] Energy: untouched");
            Assert.Equal(60, foe.Damage, "the opponent's Pokemon is never healed, even with [W]");
            Assert.Equal(null, w.S.PendingChoice, "nothing to choose");
            Assert.True(w.P1.Discard.Any(x => x.InstanceId == card.InstanceId), "the Supporter is discarded");
        }); }

        foreach (var key in Silvers) { var silver = key; Test($"{silver} Silver: the opponent's hand is revealed to both players, the Silver player chooses one Supporter there and it is shuffled into their deck; invalid answers and save/resume", () =>
        {
            CardInstance card = null!, sup1 = null!, sup2 = null!, item = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", silver, "hand"); sup1 = Real(w, "p2", Sabrina, "hand"); sup2 = Real(w, "p2", Iridas[0], "hand"); item = Real(w, "p2", Potion, "hand"); });
            int deck = w.P2.Deck.Count;
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            var pc = w.S.PendingChoice!;
            Assert.Equal("p1", pc.PlayerId, "the Silver player chooses");
            Assert.Equal(2, pc.Candidates.Count, "only the two Supporters are offered, never the Item");
            Assert.True(w.Log("CardsRevealed").Any(e => e.Data is Events.CardsRevealed r && r.PlayerId == "p2" && r.Count == 3), "their whole hand is shown to everyone");
            Check.Throws<RuleViolation>(() => Answer(w, "p1", item));
            Check.Throws<RuleViolation>(() => Answer(w, "p2", sup1));
            Assert.Equal(pc.ContextId, w.S.PendingChoice!.ContextId, "invalid answers keep the question");
            string saved = w.Engine.Save();
            Answer(w, "p1", sup2);
            Assert.True(w.P2.Deck.Contains(sup2) && !w.P2.Hand.Contains(sup2), "the chosen Supporter went into their deck");
            Assert.True(w.P2.Hand.Contains(sup1) && w.P2.Hand.Contains(item), "the other cards stay in their hand");
            Assert.Equal(deck + 1, w.P2.Deck.Count, "one card into their deck");
            Assert.True(w.P1.Discard.Any(x => x.InstanceId == card.InstanceId), "the Supporter is discarded");
            string direct = w.Engine.Save(); w.Engine.Load(saved); Answer(w, "p1", sup2);
            Assert.Equal(direct, w.Engine.Save(), "resuming the saved choice gives the same game");
            Assert.Equal(0, Problems(w).Count, "invariants hold");
        }); }

        foreach (var key in Silvers) { var silver = key; Test($"{silver} Silver: with no Supporter in their hand it is still played, reveals the hand and moves nothing", () =>
        {
            CardInstance card = null!, item = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", silver, "hand"); item = Real(w, "p2", Potion, "hand"); });
            Assert.True(Offered(w, card), "playable without a Supporter to find");
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.Equal(null, w.S.PendingChoice, "nothing to choose"); Assert.True(w.P2.Hand.Contains(item), "the Item stays");
            Assert.True(w.Log("CardsRevealed").Any(), "the hand was still revealed");
        }); }

        foreach (var key in Skylas) { var skyla = key; Test($"{skyla} Skyla: a Stage 1 Active switches with the Benched Pokemon its player chooses; invalid answers and save/resume", () =>
        {
            CardInstance active = null!, b1 = null!, b2 = null!, card = null!;
            var w = Ready(w => { active = Real(w, "p1", Thwackey, "active"); b1 = Real(w, "p1", "t:Dummy", "bench"); b2 = Real(w, "p1", "t:Dark", "bench"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", skyla, "hand"); });
            Assert.True(Offered(w, card), "offered with a Stage 1 Active and a Bench");
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            var pc = w.S.PendingChoice!;
            Assert.Equal("p1", pc.PlayerId, "the Skyla player chooses");
            Assert.Equal(2, pc.Candidates.Count, "the two Benched Pokemon");
            Check.Throws<RuleViolation>(() => Answer(w, "p1", active));
            Check.Throws<RuleViolation>(() => Answer(w, "p2", b2));
            string saved = w.Engine.Save();
            Answer(w, "p1", b2);
            Assert.Equal(b2.InstanceId, w.P1.Active!.InstanceId, "the chosen Benched Pokemon is Active");
            Assert.True(w.P1.Bench.Contains(active) && w.P1.Bench.Contains(b1), "the Stage 1 went to the Bench; the other stays");
            string direct = w.Engine.Save(); w.Engine.Load(saved); Answer(w, "p1", b2);
            Assert.Equal(direct, w.Engine.Save(), "resuming the saved choice gives the same game");
        }); }

        foreach (var key in Skylas) { var skyla = key; Test($"{skyla} Skyla: not playable with a Basic Active or with an empty Bench, and it stays in the hand", () =>
        {
            CardInstance card = null!;
            var w = Ready(w => { Real(w, "p1", Grookey, "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", skyla, "hand"); });
            Assert.False(Offered(w, card), "a Basic Active: not offered");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId)));
            Assert.True(w.P1.Hand.Contains(card), "a refused Supporter stays in the hand");
            var w2 = Ready(w => { Real(w, "p1", Thwackey, "active"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", skyla, "hand"); });
            Assert.False(Offered(w2, card), "an empty Bench: not offered");
        }); }

        foreach (var key in Ponchos) { var poncho = key; Test($"{poncho} Protective Poncho: played onto a Benched Pokemon, it prevents the opponent's attack and Ability damage there, and nothing once that Pokemon is Active", () =>
        {
            CardInstance benched = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); benched = Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", Seadra, "active", "water", "water", "water"); });
            PlayTool(w, poncho, benched);
            w.S.ActivePlayerId = "p2";
            w.Engine.Act(new AttackAction("p2", "water-arrow", Target(benched)));
            Assert.Equal(0, benched.Damage, "the opponent's attack does nothing to it on the Bench");

            CardInstance gren = null!;
            var w2 = Ready(w => { Real(w, "p1", "t:Dummy", "active"); benched = Real(w, "p1", "t:Dummy", "bench"); gren = Real(w, "p2", Greninja, "active"); });
            PlayTool(w2, poncho, benched);
            w2.S.ActivePlayerId = "p2";
            w2.Engine.Act(new UseAbilityAction("p2", gren.InstanceId, "water-shuriken", Target(benched)));
            Assert.Equal(0, benched.Damage, "the opponent's Ability does nothing to it on the Bench");

            CardInstance active = null!;
            var w3 = Ready(w => { active = Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", Seadra, "active", "water", "water", "water"); });
            PlayTool(w3, poncho, active);
            w3.S.ActivePlayerId = "p2";
            w3.Engine.Act(new AttackAction("p2", "water-arrow", Target(active)));
            Assert.Equal(50, active.Damage, "in the Active Spot the Poncho prevents nothing");
        }); }

        Test($"{Pendant} Dark Pendant: played onto an Active [D] Pokemon, an opposing attack's damage makes the opponent reveal one random hand card to both players and shuffle it into their deck", () =>
        {
            CardInstance dark = null!, h1 = null!, h2 = null!;
            var w = Ready(w => { dark = Real(w, "p1", "t:Dark", "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", Grookey, "active", "grass"); h1 = Real(w, "p2", Potion, "hand"); h2 = Real(w, "p2", Sabrina, "hand"); });
            PlayTool(w, Pendant, dark);
            w.S.ActivePlayerId = "p2"; int deck = w.P2.Deck.Count;
            w.Engine.Act(new AttackAction("p2", "beat"));
            Assert.Equal(20, dark.Damage, "the attack's damage lands");
            Assert.Equal(1, w.P2.Hand.Count, "one card left their hand");
            Assert.Equal(deck + 1, w.P2.Deck.Count, "into their deck");
            Assert.True(w.P2.Hand.Contains(h1) ^ w.P2.Hand.Contains(h2), "exactly one of the two");
            Assert.True(w.Log("CardsShuffledIntoDeck").Any(e => e.Data is Events.CardsShuffledIntoDeck s && s.PlayerId == "p2" && s.Count == 1 && s.Audience == null), "the card is shown to everyone");
            Assert.Equal(0, Problems(w).Count, "invariants hold");
        });

        Test($"{Pendant} Dark Pendant: no effect on a Benched [D] holder, a non-[D] holder, damage from an Ability, or an empty opposing hand", () =>
        {
            CardInstance holder = null!, gren = null!;
            var bench = Ready(w => { Real(w, "p1", "t:Dummy", "active"); holder = Real(w, "p1", "t:Dark", "bench"); Real(w, "p2", Seadra, "active", "water", "water", "water"); Real(w, "p2", Potion, "hand"); });
            PlayTool(bench, Pendant, holder); bench.S.ActivePlayerId = "p2";
            bench.Engine.Act(new AttackAction("p2", "water-arrow", Target(holder)));
            Assert.Equal(50, holder.Damage, "the Benched holder was damaged"); Assert.Equal(1, bench.P2.Hand.Count, "on the Bench: nothing");

            var plain = Ready(w => { holder = Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", Grookey, "active", "grass"); Real(w, "p2", Potion, "hand"); });
            PlayTool(plain, Pendant, holder); plain.S.ActivePlayerId = "p2";
            plain.Engine.Act(new AttackAction("p2", "beat"));
            Assert.Equal(20, holder.Damage, "damaged"); Assert.Equal(1, plain.P2.Hand.Count, "not a [D] Pokemon: nothing");

            var ability = Ready(w => { holder = Real(w, "p1", "t:Dark", "active"); gren = Real(w, "p2", Greninja, "active"); Real(w, "p2", Potion, "hand"); });
            PlayTool(ability, Pendant, holder); ability.S.ActivePlayerId = "p2";
            ability.Engine.Act(new UseAbilityAction("p2", gren.InstanceId, "water-shuriken", Target(holder)));
            Assert.Equal(20, holder.Damage, "damaged by an Ability"); Assert.Equal(1, ability.P2.Hand.Count, "an Ability is not an attack: nothing");

            var empty = Ready(w => { holder = Real(w, "p1", "t:Dark", "active"); Real(w, "p2", Grookey, "active", "grass"); });
            PlayTool(empty, Pendant, holder); empty.S.ActivePlayerId = "p2"; int deck = empty.P2.Deck.Count;
            empty.Engine.Act(new AttackAction("p2", "beat"));
            Assert.Equal(20, holder.Damage, "damaged"); Assert.Equal(deck, empty.P2.Deck.Count, "nothing to shuffle in"); Assert.Equal(0, Problems(empty).Count, "invariants hold");
        });

        Test($"{Pendant} Dark Pendant: a [D] Active Knocked Out by the attack still triggers it (the damage was done before the Knock Out, as with Rocky Helmet)", () =>
        {
            CardInstance frail = null!;
            var w = Ready(w => { frail = Real(w, "p1", "t:Frail Dark", "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", Grookey, "active", "grass"); Real(w, "p2", Potion, "hand"); });
            PlayTool(w, Pendant, frail); w.S.ActivePlayerId = "p2";
            w.Engine.Act(new AttackAction("p2", "beat"));
            Assert.True(w.P1.Discard.Any(c => c.InstanceId == frail.InstanceId), "Knocked Out");
            Assert.Equal(0, w.P2.Hand.Count, "the opponent's card was still shuffled away");
        });

        Test($"{Researcher} Team Rocket's Researcher: takes only Pokemon with \"Team Rocket\" in the name, never a Team Rocket Trainer or another Pokemon", () =>
        {
            CardInstance tr = null!, other = null!, machine = null!, card = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tr = Real(w, "p1", "t:Team Rocket's Rattata", "deck"); other = Real(w, "p1", "t:Rattata", "deck"); machine = Real(w, "p1", Machine, "deck"); card = Real(w, "p1", Researcher, "hand"); });
            w.Rng.Coins.Clear(); foreach (var c in new[] { true, true, true, false }) w.Rng.Coins.Enqueue(c);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.True(w.P1.Hand.Contains(tr), "the Team Rocket Pokemon");
            Assert.False(w.P1.Hand.Contains(other) || w.P1.Hand.Contains(machine), "neither the plain Pokemon nor the Team Rocket Item");
            Assert.Equal(1, w.P1.Hand.Count, "three heads, but only one card qualifies");
            Assert.Equal(0, Problems(w).Count, "invariants hold");
        });
    }
}
