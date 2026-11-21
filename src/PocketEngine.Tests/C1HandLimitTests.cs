using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>The ruleset's optional `hand` block: a hand limit and what a draw does at it ("stop" is Pocket's ruling; "discard" is the alternative).</summary>
public static class C1HandLimitTests
{
    private sealed record Outcome(int Hand, int Deck, int Discard, int Blocked, int Overflow, bool Finished);

    /// <summary>p1, holding `hand` cards, uses Draw Three. `limit` null = no hand block.</summary>
    private static Outcome DrawThree(int hand, int? limit, string policy = "stop", int deckSize = 20)
    {
        var w = new World(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")), null,
            r => r.Hand = limit == null ? null : new HandConfig { MaxSize = limit.Value, DrawAtLimit = policy });
        var p1 = w.S.Player("p1");
        p1.Active = new CardInstance(w.Db.All().First(d => d.Name == "Card Drawer").Key, "p1");
        var filler = w.Db.All().First(d => d.Name == "Plain Target").Key;
        w.S.Player("p2").Active = new CardInstance(filler, "p2");
        p1.Hand.Clear(); for (int i = 0; i < hand; i++) p1.Hand.Add(new CardInstance(filler, "p1"));
        while (p1.Deck.Count > deckSize) p1.Deck.RemoveAt(0);
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        int discardBefore = p1.Discard.Count, deckBefore = p1.Deck.Count;
        w.Engine.Act(new AttackAction("p1", "draw3"));
        // Count p1's events only: the turn change that follows makes p2 draw too.
        int Mine(string type) => w.Log(type).Count(e => (string)e.Payload["playerId"]! == "p1");
        return new Outcome(p1.Hand.Count, deckBefore - p1.Deck.Count, p1.Discard.Count - discardBefore, Mine("DrawBlockedHandFull"), Mine("DrawDiscardedHandFull"), w.S.Status == GameStatus.Finished);
    }

    public static void RegisterAll()
    {
        Test("hand limit: with no `hand` block a hand has no limit", () =>
        {
            var o = DrawThree(9, null); Assert.Equal(12, o.Hand, "9 + 3"); Assert.Equal(0, o.Blocked, "nothing blocked");
        });
        Test("hand limit \"stop\": a draw takes only what fits and leaves the rest in the deck", () =>
        {
            var o = DrawThree(8, 10); Assert.Equal(10, o.Hand, "full"); Assert.Equal(2, o.Deck, "two cards left the deck");
            Assert.Equal(1, o.Blocked, "the third draw was reported blocked"); Assert.Equal(0, o.Discard, "nothing discarded");
        });
        Test("hand limit \"stop\": at a full hand nothing is drawn at all", () =>
        {
            var o = DrawThree(10, 10); Assert.Equal(10, o.Hand, "unchanged"); Assert.Equal(0, o.Deck, "deck untouched"); Assert.Equal(3, o.Blocked, "three blocked draws");
        });
        Test("hand limit \"discard\": the cards beyond the limit go to the discard pile", () =>
        {
            var o = DrawThree(8, 10, "discard"); Assert.Equal(10, o.Hand, "full"); Assert.Equal(3, o.Deck, "all three left the deck");
            Assert.Equal(1, o.Discard, "one went to the discard pile"); Assert.Equal(1, o.Overflow, "reported");
        });
        Test("hand limit: a full hand and an empty deck is not a lost game", () =>
        {
            var o = DrawThree(10, 10, "stop", deckSize: 0); Assert.True(!o.Finished, "no deck-out loss"); Assert.Equal(3, o.Blocked, "blocked, not failed");
        });
        Test("hand limit: the start-of-turn draw reports a full hand", () =>
        {
            var w = new World(null, null, r => r.Hand = new HandConfig { MaxSize = 5, DrawAtLimit = "stop" });
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var p2 = w.S.Player("p2");
            while (p2.Hand.Count < 5) { var c = p2.Deck[0]; p2.Deck.RemoveAt(0); p2.Hand.Add(c); }
            w.Engine.RebaselineInvariants();
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            int deck = p2.Deck.Count;
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(deck, p2.Deck.Count, "nothing drawn"); Assert.Equal(5, p2.Hand.Count, "hand unchanged");
            Assert.True(w.Log("DrawBlockedHandFull").Any(e => (string)e.Payload["playerId"]! == "p2"), "the turn-start draw said so");
        });
        Test("hand limit: the rule is part of the ruleset's identity, and a bad one is refused", () =>
        {
            
            var a = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v1.json"));
            var b = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v1.json"));
            Assert.Equal(a.Identity.Hash, b.Identity.Hash, "same rules, same hash");
            b.Hand = new HandConfig { MaxSize = 10 };
            Assert.True(a.Identity.Hash != b.Identity.Hash, "a hand limit is a different game");
            Assert.True(b.Validate().Count == 0, "10 and stop are valid");
            b.Hand = new HandConfig { MaxSize = 10, DrawAtLimit = "burn" }; Assert.True(b.Validate().Count > 0, "unknown policy refused");
            b.Hand = new HandConfig { MaxSize = 0 }; Assert.True(b.Validate().Count > 0, "a limit of 0 refused");
        });
    }
}
