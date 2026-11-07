using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>How a game ends: the board decides it once whatever is running is over, so things that happen together count together - and a game both players win at once is a draw.</summary>
public static class GameEndTests
{
    private static AttackDefinition Atk(string id, int? damage, params EffectData[] effects) =>
        new() { Id = id, Cost = new(), Damage = damage, Effects = effects.ToList() };

    internal static World Recoil(Action<World>? setup = null, Action<Ruleset>? rules = null)
    {
        var w = new World(db => db.Add(Mon("Recoiler", "fire", 100, new() { Atk("crash", 500, E("Damage", "self", amount: 500)) })), rules: rules);
        w.Put("p1", "Recoiler", "active");
        w.Put("p2", "Fire", "active");
        setup?.Invoke(w);
        return w;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Draw: both players reaching the points target at the same moment (a knockout and its recoil) is a draw, not a win for whoever was hit first", () =>
        {
            var w = Recoil(w => { w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "bench"); w.P1.Points = 2; w.P2.Points = 2; w.P1.PointsConceded = 2; w.P2.PointsConceded = 2; });
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "crash"));
            Check.Eq(GameStatus.Finished, w.S.Status);
            Check.True(w.S.IsDraw, "no winner");
            Check.Eq(WinReason.Points, w.S.WinReason);
            Check.Eq(3, w.P1.Points); Check.Eq(3, w.P2.Points);
            var ended = w.Log("GameEnded").Single();
            Check.True(ended.Payload["winnerId"] == null, "the event says there is no winner");
            Check.Eq("points", (string)ended.Payload["reason"]!);
            Check.Eq(0, w.Log("TurnEnded").Count(), "a finished game has no end of turn");
        });

        yield return ("Draw: both players left with no Pokemon in play at the same moment is a draw", () =>
        {
            var w = Recoil();
            w.Engine.Act(new AttackAction("p1", "crash"));
            Check.True(w.S.IsDraw);
            Check.Eq(WinReason.NoPokemonToPromote, w.S.WinReason);
        });

        yield return ("Draw: both players' Pokemon Knocked Out by the same Checkup, each at the last point, is a draw", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Frail", "active"); a.StatusConditions.Add(StatusCondition.Poisoned);
            var b = w.Put("p2", "Frail", "active"); b.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "bench");
            w.P1.Points = 2; w.P2.Points = 2; w.P1.PointsConceded = 2; w.P2.PointsConceded = 2;
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Check.True(w.S.IsDraw, "the second player's status damage counts too - the first knockout did not end the game");
            Check.Eq(0, w.Log("TurnStarted").Count(), "no turn starts after the game is decided");
            Check.True(w.S.PendingChoice == null, "nobody is asked to promote in a game that is already decided");
        });

        yield return ("Draw: a Checkup that leaves only one player at the target is that player's win", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Frail", "active"); a.StatusConditions.Add(StatusCondition.Poisoned);
            var b = w.Put("p2", "Frail", "active"); b.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "bench");
            w.P2.Points = 2; w.P2.PointsConceded = 2;
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Check.True(!w.S.IsDraw);
            Check.Eq("p2", w.S.WinnerId);
        });

        yield return ("Draw: recoil that costs the attacker a Pokemon but gives the opponent nowhere near the target is still the attacker's win", () =>
        {
            var w = Recoil(w => { w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "bench"); w.P1.Points = 2; w.P1.PointsConceded = 0; w.P2.PointsConceded = 2; });
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "crash"));
            Check.Eq("p1", w.S.WinnerId, "p2 got 1 point from the recoil, nowhere near the target");
            Check.True(!w.S.IsDraw);
        });

        yield return ("Draw: a recoil knockout that does not decide anything leaves the game going, with both sides promoted", () =>
        {
            var w = Recoil(w => { w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "bench"); });
            w.Engine.Act(new AttackAction("p1", "crash"));
            Check.Eq(GameStatus.InProgress, w.S.Status);
            Check.True(w.P1.Active != null && w.P2.Active != null, "each side's only Benched Pokemon was promoted, and play goes on");
            Check.Eq(1, w.P1.Points); Check.Eq(1, w.P2.Points);
        });

        yield return ("Turn limit: when the last allowed turn is over and nobody has won, the game is a draw (reason turn_limit) and no further turn starts", () =>
        {
            var w = new World(rules: r => r.Turn.MaxTurns = 4); // the fixture starts at turn 3: turns 3 (p1) and 4 (p2) are the last two
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(GameStatus.InProgress, w.S.Status, "turn 3 of 4 has been played");
            int turn = w.S.TurnNumber;
            w.Engine.Act(new EndTurnAction("p2"));
            Check.Eq(GameStatus.Finished, w.S.Status);
            Check.True(w.S.IsDraw, "no winner");
            Check.Eq(WinReason.TurnLimit, w.S.WinReason);
            Check.Eq(turn, w.S.TurnNumber, "no turn started after the limit");
            var ended = w.Log("GameEnded").Single();
            Check.True(ended.Payload["winnerId"] == null, "the event says there is no winner");
            Check.Eq("turn_limit", (string)ended.Payload["reason"]!);
        });

        yield return ("Turn limit: a win decided by the last turn's Checkup is still a win, not a draw", () =>
        {
            var w = new World(rules: r => r.Turn.MaxTurns = 3); // turn 3 is the last turn
            w.Put("p1", "Fire", "active");
            var frail = w.Put("p2", "Frail", "active"); frail.StatusConditions.Add(StatusCondition.Poisoned); // alone on the board: the poison Knocks it Out
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("p1", w.S.WinnerId);
            Check.Eq(WinReason.NoPokemonToPromote, w.S.WinReason);
        });

        yield return ("Turn limit: with no maxTurns (the default) a game goes on however long it takes", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            for (int i = 0; i < 100; i++) w.Engine.Act(new EndTurnAction(w.S.ActivePlayerId!));
            Check.Eq(GameStatus.InProgress, w.S.Status);
            Check.True(w.S.TurnNumber > 100);
        });

        yield return ("Empty board: a side that merely starts with no Pokemon (a hand-built scenario) is not a loss - only a board that just lost its last Pokemon is", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active");
            w.Engine.VerifyInvariants = false; // the half-built board is the point; the invariants would (rightly) object to it
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(GameStatus.InProgress, w.S.Status);
            Check.True(!w.P2.LostLastPokemon);
        });

        yield return ("Knockout points: a Pokemon is worth what its card says, and the ruleset's value when the card says nothing", () =>
        {
            var w = new World(db =>
            {
                var ex = Mon("BigEx", "fire", 100); Tamper.Set(ex.Pokemon!, "KnockoutPoints", 2); db.Add(ex);
                db.Add(Mon("Hitter", "fire", 100, new() { Atk("hit", 500) }));
            });
            w.Put("p1", "Hitter", "active");
            w.Put("p2", "BigEx", "active"); w.Put("p2", "Fire", "bench");
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(2, w.P1.Points, "an ex is worth two");
            Check.Eq(GameStatus.InProgress, w.S.Status);

            var w2 = new World(db => db.Add(Mon("Hitter", "fire", 100, new() { Atk("hit", 500) })), rules: r => r.Win.PointsPerKnockout = 2);
            w2.Put("p1", "Hitter", "active"); w2.Put("p2", "Fire", "active"); w2.Put("p2", "Fire", "bench");
            w2.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(2, w2.P1.Points, "no value on the card: the ruleset's");
        });

        yield return ("Knockout points: an ex Knocked Out at one point short of the target ends the game", () =>
        {
            var w = new World(db =>
            {
                var ex = Mon("BigEx", "fire", 100); Tamper.Set(ex.Pokemon!, "KnockoutPoints", 2); db.Add(ex);
                db.Add(Mon("Hitter", "fire", 100, new() { Atk("hit", 500) }));
            });
            w.Put("p1", "Hitter", "active"); w.Put("p2", "BigEx", "active"); w.Put("p2", "Fire", "bench");
            w.P1.Points = 1; w.P2.PointsConceded = 1;
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq("p1", w.S.WinnerId);
            Check.Eq(3, w.P1.Points);
        });

        yield return ("Knockout points: a card with a value below one is refused when the cards load", () =>
        {
            var bad = Mon("Zero", "fire", 50); Tamper.Set(bad.Pokemon!, "KnockoutPoints", 0);
            Check.Throws<InvalidDataException>(() => new CardDatabase().Add(bad));
        });

        yield return ("Knockout points: a card that does not set a value hashes as it did before the field existed", () =>
        {
            var json = System.Text.Json.JsonSerializer.Serialize(Mon("Plain", "fire", 50).Pokemon);
            Check.True(!json.Contains("KnockoutPoints"), "an unset value is not written, so card-database identities (and saves) are unchanged");
        });
    }
}
