using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Util;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Rental cards (Ribombee's Honey Gather: "Put a Sweet Honey rental card into your hand"): made from outside the game, tagged rental, need room in the hand, played like any card.</summary>
public static class C1RentalTests
{
    private static string Path_() => Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json");
    private static World Table(Action<Ruleset>? rules = null) => new(db => db.LoadSetFile(Path_()), null, rules);
    private static CardInstance Place(World w, string owner, string name)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner);
        w.S.Player(owner).Active = c;
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static string KeyOf(World w, string name) => w.Db.All().First(d => d.Name == name).Key;
    private static void Gather(World w, CardInstance maker) { w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new UseAbilityAction("p1", maker.InstanceId, "honey-gather")); }
    private static int Honey(World w, string player) => w.S.Player(player).Hand.Count(c => w.Db.Get(c.DefinitionKey).Name == "Sweet Honey");

    public static void RegisterAll()
    {
        Test("rental: Honey Gather puts a Sweet Honey rental card into the hand, outside the deck's card register", () =>
        {
            var w = Table(); var maker = Place(w, "p1", "Honey Maker"); Place(w, "p2", "Plain Target");
            var p1 = w.S.Player("p1"); int registered = p1.CardRegister.Count, hand = p1.Hand.Count;
            Gather(w, maker);
            Assert.Equal(hand + 1, p1.Hand.Count, "one card more"); Assert.Equal(1, Honey(w, "p1"), "a Sweet Honey");
            var made = p1.Hand.Single(c => w.Db.Get(c.DefinitionKey).Name == "Sweet Honey");
            Assert.True(p1.IsRental(made.InstanceId), "tagged rental"); Assert.Equal(registered, p1.CardRegister.Count, "the deck's register is unchanged");
            Assert.Equal(1, w.Log("CardCreated").Count(), "reported");
        });
        Test("rental: a rental needs room in the hand - at the limit the Ability cannot be used", () =>
        {
            var w = Table(r => r.Hand = new HandConfig { MaxSize = 5 }); var maker = Place(w, "p1", "Honey Maker"); Place(w, "p2", "Plain Target");
            var p1 = w.S.Player("p1"); var filler = KeyOf(w, "Plain Stadium");
            p1.Hand.Clear(); for (int i = 0; i < 5; i++) p1.Hand.Add(new CardInstance(filler, "p1"));
            w.Engine.RebaselineInvariants();
            Check.Throws<RuleViolation>(() => Gather(w, maker));
            Assert.Equal(5, p1.Hand.Count, "nothing was made");
            p1.Hand.RemoveAt(0); Gather(w, maker); Assert.Equal(5, p1.Hand.Count, "with one free slot it is made");
        });
        Test("rental: Honey Rush counts rental Sweet Honey like any other", () =>
        {
            var w = Table(); var maker = Place(w, "p1", "Honey Maker"); var foe = Place(w, "p2", "Plain Target");
            var p1 = w.S.Player("p1"); p1.Hand.Clear(); p1.Hand.Add(new CardInstance(KeyOf(w, "Sweet Honey"), "p1"));
            w.Engine.RebaselineInvariants();
            Gather(w, maker); Assert.Equal(2, Honey(w, "p1"), "one dealt, one rental");
            p1.Active = new CardInstance(KeyOf(w, "Honey Rusher"), "p1"); w.Engine.RebaselineInvariants();
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new AttackAction("p1", "rush"));
            Assert.Equal(100, foe.Damage, "50 for each of the two");
        });
        Test("rental: a played rental goes to the discard pile like any card, and stays on the books", () =>
        {
            var w = Table(); var maker = Place(w, "p1", "Honey Maker"); Place(w, "p2", "Plain Target");
            var p1 = w.S.Player("p1"); Gather(w, maker);
            var honey = p1.Hand.Single(c => w.Db.Get(c.DefinitionKey).Name == "Sweet Honey");
            w.Engine.Act(new PlayTrainerAction("p1", honey.InstanceId));
            Assert.True(p1.Discard.Any(c => c.InstanceId == honey.InstanceId), "in the discard pile"); Assert.True(p1.IsRental(honey.InstanceId), "still a rental");
        });
        Test("rental: survives save and load, and a fork has its own register", () =>
        {
            var w = Table(); var maker = Place(w, "p1", "Honey Maker"); Place(w, "p2", "Plain Target");
            Gather(w, maker);
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            Assert.Equal(1, w2.S.Player("p1").RentalRegister?.Count ?? 0, "the rental register came back"); Assert.Equal(1, Honey(w2, "p1"), "and the card");
            var fork = w.Engine.Fork();
            Assert.True(!ReferenceEquals(fork.State.Player("p1").RentalRegister, w.S.Player("p1").RentalRegister), "a fork shares nothing editable");
        });
        Test("rental: a search sampling the hidden zones of a game with a rental in the opponent's hand still gets a sound game", () =>
        {
            var w = Table(); Place(w, "p1", "Plain Target"); var maker = Place(w, "p2", "Honey Maker");
            w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new UseAbilityAction("p2", maker.InstanceId, "honey-gather"));
            using var sampler = new Determinizer(w.Engine, "p1");
            for (int i = 0; i < 6; i++)
            {
                var sample = sampler.Sample(new Rng(i + 1));
                Assert.True(sample.CheckInvariants().Count == 0, "sample " + i + ": " + string.Join("; ", sample.CheckInvariants()));
            }
        });
        Test("rental.handToDeck: by default a rental shuffles into the deck with the rest of the hand; \"discard\" sends it to the discard pile instead", () =>
        {
            foreach (var mode in new[] { "deck", "discard" })
            {
                var w = Table(r => r.Rental = new RentalConfig { HandToDeck = mode }); var maker = Place(w, "p1", "Honey Maker"); Place(w, "p2", "Plain Target");
                var p1 = w.S.Player("p1"); Gather(w, maker);
                var shuffler = new CardInstance(KeyOf(w, "Hand Shuffler"), "p1"); p1.Hand.Add(shuffler); // an Item: Gather's card is in the hand too
                p1.CardRegister.Add(new CardRef(shuffler.InstanceId, shuffler.DefinitionKey)); w.Engine.RebaselineInvariants();
                var honey = p1.Hand.Single(c => w.Db.Get(c.DefinitionKey).Name == "Sweet Honey"); int discard = p1.Discard.Count, deck = p1.Deck.Count, hand = p1.Hand.Count - 1;
                w.Engine.Act(new PlayTrainerAction("p1", shuffler.InstanceId));
                Assert.Equal(0, p1.Hand.Count, $"{mode}: the hand is empty");
                int shuffled = Convert.ToInt32(w.Log("HandShuffledIntoDeck").Single().Payload["count"]); int told = w.Log("CardsDiscarded").Count();
                if (mode == "deck") { Assert.Equal(hand, shuffled, "deck: the event counts every card"); Assert.Equal(0, told, "deck: nothing was discarded"); }
                else { Assert.Equal(hand - 1, shuffled, "discard: the event counts only the cards that went into the deck"); Assert.Equal(1, told, "discard: the rental's move to the discard pile is told"); }
                if (mode == "deck") { Assert.True(p1.Deck.Any(c => c.InstanceId == honey.InstanceId), "deck: the rental is in the deck"); Assert.Equal(deck + hand, p1.Deck.Count, "deck: all of it"); }
                else { Assert.True(p1.Discard.Any(c => c.InstanceId == honey.InstanceId), "discard: the rental is in the discard pile"); Assert.Equal(deck + hand - 1, p1.Deck.Count, "discard: the rest went to the deck"); }
            }
        });
        Test("rental: CreateCard must name a card that exists and be tagged rental; the rental block is validated", () =>
        {
            string Load(string effect)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"trainer\", \"trainer\": { \"kind\": \"item\", \"effects\": [ " + effect + " ], \"text\": {} } } ] }");
                try { new CardDatabase().LoadSetFile(path).ValidateEvolutionLinks(); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            Assert.True(Load("{ \"type\": \"CreateCard\", \"card\": \"Q\", \"tag\": \"rental\" }") == "", "a real card loads");
            Assert.True(Load("{ \"type\": \"CreateCard\", \"card\": \"Nothing Like It\", \"tag\": \"rental\" }") != "", "an unknown card is refused");
            Assert.True(Load("{ \"type\": \"CreateCard\", \"card\": \"Q\" }") != "", "a missing tag is refused");
            Assert.True(Load("{ \"type\": \"CreateCard\", \"card\": \"Q\", \"tag\": \"rental\", \"destination\": \"deck\" }") != "", "only the hand is a destination");
            var a = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v1.json")); var hash = a.Identity.Hash;
            a.Rental = new RentalConfig(); Assert.True(a.Identity.Hash != hash, "a rental block is part of the identity"); Assert.True(a.Validate().Count == 0, "the default is valid");
            a.Rental = new RentalConfig { HandToDeck = "burn" }; Assert.True(a.Validate().Count > 0, "an unknown ruling is refused");
        });
    }
}
