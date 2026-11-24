using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Chinchou (Luring Glow), Rillaboom (Captivating Rhythm) and Absol (Ominous Claw): "Flip a coin. If heads, <something that asks a player a question>". Each is written flip-first (a branch-less
/// FlipCoins, then a top-level effect gated on `triggered`), so the question is asked after the coin: see coin-flip-schema "Flip first, then act on the result".
/// </summary>
public static class CoinThenChoiceCardTests
{
    private const string Chinchou = "P-A:P-A-095", Grookey = "B1:B1-025", Thwackey = "B1:B1-026", Rillaboom = "B1:B1-027", Absol = "B1:B1-150", Sabrina = "A1:A1-225", Giovanni = "A1:A1-223";

    private static CardDefinition Mon(string name, int hp = 200) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { "colorless" }, Attacks = new(), RetreatCost = 0 },
    };

    private static World Ready(Action<World> setup)
    {
        var w = new World(db => { LoadRealCards(db); db.Add(Mon("Dummy", 1000)); db.Add(Mon("Large", 300)); });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static void Answer(World w, string player, CardInstance chosen, string prefix = "pokemon:") =>
        w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, chosen.InstanceId)));

    public static IEnumerable<(string, Action)> All()
    {
        // ---- Chinchou: "Flip a coin. If heads, switch in 1 of your opponent's Benched Pokemon to the Active Spot."
        yield return ("Chinchou: heads with several Benched Pokemon asks AFTER the flip which one comes up; it becomes the Active, the old Active goes to the Bench", () =>
        {
            CardInstance oldActive = null!, a = null!, b = null!;
            var w = Ready(w => { Real(w, "p1", Chinchou, "active", "lightning"); oldActive = Real(w, "p2", "t:Large", "active"); a = Real(w, "p2", "t:Large", "bench"); b = Real(w, "p2", "t:Large", "bench"); });
            w.Rng.Coins.Enqueue(true); P1Attacks(w, "luring-glow");
            var pc = w.S.PendingChoice!; Check.Eq("p1", pc.PlayerId, "the attacker's player chooses"); Check.Eq(2, pc.Candidates.Count, "the opponent's Benched Pokemon only"); Check.Eq(1, w.Log("CoinsFlipped").Count(), "already flipped");
            Check.Throws<RuleViolation>(() => Answer(w, "p1", oldActive));
            Check.Throws<RuleViolation>(() => Answer(w, "p2", b));
            string saved = w.Engine.Save();
            Answer(w, "p1", b);
            Check.True(w.P2.Active == b, "the chosen Pokemon is the Active Spot"); Check.True(w.P2.Bench.Contains(oldActive) && w.P2.Bench.Contains(a), "the old Active is on the Bench");
            string direct = w.Engine.Save(); w.Engine.Load(saved); Answer(w, "p1", b);
            Check.Eq(direct, w.Engine.Save(), "resuming the choice produces the same game");
        });
        yield return ("Chinchou: heads with ONE Benched Pokemon switches it in without a question; tails switches nothing", () =>
        {
            CardInstance only = null!, active = null!;
            var w = Ready(w => { Real(w, "p1", Chinchou, "active", "lightning"); active = Real(w, "p2", "t:Large", "active"); only = Real(w, "p2", "t:Large", "bench"); });
            w.Rng.Coins.Enqueue(true); P1Attacks(w, "luring-glow");
            Check.Eq(null, w.S.PendingChoice); Check.True(w.P2.Active == only);
            var t = Ready(w => { Real(w, "p1", Chinchou, "active", "lightning"); active = Real(w, "p2", "t:Large", "active"); Real(w, "p2", "t:Large", "bench"); Real(w, "p2", "t:Large", "bench"); });
            t.Rng.Coins.Enqueue(false); P1Attacks(t, "luring-glow");
            Check.Eq(null, t.S.PendingChoice); Check.True(t.P2.Active == active, "tails: nobody moved");
        });
        yield return ("Chinchou: the attack can be used when the opponent has no Benched Pokemon (the coin is flipped, nothing happens)", () =>
        {
            var w = Ready(w => { Real(w, "p1", Chinchou, "active", "lightning"); Real(w, "p2", "t:Large", "active"); });
            w.Rng.Coins.Enqueue(true); P1Attacks(w, "luring-glow");
            Check.Eq(1, w.Log("CoinsFlipped").Count()); Check.Eq(null, w.S.PendingChoice);
        });

        // ---- Rillaboom: "Once during your turn, you may flip a coin. If heads, switch in 1 of your opponent's Benched Pokemon to the Active Spot."
        yield return ("Rillaboom: the ability flips a coin, then on heads asks which Benched Pokemon to switch in", () =>
        {
            CardInstance rb = null!, a = null!, b = null!, oldActive = null!;
            var w = Ready(w => { Real(w, "p1", Grookey, "bench"); Real(w, "p1", Thwackey, "bench"); rb = Real(w, "p1", Rillaboom, "active"); oldActive = Real(w, "p2", "t:Large", "active"); a = Real(w, "p2", "t:Large", "bench"); b = Real(w, "p2", "t:Large", "bench"); });
            w.Rng.Coins.Enqueue(true); w.Engine.Act(new UseAbilityAction("p1", rb.InstanceId, "captivating-rhythm"));
            Check.Eq(2, w.S.PendingChoice!.Candidates.Count); Check.Eq(1, w.Log("CoinsFlipped").Count());
            Check.Eq("p1", w.S.PendingChoice.PlayerId);
            Check.Throws<RuleViolation>(() => Answer(w, "p1", rb));
            string saved = w.Engine.Save();
            Answer(w, "p1", a); Check.True(w.P2.Active == a); Check.True(w.P2.Bench.Contains(oldActive));
            string direct = w.Engine.Save(); w.Engine.Load(saved); Answer(w, "p1", a);
            Check.Eq(direct, w.Engine.Save(), "the saved ability resumes without flipping again");
        });
        yield return ("Rillaboom: once per turn, even when the coin is tails; tails switches nothing", () =>
        {
            CardInstance rb = null!, active = null!;
            var w = Ready(w => { rb = Real(w, "p1", Rillaboom, "active"); active = Real(w, "p2", "t:Large", "active"); Real(w, "p2", "t:Large", "bench"); Real(w, "p2", "t:Large", "bench"); });
            w.Rng.Coins.Enqueue(false); w.Engine.Act(new UseAbilityAction("p1", rb.InstanceId, "captivating-rhythm"));
            Check.Eq(null, w.S.PendingChoice); Check.True(w.P2.Active == active, "tails");
            w.Rng.Coins.Enqueue(true); Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", rb.InstanceId, "captivating-rhythm")));
        });
        yield return ("Rillaboom: the ability can be used with no opposing Bench (a coin is flipped, nothing else happens)", () =>
        {
            CardInstance rb = null!;
            var w = Ready(w => { rb = Real(w, "p1", Rillaboom, "active"); Real(w, "p2", "t:Large", "active"); });
            w.Rng.Coins.Enqueue(true); w.Engine.Act(new UseAbilityAction("p1", rb.InstanceId, "captivating-rhythm"));
            Check.Eq(1, w.Log("CoinsFlipped").Count()); Check.Eq(null, w.S.PendingChoice);
        });

        // ---- Absol: "50 damage. Flip a coin. If heads, your opponent reveals their hand. Choose a Supporter card you find there and discard it."
        yield return ("Absol: heads reveals the opponent's hand to both players, then you choose a Supporter in it and it is discarded; 50 damage is dealt either way", () =>
        {
            CardInstance sab = null!, gio = null!, plain = null!, foe = null!;
            var w = Ready(w => { Real(w, "p1", Absol, "active", "darkness", "darkness"); foe = Real(w, "p2", "t:Large", "active"); sab = Real(w, "p2", Sabrina, "hand"); gio = Real(w, "p2", Giovanni, "hand"); plain = Real(w, "p2", "t:Large", "hand"); });
            w.Rng.Coins.Enqueue(true); P1Attacks(w, "ominous-claw");
            Check.Eq(50, foe.Damage, "the damage"); Check.Eq(1, w.Log("CardsRevealed").Count(), "the opponent's hand was revealed to both players");
            var pc = w.S.PendingChoice!; Check.Eq("p1", pc.PlayerId); Check.Seq(new[] { sab.InstanceId, gio.InstanceId }.Select(x => "card:" + x).OrderBy(x => x), pc.Candidates.Select(c => c.Id).OrderBy(x => x), "Supporters only, not the Pokemon in the hand");
            Check.Throws<RuleViolation>(() => Answer(w, "p1", plain));
            Check.Throws<RuleViolation>(() => Answer(w, "p2", gio));
            string saved = w.Engine.Save();
            Answer(w, "p1", gio);
            Check.True(w.P2.Discard.Any(c => c.InstanceId == gio.InstanceId), "the chosen Supporter is in the opponent's discard pile"); Check.True(w.P2.Hand.Contains(sab) && w.P2.Hand.Contains(plain), "the rest of the hand is untouched");
            string direct = w.Engine.Save(); w.Engine.Load(saved); Answer(w, "p1", gio);
            Check.Eq(direct, w.Engine.Save(), "the saved discard resumes without revealing or damaging again");
        });
        yield return ("Absol: tails deals the 50 damage and reveals nothing; heads with no Supporter in the hand reveals it and discards nothing", () =>
        {
            CardInstance foe = null!;
            var t = Ready(w => { Real(w, "p1", Absol, "active", "darkness", "darkness"); foe = Real(w, "p2", "t:Large", "active"); Real(w, "p2", Sabrina, "hand"); });
            t.Rng.Coins.Enqueue(false); P1Attacks(t, "ominous-claw");
            Check.Eq(50, foe.Damage); Check.Eq(0, t.Log("CardsRevealed").Count()); Check.Eq(null, t.S.PendingChoice);
            var n = Ready(w => { Real(w, "p1", Absol, "active", "darkness", "darkness"); Real(w, "p2", "t:Large", "active"); Real(w, "p2", "t:Large", "hand"); });
            n.Rng.Coins.Enqueue(true); P1Attacks(n, "ominous-claw");
            Check.Eq(1, n.Log("CardsRevealed").Count()); Check.Eq(null, n.S.PendingChoice); Check.Eq(0, n.P2.Discard.Count);
        });
    }
}
