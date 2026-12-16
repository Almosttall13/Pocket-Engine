using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The cards written for Legend of the Silver Ocean (C2) and its promos, played as the REAL files in data/cards/review-needed (docs/cards/coverage/c2-release-audit.md).
/// One test per family of mechanics, naming the cards it covers (the review gate looks for a test file that names a card before it will promote it).
/// Foe is "Dummy": 2000 HP, no weakness, so printed numbers read straight off.
/// </summary>
public static class C2CardPlayTests
{
    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
    /// <summary>p1 attacks; attacking ends the turn, so the turn number is put back afterwards (the caller moves it on by hand).</summary>
    private static void Attack(World w, string id) { w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; var turn = w.S.TurnNumber; w.Engine.Act(new AttackAction("p1", id, null)); w.S.TurnNumber = turn; }

    public static void RegisterAll()
    {
        // A3B-036 Milcery comes in with the C2 promos: P-C-011 Alcremie counts Sweets Relay uses, and Milcery is both what it evolves from and the Sweets Relay card it needs.
        Test("C2 Milcery (A3B-036, for P-C-011 Alcremie): Sweets Relay does 20 more only if Sweets Relay was used on your last turn", () =>
        {
            var w = Table();
            var me = Real(w, "p1", "A3B:A3B-036", "active", new[] { "colorless" });
            var foe = Real(w, "p2", "t:Dummy", "active");
            w.Engine.RebaselineInvariants();
            Attack(w, "sweets-relay");
            Assert.Equal(10, foe.Damage, "no Sweets Relay last turn: 10");
            Assert.Equal(1, w.S.Player("p1").AttackUseTurns["sweets relay"].Count, "the use is recorded by name, for Alcremie's count");
            w.S.TurnNumber += 2; // your next turn
            Attack(w, "sweets-relay");
            Assert.Equal(10 + 30, foe.Damage, "Sweets Relay on your last turn: 10 + 20");
        });
    }
}
