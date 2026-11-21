using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4: the four Supporters that carry a `playCondition` ("You can use this card only if ..."): Lana (A3-152), Juggler (B2-151), Piers (B2-152) and Psychic (B4-150),
/// each played as its real file. For every card: not offered while the condition fails (and the reason is the card text), offered once it holds, and the effect does what the text says.
/// Also the `energyTypesInPlay` measure Juggler needs (the distinct types of Energy over the side's Active and Bench - NOT `distinctTypes`, which counts Pokemon types).
/// </summary>
public static class TrainerPlayConditionCardsTests
{
    private static World Table(params CardDefinition[] extra) => NewWorld(db =>
    {
        db.Add(World.Mon("Dummy", "colorless", 2000));
        db.Add(World.Mon("Araquanid", "water", 100)); db.Add(World.Mon("Galarian Obstagoon", "darkness", 100));
        foreach (var d in extra) db.Add(d);
    });

    private static CardDefinition WithAttack(string name, string attackName)
    {
        var attack = new AttackDefinition { Id = attackName.ToLowerInvariant(), Name = LocalizedText.FromPlainString(attackName), Cost = new(), Damage = 30 };
        return World.Mon(name, "psychic", 100, new() { attack });
    }

    private static CardInstance Hand(World w, string key)
    {
        var card = Real(w, "p1", key, "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return card;
    }

    private static bool Offered(World w, CardInstance card) => w.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);

