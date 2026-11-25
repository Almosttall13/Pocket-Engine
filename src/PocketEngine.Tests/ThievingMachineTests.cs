using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Team Rocket's Thieving Machine (B4A-067): a random Item (not another Thieving Machine) from the opponent's discard pile into your hand, and the card changes owner (design: thieving-machine-design.md).</summary>
public static class ThievingMachineTests
{
    private const string Machine = "B4A:B4A-067", Potion = "P-A:P-A-001", Ball = "P-A:P-A-005", Cape = "A2:A2-147", Sabrina = "A1:A1-225";

    private static CardDefinition Mon(string name, int hp = 200) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { "colorless" }, Attacks = new(), RetreatCost = 0 },
    };

    private static World Ready(Action<World> setup)
    {
        var w = new World(db => { LoadRealCards(db); db.Add(Mon("Dummy", 1000)); }, rules: r => r.Hand = new HandConfig { MaxSize = 10 }); // (the real ruleset limits the hand to ten)
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static List<string> Problems(World w) => GameInvariants.Check(w.S, w.Db, World.LoadRuleset());

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Thieving Machine: takes an Item from the opponent's discard pile into your hand; the card is then entirely yours, and both players' accounts balance", () =>
        {
            CardInstance tm = null!, stolen = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); stolen = Real(w, "p2", Potion, "discard"); });
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            Check.True(w.P1.Hand.Contains(stolen), "in my hand"); Check.False(w.P2.Discard.Contains(stolen), "gone from theirs"); Check.Eq("p1", stolen.OwnerId);
            Check.True(w.P1.Discard.Any(c => c.InstanceId == tm.InstanceId), "the Machine itself is in my discard pile");
            Check.Eq(1, w.P1.TakenCards!.Count); Check.Eq(stolen.InstanceId, w.P2.GivenAwayCardIds![0]);
            Check.Eq(1, w.Log("CardTaken").Count(), "both players are told");
            Check.Seq(new List<string>(), Problems(w), "the card accounts still balance");
        });
        yield return ("Thieving Machine: the taken card goes to the TAKER's discard pile when it is played", () =>
        {
            CardInstance tm = null!, stolen = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); stolen = Real(w, "p2", Ball, "discard"); });
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            w.Engine.Act(new PlayTrainerAction("p1", stolen.InstanceId));
            Check.True(w.P1.Discard.Any(c => c.InstanceId == stolen.InstanceId), "my discard pile"); Check.False(w.P2.Discard.Any(c => c.InstanceId == stolen.InstanceId), "not theirs"); Check.Seq(new List<string>(), Problems(w));
        });
        yield return ("Thieving Machine: never takes another Thieving Machine, a Supporter or a Tool; with nothing eligible it cannot be played", () =>
        {
            CardInstance tm = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); Real(w, "p2", Machine, "discard"); Real(w, "p2", Sabrina, "discard"); Real(w, "p2", Cape, "discard"); });
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == tm.InstanceId), "not offered");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId)));
            var e = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); });
            Check.False(e.Engine.GenerateLegalActions(e.S, "p1").OfType<PlayTrainerAction>().Any(), "an empty discard pile: not offered either");
        });
        yield return ("Thieving Machine: skips the ineligible cards and takes the Item (Machine, Supporter and Tool in the pile too)", () =>
        {
            CardInstance tm = null!, item = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); Real(w, "p2", Machine, "discard"); Real(w, "p2", Sabrina, "discard"); Real(w, "p2", Cape, "discard"); item = Real(w, "p2", Potion, "discard"); });
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            Check.True(w.P1.Hand.Contains(item)); Check.Eq(3, w.P2.Discard.Count, "the others stay");
        });
        yield return ("Thieving Machine: can be played with a full hand (the Machine leaves the hand and the taken card takes its place)", () =>
        {
            CardInstance tm = null!, stolen = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); for (int i = 0; i < 9; i++) Real(w, "p1", "t:Dummy", "hand"); stolen = Real(w, "p2", Potion, "discard"); });
            Check.Eq(10, w.P1.Hand.Count);
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            Check.Eq(10, w.P1.Hand.Count, "still ten cards"); Check.True(w.P1.Hand.Contains(stolen));
        });
        yield return ("Thieving Machine: a card taken from you and then taken back is simply yours again (both lists clear)", () =>
        {
            CardInstance tm1 = null!, tm2 = null!, potion = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm1 = Real(w, "p1", Machine, "hand"); tm2 = Real(w, "p2", Machine, "hand"); potion = Real(w, "p2", Potion, "discard"); });
            w.Engine.Act(new PlayTrainerAction("p1", tm1.InstanceId));
            w.P1.Hand.Remove(potion); w.P1.Discard.Add(potion); // (the taker has used it: it is in THEIR discard pile now)
            w.S.ActivePlayerId = "p2"; w.Engine.Act(new PlayTrainerAction("p2", tm2.InstanceId));
            Check.True(w.P2.Hand.Contains(potion)); Check.Eq("p2", potion.OwnerId);
            Check.True(w.P1.TakenCards == null && w.P1.GivenAwayCardIds == null && w.P2.TakenCards == null && w.P2.GivenAwayCardIds == null, "all four lists are gone (null, so the save is as if nothing happened)");
            Check.Seq(new List<string>(), Problems(w));
        });
        yield return ("Thieving Machine: taking one of the opponent's OWN cards while they hold another taken card leaves the first transfer alone", () =>
        {
            CardInstance tm1 = null!, tm2 = null!, mine = null!, theirs = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm1 = Real(w, "p1", Machine, "hand"); tm2 = Real(w, "p2", Machine, "hand"); theirs = Real(w, "p2", Potion, "discard"); mine = Real(w, "p1", Ball, "discard"); });
            w.Engine.Act(new PlayTrainerAction("p1", tm1.InstanceId)); // p1 takes the Potion (the Poke Ball in p1's discard is p1's own)
            Check.True(w.P1.Hand.Any(c => c.InstanceId == theirs.InstanceId));
            w.S.ActivePlayerId = "p2"; w.Engine.Act(new PlayTrainerAction("p2", tm2.InstanceId)); // p2 takes p1's Poke Ball (the only Item in p1's discard pile)
            Check.True(w.P2.Hand.Any(c => c.InstanceId == mine.InstanceId), "p2 took p1's own Poke Ball");
            Check.Eq(theirs.InstanceId, w.P1.TakenCards!.Single().InstanceId); Check.Eq(mine.InstanceId, w.P1.GivenAwayCardIds!.Single());
            Check.Eq(mine.InstanceId, w.P2.TakenCards!.Single().InstanceId); Check.Eq(theirs.InstanceId, w.P2.GivenAwayCardIds!.Single());
            Check.Seq(new List<string>(), Problems(w));
        });
        yield return ("Thieving Machine: taking one of two taken cards back keeps the other transfer on the books", () =>
        {
            CardInstance a = null!, b = null!, tm1 = null!, tm2 = null!, tm3 = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm1 = Real(w, "p1", Machine, "hand"); tm2 = Real(w, "p1", Machine, "hand"); tm3 = Real(w, "p2", Machine, "hand"); a = Real(w, "p2", Potion, "discard"); b = Real(w, "p2", Ball, "discard"); });
            w.Engine.Act(new PlayTrainerAction("p1", tm1.InstanceId)); w.Engine.Act(new PlayTrainerAction("p1", tm2.InstanceId)); // p1 takes the Potion, then the Poke Ball
            Check.Eq(2, w.P1.TakenCards!.Count);
            var back = w.P1.Hand.First(c => c.InstanceId == a.InstanceId); w.P1.Hand.Remove(back); w.P1.Discard.Add(back); // (the Potion has been used)
            w.S.ActivePlayerId = "p2"; w.Engine.Act(new PlayTrainerAction("p2", tm3.InstanceId));
            Check.True(w.P2.Hand.Any(c => c.InstanceId == a.InstanceId), "the Potion went home");
            Check.Eq(b.InstanceId, w.P1.TakenCards!.Single().InstanceId); Check.Eq(b.InstanceId, w.P2.GivenAwayCardIds!.Single());
            Check.Seq(new List<string>(), Problems(w));
        });
        yield return ("Thieving Machine: with other rentals on the books, a card that is not a rental is still taken as an ordinary card; a rental taken leaves the other rentals alone", () =>
        {
            CardInstance tm = null!, plain = null!, other = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); plain = Real(w, "p2", Potion, "discard"); other = Real(w, "p2", Ball, "hand"); w.P2.RentalRegister = new() { new CardRef(other.InstanceId, other.DefinitionKey) }; });
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            Check.Eq(plain.InstanceId, w.P1.TakenCards!.Single().InstanceId, "an ordinary card is taken as one"); Check.True(w.P1.RentalRegister == null && w.P2.IsRental(other.InstanceId), "the rental in the hand is untouched");
            Check.Seq(new List<string>(), Problems(w));
            CardInstance tm2 = null!, r1 = null!, r2 = null!;
            var v = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm2 = Real(w, "p1", Machine, "hand"); r1 = Real(w, "p2", Potion, "discard"); r2 = Real(w, "p2", Ball, "hand"); w.P2.RentalRegister = new() { new CardRef(r1.InstanceId, r1.DefinitionKey), new CardRef(r2.InstanceId, r2.DefinitionKey) }; });
            v.Engine.Act(new PlayTrainerAction("p1", tm2.InstanceId));
            Check.True(v.P1.IsRental(r1.InstanceId) && !v.P2.IsRental(r1.InstanceId) && v.P2.IsRental(r2.InstanceId), "only the rental that moved changed hands");
            Check.Seq(new List<string>(), Problems(v));
        });
        yield return ("Thieving Machine: reports one card taken (the Count other effects can read)", () =>
        {
            CardInstance tm = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); Real(w, "p2", Potion, "discard"); });
            var (last, _) = w.Run(w.Ctx("p1", w.P1.Active!.InstanceId), World.E("TakeRandomFromOpponentDiscard"));
            Check.Eq(1, last.Count);
        });
        yield return ("Thieving Machine: run with nothing to take, or with no room in the hand, the effect takes nothing and changes nothing", () =>
        {
            var e = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", Sabrina, "discard"); });
            var (none, _) = e.Run(e.Ctx("p1", e.P1.Active!.InstanceId), World.E("TakeRandomFromOpponentDiscard", filter: new() { ["cardType"] = "item" }));
            Check.Eq(0, none.Count); Check.Eq(1, e.P2.Discard.Count); Check.True(e.P1.TakenCards == null);
            var f = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 10; i++) Real(w, "p1", "t:Dummy", "hand"); Real(w, "p2", Potion, "discard"); });
            var (full, _) = f.Run(f.Ctx("p1", f.P1.Active!.InstanceId), World.E("TakeRandomFromOpponentDiscard"));
            Check.Eq(0, full.Count); Check.Eq(1, f.P2.Discard.Count, "still in the opponent's discard pile"); Check.True(f.P2.GivenAwayCardIds == null);
        });
        yield return ("Thieving Machine: a rental card (made in the game) becomes the taker's rental", () =>
        {
            CardInstance tm = null!, rental = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); rental = Real(w, "p2", Potion, "discard"); w.P2.RentalRegister = new() { new CardRef(rental.InstanceId, rental.DefinitionKey) }; });
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            Check.True(w.P1.IsRental(rental.InstanceId), "a rental of the taker's now"); Check.True(w.P2.RentalRegister == null, "no longer the opponent's");
            Check.True(w.P1.TakenCards == null && w.P2.GivenAwayCardIds == null, "it was never in anyone's deck, so nothing is 'taken'");
            Check.Seq(new List<string>(), Problems(w));
        });
        yield return ("Thieving Machine: the transfer survives save and load and a fork has its own lists; an old-style game saves without the new fields", () =>
        {
            CardInstance tm = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); Real(w, "p2", Potion, "discard"); });
            Check.False(w.Engine.Save().Contains("TakenCards", StringComparison.OrdinalIgnoreCase), "no transfer, no field");
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            var json = w.Engine.Save(); Check.True(json.Contains("takenCards", StringComparison.OrdinalIgnoreCase) && json.Contains("givenAwayCardIds", StringComparison.OrdinalIgnoreCase));
            var fork = w.Engine.Fork();
            Check.False(ReferenceEquals(fork.State.Player("p1").TakenCards, w.S.Player("p1").TakenCards), "a fork shares nothing editable");
        });
        yield return ("Thieving Machine: the invariants catch a hand-edited game (a taken card the other side does not list, a given-away card still held)", () =>
        {
            CardInstance tm = null!;
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); Real(w, "p2", Potion, "discard"); });
            w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
            Check.Seq(new List<string>(), Problems(w));
            w.P2.GivenAwayCardIds = null; Check.True(Problems(w).Any(p => p.Contains("does not list it as given away")), "taker lists it, first owner does not");
            w.P2.GivenAwayCardIds = new() { w.P1.TakenCards![0].InstanceId }; w.P1.TakenCards = null;
            Check.True(Problems(w).Any(p => p.Contains("does not list it as taken") || p.Contains("appeared from nowhere")), "first owner says given away, nobody says taken");
        });
        foreach (var (name, tamper, expected) in new (string, Action<World, CardInstance>, string)[]
        {
            ("a given-away id listed twice", (w, c) => w.P2.GivenAwayCardIds = new() { c.InstanceId, c.InstanceId }, "names a card twice"),
            ("a given-away card that was never in their deck", (w, c) => w.P2.GivenAwayCardIds!.Add("ci-nowhere"), "which is not one of the cards they brought"),
            ("a given-away card its first owner still holds", (w, c) => w.P2.Hand.Add(c), "but still holds it"),
            ("a given-away card the other side does not list as taken", (w, c) => w.P1.TakenCards = null, "does not list it as taken"),
            ("a taken card that is also in the taker's own register", (w, c) => w.P1.CardRegister.Add(new CardRef(c.InstanceId, c.DefinitionKey)), "is also in their own card register"),
            ("a taken card the taker no longer holds", (w, c) => w.P1.Hand.Remove(c), "no longer holds it"),
            ("a taken card of an unknown definition", (w, c) => w.P1.TakenCards![0] = new CardRef(c.InstanceId, "nope:nope"), "unknown definition"),
        })
            yield return ($"Thieving Machine: the invariants refuse {name}", () =>
            {
                CardInstance tm = null!, stolen = null!;
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); tm = Real(w, "p1", Machine, "hand"); stolen = Real(w, "p2", Potion, "discard"); });
                w.Engine.Act(new PlayTrainerAction("p1", tm.InstanceId));
                tamper(w, stolen);
                Check.True(Problems(w).Any(m => m.Contains(expected)), $"expected a problem containing '{expected}', got: {string.Join(" / ", Problems(w))}");
            });
        yield return ("Thieving Machine: loads from the real card files", () =>
        {
            var db = new CardDatabase(); LoadRealCards(db);
            Check.True(db.Has(Machine));
        });
    }
}
