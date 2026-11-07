using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Regression tests for three rules bugs: Paralysis ending before it bound its controller, after-damage effects landing on the
/// Pokemon promoted after a Knockout, and an attack carrying on after it had already won the game.
/// </summary>
public static class RulesFixTests
{
    private static AttackDefinition Atk(string id, int? damage, params EffectData[] effects) =>
        new() { Id = id, Cost = new(), Damage = damage, Effects = effects.ToList() };

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- Paralysis
        yield return ("Paralysis: a Pokemon paralyzed by an attack cannot attack or retreat through its owner's whole next turn", () =>
        {
            var w = new World(db => db.Add(Mon("Zapper", "fire", 100, new() { Atk("zap", 10, E("ApplyStatus", status: "paralyzed")) }))
                                      .Add(Mon("Hitter", "fire", 100, new() { Atk("hit", 10) })));
            w.Put("p1", "Zapper", "active"); w.Put("p1", "Fire", "bench");
            var victim = w.Put("p2", "Hitter", "active"); w.Put("p2", "Fire", "bench");

            w.Engine.Act(new AttackAction("p1", "zap")); // ends p1's turn; p2's turn begins
            Check.Eq("p2", w.S.ActivePlayerId);
            Check.True(victim.StatusConditions.Contains(StatusCondition.Paralyzed), "still paralyzed when its owner's turn starts");

            var legal = w.Engine.GenerateLegalActions(w.S, "p2");
            Check.False(legal.OfType<AttackAction>().Any(), "paralyzed Pokemon must not be offered an attack");
            Check.False(legal.OfType<RetreatAction>().Any(), "paralyzed Pokemon must not be offered a retreat");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttackAction("p2", "hit")));
        });

        yield return ("Paralysis: it recovers at the Checkup after its owner's turn, with a StatusCleared event, and not before", () =>
        {
            var w = new World(db => db.Add(Mon("Zapper", "fire", 100, new() { Atk("zap", 10, E("ApplyStatus", status: "paralyzed")) }))
                                      .Add(Mon("Hitter", "fire", 100, new() { Atk("hit", 10) })));
            w.Put("p1", "Zapper", "active"); w.Put("p1", "Fire", "bench");
            var victim = w.Put("p2", "Hitter", "active"); w.Put("p2", "Fire", "bench");

            w.Engine.Act(new AttackAction("p1", "zap"));
            w.Engine.Act(new EndTurnAction("p2")); // p2 could do nothing with it; the Checkup now ends the condition
            Check.False(victim.StatusConditions.Contains(StatusCondition.Paralyzed));
            Check.True(w.Log("StatusCleared").Any(e => (string?)e.Payload["status"] == "paralyzed" && (string?)e.Payload["instanceId"] == victim.InstanceId));

            w.Engine.Act(new EndTurnAction("p1"));
            Check.True(w.Engine.GenerateLegalActions(w.S, "p2").OfType<AttackAction>().Any(), "the turn after the Checkup the Pokemon can attack again");
        });

        yield return ("Paralysis: the Checkup after the OPPONENT's turn does not cure it", () =>
        {
            var w = new World(db => db.Add(Mon("Hitter", "fire", 100, new() { Atk("hit", 10) })));
            var mine = w.Put("p1", "Hitter", "active"); w.Put("p2", "Hitter", "active");
            mine.StatusConditions.Add(StatusCondition.Paralyzed); // p1's Pokemon, p1's turn now: the turn that ends is p1's own
            w.Engine.Act(new EndTurnAction("p1"));
            Check.False(mine.StatusConditions.Contains(StatusCondition.Paralyzed));

            mine.StatusConditions.Add(StatusCondition.Paralyzed);
            w.Engine.Act(new EndTurnAction("p2")); // p2's turn ends: p1's Pokemon is not due to recover
            Check.True(mine.StatusConditions.Contains(StatusCondition.Paralyzed));
        });

        // ---------------------------------------------------------------- Defending Pokemon after a Knockout
        yield return ("Defender: a lethal hit's secondary status does not land on the auto-promoted replacement", () =>
        {
            var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("kill", 500, E("ApplyStatus", status: "poisoned")) })));
            w.Put("p1", "Sniper", "active");
            w.Put("p2", "Fire", "active");
            var replacement = w.Put("p2", "Water", "bench");

            w.Engine.Act(new AttackAction("p1", "kill"));
            Check.True(ReferenceEquals(replacement, w.P2.Active), "the only Benched Pokemon is promoted");
            Check.Eq(0, replacement.StatusConditions.Count, "replacement must be untouched");
            Check.Eq(0, w.Log("StatusApplied").Count());
        });

        yield return ("Defender: with a real promotion choice, effects deferred behind it still skip the chosen replacement", () =>
        {
            var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("kill", 500, E("ApplyStatus", status: "poisoned")) })));
            w.Put("p1", "Sniper", "active");
            w.Put("p2", "Fire", "active");
            var a = w.Put("p2", "Water", "bench");
            var b = w.Put("p2", "Grass", "bench");

            w.Engine.Act(new AttackAction("p1", "kill"));
            Check.True(w.S.PendingChoice != null && w.S.PendingChoice.PlayerId == "p2");
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b.InstanceId)));
            Check.True(ReferenceEquals(b, w.P2.Active));
            Check.Eq(0, b.StatusConditions.Count);
            Check.Eq(0, a.StatusConditions.Count);
            Check.Eq("p2", w.S.ActivePlayerId, "the attack still finished and ended the turn");
        });

        yield return ("Defender: a non-lethal hit still applies its status to the Defending Pokemon (control)", () =>
        {
            var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("poke", 10, E("ApplyStatus", status: "poisoned")) })));
            w.Put("p1", "Sniper", "active");
            var defender = w.Put("p2", "Fire", "active");
            w.Put("p2", "Water", "bench");

            w.Engine.Act(new AttackAction("p1", "poke"));
            Check.True(defender.StatusConditions.Contains(StatusCondition.Poisoned));
        });

        // ---------------------------------------------------------------- Game already won
        yield return ("Won game: a winning hit does not end the attack on the spot - its recoil still happens - but the turn does not pass", () =>
        {
            var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("kill", 500, E("Damage", "self", amount: 30), E("ApplyStatus", "self", status: "poisoned")) })));
            var attacker = w.Put("p1", "Sniper", "active");
            w.Put("p2", "Fire", "active");
            w.Put("p2", "Water", "bench");
            w.P1.Points = 2;

            w.Engine.Act(new AttackAction("p1", "kill"));
            Check.Eq(GameStatus.Finished, w.S.Status);
            Check.Eq("p1", w.S.WinnerId);
            Check.Eq(30, attacker.Damage, "the attack's own effects still resolve: the game is decided once the attack is over (that is what makes recoil able to draw a game)");
            Check.Eq("p1", w.S.ActivePlayerId, "the turn does not pass after the game is over");
            Check.Eq(0, w.Log("TurnEnded").Count());
        });

        yield return ("Won game: an effect list keeps running after the winning damage, and the game is decided when whatever is running is over", () =>
        {
            var w = new World();
            var source = w.Put("p1", "Fire", "active");
            w.Put("p2", "Frail", "active");
            w.Put("p2", "Fire", "bench");
            w.P1.Points = 2;
            for (int i = 0; i < 5; i++) w.P1.Deck.Add(new CardInstance(K("Fire"), "p1"));

            var ctx = w.Ctx("p1", source.InstanceId);
            var (_, remaining) = w.Run(ctx, E("Damage", "activeOpponent", amount: 50), E("Draw", "self", amount: 3));
            Check.True(remaining == null);
            Check.Eq(3, w.Log("CardDrawn").Count(), "the Draw after the winning Damage runs: both are one effect");
            Check.Eq(0, w.Log("GameEnded").Count(), "...and nothing has decided the game yet");
        });
    }
}