    /// <summary>Plays the card; if it asks for a choice, picks the first `pick` candidates (null: the one named). Returns the number of candidates offered, or -1 if it asked nothing.</summary>
    private static int Play(World w, CardInstance card, CardInstance? pick = null)
    {
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        var pending = w.S.PendingChoice;
        if (pending == null) return -1;
        int offered = pending.Candidates!.Count;
        var chosen = pick != null ? new[] { new Candidate(CandidateIds.Pokemon(pick.InstanceId)) } : new[] { new Candidate(pending.Candidates!.First().Id) };
        w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(pending.ContextId, chosen)));
        for (int i = 0; i < 5 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
        return offered;
    }

    private static void Unplayable(World w, CardInstance card, string sentence)
    {
        Check.True(!Offered(w, card), "not offered while the condition fails");
        var why = w.Engine.WhyNotPlayable("p1", card.InstanceId);
        Check.True(why != null && why.Contains(sentence), "the reason quotes the card: " + why);
        Check.True(!w.Engine.TryPerformAction(new PlayTrainerAction("p1", card.InstanceId), out _, out var refusal) && refusal!.Code == "PLAY_CONDITION", "a forced play is refused with PLAY_CONDITION");
        Check.Eq(1, w.P1.Hand.Count(c => c.InstanceId == card.InstanceId), "and the card stays in the hand");
    }

    private static bool CardDatabaseTrainerHasPlayCondition(string key) { var db = new CardDatabase(); LoadRealCards(db); return db.Get(key).Trainer?.PlayCondition?.Count > 0; }

    public static IEnumerable<(string, Action)> All()
    {
        // Quick-Grow Extract (B1a-067) moved here from an effect-level condition on 2026-11-16: "You can't use this card during your first turn" now hides the card instead of offering a play that does nothing.
        yield return ("Quick-Grow Extract: not offered on the player's first turn (a play condition), offered from their second; the old no-op play is gone", () =>
        {
            Func<int, bool> offered = turnsTaken =>
            {
                var w = Table();
                Real(w, "p1", "C1:C1-014", "active"); Real(w, "p1", "C1:C1-015", "deck"); // Cutiefly, and Ribombee to evolve it into
                var card = Hand(w, "B1a:B1a-067"); w.P1.TurnsTaken = turnsTaken;
                return Offered(w, card);
            };
            Check.False(offered(0), "first turn (nothing taken yet)"); Check.False(offered(1), "turnsTaken 1 is still the first turn");
            Check.True(offered(2), "the second turn");
            Check.True(CardDatabaseTrainerHasPlayCondition("B1a:B1a-067"), "the condition is on the card's playCondition, not on its effect");
        });

        yield return ("Lana: needs Araquanid in play (Active or Bench); then the chosen opposing Benched Pokemon is switched in to the Active Spot", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); var foeActive = Real(w, "p2", "t:Dummy", "active");
            var b1 = Real(w, "p2", "t:Dummy", "bench"); var b2 = Real(w, "p2", "t:Dummy", "bench");
            var lana = Hand(w, "A3:A3-152");
            Unplayable(w, lana, "only if you have Araquanid in play");
            Real(w, "p2", "t:Araquanid", "bench"); // THEIR Araquanid does not count: the card says "you have"
            w.Engine.RebaselineInvariants();
            Check.True(!Offered(w, lana), "an opposing Araquanid does not count");
            Real(w, "p1", "t:Araquanid", "bench"); w.Engine.RebaselineInvariants();
            Check.True(Offered(w, lana), "my Araquanid on the Bench: offered");
            int offered = Play(w, lana, pick: b2);
            Check.Eq(3, offered, "the three opposing Benched Pokemon are the choices (not the Active)");
            Check.True(ReferenceEquals(w.P2.Active, b2), "the chosen Pokemon is now Active");
            Check.True(w.P2.Bench.Contains(foeActive) && !w.P2.Bench.Contains(b2) && w.P2.Bench.Contains(b1), "the old Active went to the Bench");
            Check.True(w.P1.Discard.Any(c => c.InstanceId == lana.InstanceId), "Lana is discarded");
        });

        yield return ("Piers: needs Galarian Obstagoon in play; discards 2 random Energy from the opposing Active Pokemon (all of them if it has fewer)", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); var foe = Real(w, "p2", "t:Dummy", "active", "fire", "water", "grass");
            var bench = Real(w, "p2", "t:Dummy", "bench", "fire", "fire");
            var piers = Hand(w, "B2:B2-152");
            Unplayable(w, piers, "only if you have Galarian Obstagoon in play");
            Real(w, "p1", "t:Galarian Obstagoon", "bench"); w.Engine.RebaselineInvariants();
            Check.True(Offered(w, piers), "offered with Galarian Obstagoon in play");
            Play(w, piers);
            Check.Eq(1, foe.AttachedEnergy.Count, "2 of 3 Energy discarded from the Active");
            Check.Eq(2, bench.AttachedEnergy.Count, "the opposing Bench is untouched");
            var w2 = Table();
            Real(w2, "p1", "t:Dummy", "active"); Real(w2, "p1", "t:Galarian Obstagoon", "bench"); var foe2 = Real(w2, "p2", "t:Dummy", "active", "fire");
            var piers2 = Hand(w2, "B2:B2-152"); Play(w2, piers2);
            Check.Eq(0, foe2.AttachedEnergy.Count, "with only 1 Energy, that 1 is discarded");
        });

        yield return ("Juggler: needs 3 different TYPES OF ENERGY over the Active and Bench (not Pokemon types, not 3 Energy); then every Benched Pokemon's Energy moves to the Active", () =>
        {
            var w = Table();
            var act = Real(w, "p1", "t:Dummy", "active", "fire"); var b1 = Real(w, "p1", "t:Dummy", "bench", "water", "water"); var b2 = Real(w, "p1", "t:Dummy", "bench", "fire");
            Real(w, "p2", "t:Dummy", "active", "grass", "lightning", "psychic"); // the opponent's types do not count
            var juggler = Hand(w, "B2:B2-151");
            Unplayable(w, juggler, "3 or more different types of Energy");
            b2.AttachedEnergy.Add("grass"); w.Engine.RebaselineInvariants();
            Check.True(Offered(w, juggler), "fire + water + grass over the board: offered");
            Play(w, juggler);
            Check.Eq(0, b1.AttachedEnergy.Count + b2.AttachedEnergy.Count, "the Bench holds no Energy");
            Check.Eq(5, act.AttachedEnergy.Count, "all 5 Energy are on the Active");
            Check.Eq(2, act.AttachedEnergy.Count(e => e == "water"), "types are kept");
        });

        yield return ("energyTypesInPlay: counts distinct Energy types on Active + Bench, one side only; 3 Energy of one type is 1", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active", "fire", "fire", "fire"); Real(w, "p1", "t:Dummy", "bench", "fire");
            Real(w, "p2", "t:Dummy", "active", "water", "grass");
            var juggler = Hand(w, "B2:B2-151");
            Check.True(!Offered(w, juggler), "one type over four Energy: not offered");
            Real(w, "p1", "t:Dummy", "bench", "water"); w.Engine.RebaselineInvariants();
            Check.True(!Offered(w, juggler), "two types: not offered");
        });

        yield return ("Psychic: needs the Active Pokemon to have an attack NAMED Psychic; then 1 random Energy of the chosen opposing Benched Pokemon moves to the opposing Active", () =>
        {
            var w = Table(WithAttack("Seer", "Psychic"), WithAttack("Brute", "Tackle"));
            Real(w, "p1", "t:Brute", "active"); var foe = Real(w, "p2", "t:Dummy", "active", "fire");
            var src = Real(w, "p2", "t:Dummy", "bench", "water", "water"); var other = Real(w, "p2", "t:Dummy", "bench", "grass");
            var psychic = Hand(w, "B4:B4-150");
            Unplayable(w, psychic, "only if your Pokémon in the Active Spot has the Psychic attack");
            var w2 = Table(WithAttack("Seer", "Psychic"));
            Real(w2, "p1", "t:Seer", "active"); var foe2 = Real(w2, "p2", "t:Dummy", "active", "fire");
            var src2 = Real(w2, "p2", "t:Dummy", "bench", "water", "water"); var other2 = Real(w2, "p2", "t:Dummy", "bench", "grass");
            var card2 = Hand(w2, "B4:B4-150");
            Check.True(Offered(w2, card2), "the Active Pokemon has Psychic: offered");
            Play(w2, card2, pick: src2);
            Check.Eq(1, src2.AttachedEnergy.Count, "one Energy left the chosen Benched Pokemon");
            Check.Eq(2, foe2.AttachedEnergy.Count, "and went to the opposing Active");
            Check.Eq("water", foe2.AttachedEnergy.Last(), "the moved Energy is the chosen Pokemon's, not another's");
            Check.Eq(1, other2.AttachedEnergy.Count, "the other Benched Pokemon is untouched");
        });
    }
}
