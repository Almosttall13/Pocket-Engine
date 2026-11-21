using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4: the eight Trainers the Tier A builds unblocked, each played as its REAL file and checked against the printed text:
/// Heavy Helmet, Sitrus Berry, Team Star Grunt, Kiawe, Team Rocket's Boss, Maintenance, Iono (A2B-069) and Nasty Notice.
/// </summary>
public static class TrainerBlockCardsTests
{
    private static CardDefinition Mon(string name, int hp = 100, int retreat = 1, bool ability = false) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition
        {
            Hp = hp, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = retreat, Attacks = new(),
            Abilities = ability ? new() { new AbilityDefinition { Id = "a", Name = LocalizedText.FromPlainString("Ability") } } : new(),
        },
    };

    private static World Table() => NewWorld(db =>
    {
        foreach (var m in new[] { Mon("Dummy"), Mon("Heavy", retreat: 3), Mon("Light", retreat: 2), Mon("Skilled", ability: true), Mon("Plain"), Mon("Alolan Marowak"), Mon("Turtonator"), Mon("Wall", 100) }) db.Add(m);
    });

    private static void Ready(World w, string player = "p1") { w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; }
    private static void Decks(World w, int n) { for (int i = 0; i < n; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); } }
    private static bool Offered(World w, CardInstance card) => w.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);

    /// <summary>Answers every pending choice: the named Pokemon if it is a candidate, else the first MaxCount candidates. Returns how many candidates the FIRST question offered (-1 if none was asked).</summary>
    private static int Settle(World w, CardInstance? prefer = null)
    {
        int first = -1;
        for (int i = 0; i < 6 && w.S.PendingChoice is { } p; i++)
        {
            if (first < 0) first = p.Candidates!.Count;
            var cands = p.Candidates!;
            var chosen = prefer != null && cands.Any(c => c.Id == Targeting.CandidateIds.Pokemon(prefer.InstanceId))
                ? cands.Where(c => c.Id == Targeting.CandidateIds.Pokemon(prefer.InstanceId)).ToList()
                : cands.Take(Math.Max(1, p.MaxCount)).ToList();
            w.Engine.Act(new SubmitChoiceAction(p.PlayerId, ChoiceResponse.ForSelected(p.ContextId, chosen.Select(c => new Candidate(c.Id)).ToArray())));
        }
        return first;
    }

    private static int Play(World w, CardInstance card, CardInstance? prefer = null)
    {
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        return Settle(w, prefer);
    }

    private static int Hit(string holderName)
    {
        var w = Table();
        var holder = Real(w, "p1", "t:" + holderName, "active");
        holder.AttachTool("B1:B1-219", "hh-1");
        Real(w, "p2", "t:Striker", "active");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p2", "hit"));
        return holder.Damage;
    }

    private static CardInstance Berry(World w, int damage)
    {
        var mon = Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
        Decks(w, 3);
        mon.Damage = damage; mon.AttachTool("B1:B1-218", "berry-1");
        Ready(w);
        w.Engine.Act(new EndTurnAction("p1"));
        return mon;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Heavy Helmet: -20 from attacks only while the holder's Retreat Cost is 3 or more", () =>
        {
            Check.Eq(30, Hit("Heavy"), "Retreat Cost 3: 50 - 20");
            Check.Eq(50, Hit("Light"), "Retreat Cost 2: the full 50");
        });

        yield return ("Sitrus Berry: at the end of the turn, at half HP or less it heals 30 and is discarded; above half it stays", () =>
        {
            var w = Table(); var low = Berry(w, 50);
            Check.Eq(20, low.Damage, "50 damage of 100 (exactly half left): healed 30");
            Check.True(low.AttachedTools.Count == 0 && w.P1.Discard.Any(c => c.DefinitionKey == "B1:B1-218"), "and the Berry is in the discard pile");
            var w2 = Table(); var high = Berry(w2, 40);
            Check.Eq(40, high.Damage, "60 HP left: nothing happens");
            Check.True(high.AttachedTools.Count == 1, "the Berry stays attached");
        });

        yield return ("Team Star Grunt: exactly ONE random Energy is discarded, from among the opposing Pokemon that have an Ability", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active");
            var a = Real(w, "p2", "t:Skilled", "active", "fire"); var b = Real(w, "p2", "t:Skilled", "bench", "water", "water"); var plain = Real(w, "p2", "t:Plain", "bench", "grass", "grass");
            var mine = Real(w, "p1", "t:Skilled", "bench", "fire");
            var grunt = Real(w, "p1", "B2A:B2A-088", "hand"); Ready(w);
            Play(w, grunt);
            Check.Eq(2, a.AttachedEnergy.Count + b.AttachedEnergy.Count, "3 Energy on the Ability Pokemon, 1 gone");
            Check.Eq(2, plain.AttachedEnergy.Count, "a Pokemon without an Ability is untouched");
            Check.Eq(1, mine.AttachedEnergy.Count, "and so is my own Pokemon");
        });

        yield return ("Kiawe: attaches 2 Fire Energy to the chosen Marowak/Turtonator, only those are offered, then the turn ends", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); var tur = Real(w, "p1", "t:Turtonator", "bench"); Real(w, "p1", "t:Alolan Marowak", "bench"); Real(w, "p2", "t:Dummy", "active");
            Decks(w, 3);
            var kiawe = Real(w, "p1", "A3:A3-150", "hand"); Ready(w);
            int offered = Play(w, kiawe, prefer: tur);
            Check.Eq(2, offered, "only the Alolan Marowak and the Turtonator");
            Check.Eq(2, tur.AttachedEnergy.Count(e => e == "fire"), "2 Fire Energy on it");
            Check.Eq("p2", w.S.ActivePlayerId, "the turn ended");
            Check.True(w.P1.Discard.Any(c => c.InstanceId == kiawe.InstanceId), "Kiawe is discarded");
        });

        yield return ("Team Rocket's Boss: shows their hand and puts the Basic Pokemon you pick from it onto THEIR Bench (not Items, not the Active)", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            Real(w, "p2", "t:Plain", "hand"); Real(w, "p2", "t:Plain", "hand"); Real(w, "p2", "B2B:B2B-066", "hand");
            var boss = Real(w, "p1", "B4A:B4A-071", "hand"); Ready(w);
            int offered = Play(w, boss);
            Check.Eq(2, offered, "the Item in their hand is not offered");
            Check.Eq(2, w.P2.Bench.Count, "both Basics are on their Bench");
            Check.Eq(0, w.P1.Bench.Count, "my Bench is untouched");
            Check.Eq(1, w.P2.Hand.Count, "the Item stays in their hand");
        });

        yield return ("Team Rocket's Boss: only the chooser sees the offered cards, and the choice respects the remaining Bench space", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            Real(w, "p2", "t:Plain", "bench"); Real(w, "p2", "t:Plain", "bench");
            Real(w, "p2", "t:Plain", "hand"); Real(w, "p2", "t:Plain", "hand");
            var boss = Real(w, "p1", "B4A:B4A-071", "hand"); Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", boss.InstanceId));
            var choice = w.Engine.ViewFor("p1").PendingChoice!;
            Check.Eq(2, choice.CardKeys!.Count);
            Check.Eq(1, choice.MaxCount);
            Check.True(w.Engine.ViewFor("p2").PendingChoice?.CardKeys == null, "the choice details are private to the chooser");
            Settle(w);
            Check.Eq(3, w.P2.Bench.Count);
            Check.Eq(1, w.P2.Hand.Count);
        });

        yield return ("Maintenance: unplayable with fewer than 2 OTHER cards in hand; otherwise shuffles 2 into the deck and draws 1", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); Decks(w, 4);
            var m = Real(w, "p1", "B2B:B2B-066", "hand"); Real(w, "p1", "t:Dummy", "hand"); Ready(w);
            Check.True(!Offered(w, m), "Maintenance + 1 other card: not offered (the card itself is not one of the 2)");
            var w2 = Table();
            Real(w2, "p1", "t:Dummy", "active"); Real(w2, "p2", "t:Dummy", "active"); Decks(w2, 4);
            var m2 = Real(w2, "p1", "B2B:B2B-066", "hand"); Real(w2, "p1", "t:Dummy", "hand"); Real(w2, "p1", "t:Dummy", "hand"); Ready(w2);
            Check.True(Offered(w2, m2), "Maintenance + 2 others: offered");
            int deck = w2.P1.Deck.Count;
            Play(w2, m2);
            Check.Eq(1, w2.P1.Hand.Count, "2 shuffled away, 1 drawn");
            Check.Eq(deck + 1, w2.P1.Deck.Count, "deck: +2 shuffled in, -1 drawn");
        });

        yield return ("Iono: each player shuffles their own hand into the deck and draws as many cards as they shuffled (not the same number for both)", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); Decks(w, 8);
            for (int i = 0; i < 3; i++) Real(w, "p1", "t:Dummy", "hand");
            for (int i = 0; i < 5; i++) Real(w, "p2", "t:Dummy", "hand");
            var iono = Real(w, "p1", "A2B:A2B-069", "hand"); Ready(w);
            int d1 = w.P1.Deck.Count, d2 = w.P2.Deck.Count;
            Play(w, iono);
            Check.Eq(3, w.P1.Hand.Count, "I shuffled 3 and drew 3 (Iono herself is not counted)");
            Check.Eq(5, w.P2.Hand.Count, "they shuffled 5 and drew 5");
            Check.Eq(d1, w.P1.Deck.Count, "my deck size is unchanged"); Check.Eq(d2, w.P2.Deck.Count, "so is theirs");
        });

        yield return ("Nasty Notice: the opponent discards down to 4 cards, choosing which; at 4 or fewer nothing is discarded", () =>
        {
            int Left(int hand)
            {
                var w = Table();
                Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); Decks(w, 2);
                for (int i = 0; i < hand; i++) Real(w, "p2", "t:Dummy", "hand");
                var nn = Real(w, "p1", "B2B:B2B-065", "hand"); Ready(w);
                Play(w, nn);
                return w.P2.Hand.Count;
            }
            Check.Eq(4, Left(7), "7 cards: discard 3");
            Check.Eq(4, Left(4), "4 cards: nothing");
            Check.Eq(2, Left(2), "2 cards: nothing, never negative");
        });
    }
}
