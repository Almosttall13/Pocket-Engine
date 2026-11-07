using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>Retreating from a full Bench, and the turn limit (`turn.maxTurns`) where it meets an attack and a save.</summary>
public static class TurnLimitAndRetreatTests
{
    private static AttackDefinition Hit(string id, int damage) => new() { Id = id, Cost = new(), Damage = damage, Effects = new() };

    private static CardDefinition Retreater(string name, int retreatCost) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "fire" }, RetreatCost = retreatCost },
    };

    /// <summary>The table for the turn-limit tests: p1's Striker (a free 50-damage hit) against p2's `foe`. The fixture starts at turn 3 with p1 to act.</summary>
    private static World Duel(int maxTurns, string foe = "Frail", bool foeBench = false)
    {
        var w = new World(db => db.Add(Mon("Striker", "fire", 100, new() { Hit("hit", 50) })), rules: r => r.Turn.MaxTurns = maxTurns);
        w.Put("p1", "Striker", "active");
        w.Put("p2", foe, "active");
        if (foeBench) w.Put("p2", "Fire", "bench");
        return w;
    }

    private static World Duel(Action<Ruleset> rules)
    {
        var w = new World(db => db.Add(Mon("Striker", "fire", 100, new() { Hit("hit", 50) })), rules: rules);
        w.Put("p1", "Striker", "active"); w.Put("p2", "Frail", "active"); w.Put("p2", "Fire", "bench");
        return w;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Retreat: with a full Bench the Active swaps with the chosen Benched Pokemon - the Bench stays full, and nothing says it is full", () =>
        {
            var w = new World(db => { db.Add(Retreater("Walker", 0)); }, rules: null);
            var active = w.Put("p1", "Walker", "active");
            var bench = new[] { w.Put("p1", "Fire", "bench"), w.Put("p1", "Water", "bench"), w.Put("p1", "Grass", "bench") };
            w.Put("p2", "Fire", "active");
            Check.Eq(World.LoadRuleset().Board.BenchSize, w.P1.Bench.Count);
            Check.True(w.Engine.WouldAdmit(new RetreatAction("p1", bench[1].InstanceId, Array.Empty<string>()), out var why), why);

            w.Engine.Act(new RetreatAction("p1", bench[1].InstanceId, Array.Empty<string>()));
            Check.Eq(bench[1].InstanceId, w.P1.Active!.InstanceId);
            Check.Eq(World.LoadRuleset().Board.BenchSize, w.P1.Bench.Count);
            Check.True(w.P1.Bench.Any(c => c.InstanceId == active.InstanceId), "the old Active is on the Bench");
            Check.True(w.P1.Bench.All(c => c.InstanceId != bench[1].InstanceId), "the new Active is no longer on it");
            Check.Eq(1, w.Log("RetreatDeclared").Count());
        });

        yield return ("Retreat: from a full Bench the retreat cost is still paid exactly, into the Energy Discard Pile - a wrong payment is refused and changes nothing", () =>
        {
            var w = new World(db => { db.Add(Retreater("Heavy", 1)); }, rules: null);
            var active = w.Put("p1", "Heavy", "active", "fire", "fire");
            var bench = new[] { w.Put("p1", "Fire", "bench"), w.Put("p1", "Water", "bench"), w.Put("p1", "Grass", "bench") };
            w.Put("p2", "Fire", "active");
            Check.False(w.Engine.WouldAdmit(new RetreatAction("p1", bench[0].InstanceId, Array.Empty<string>()), out _), "no Energy discarded: the cost is not paid");
            Check.False(w.Engine.WouldAdmit(new RetreatAction("p1", bench[0].InstanceId, new[] { "fire", "fire" }), out _), "too much Energy discarded");
            Check.Eq(2, active.AttachedEnergy.Count);
            w.Engine.Act(new RetreatAction("p1", bench[0].InstanceId, new[] { "fire" }));
            Check.Eq(1, active.AttachedEnergy.Count);
            Check.Eq(1, w.P1.EnergyDiscard.Count);
            Check.Eq(3, w.P1.Bench.Count);
            Check.False(w.Engine.WouldAdmit(new RetreatAction("p1", w.P1.Bench[0].InstanceId, Array.Empty<string>()), out _), "one retreat a turn");
        });

        yield return ("Turn limit: an attack on the last turn that wins by points is a win, not a draw", () =>
        {
            var w = Duel(3, foeBench: true); // turn 3 is the last turn; p2 keeps a Benched Pokemon, so only the point decides it
            w.P1.Points = 2; w.P2.PointsConceded = 2;
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "hit")); // Frail (10 HP) is Knocked Out: the third point
            Check.Eq(GameStatus.Finished, w.S.Status);
            Check.Eq("p1", w.S.WinnerId);
            Check.False(w.S.IsDraw, "a win");
            Check.Eq(WinReason.Points, w.S.WinReason);
            Check.Eq(1, w.Log("GameEnded").Count());
        });

        yield return ("Turn limit: an attack on the last turn that leaves the opponent without a Pokemon is a win too", () =>
        {
            var w = Duel(3); // Frail is alone: no Pokemon to promote
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq("p1", w.S.WinnerId);
            Check.Eq(WinReason.NoPokemonToPromote, w.S.WinReason);
            Check.False(w.S.IsDraw, "a win");
        });

        yield return ("Turn limit: an attack on the last turn that does not decide the game ends it as a draw, once, with the attack's damage kept", () =>
        {
            var w = Duel(3, foe: "Big");
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(GameStatus.Finished, w.S.Status);
            Check.True(w.S.IsDraw, "nobody won");
            Check.Eq(WinReason.TurnLimit, w.S.WinReason);
            Check.Eq(50, w.P2.Active!.Damage);
            Check.Eq(1, w.Log("GameEnded").Count());
        });

        yield return ("Turn limit: the same attack one turn earlier is just an attack - the game goes on to the last turn", () =>
        {
            var w = Duel(4, foe: "Big");
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(GameStatus.InProgress, w.S.Status);
            Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("Turn limit and save: a game saved before the last turn and loaded elsewhere ends in the same draw as the one that was never interrupted", () =>
        {
            var straight = Duel(r => r.Turn.MaxTurns = 4);
            var saved = Duel(r => r.Turn.MaxTurns = 4);
            saved.Engine.Act(new EndTurnAction("p1")); // turn 4 is the last
            var save = saved.Engine.Save();
            straight.Engine.Act(new EndTurnAction("p1"));

            var resumed = Duel(r => r.Turn.MaxTurns = 4);
            resumed.Engine.Load(save);
            Check.Eq(GameStatus.InProgress, resumed.S.Status);
            Check.Eq(4, resumed.S.TurnNumber);
            straight.Engine.Act(new EndTurnAction("p2"));
            resumed.Engine.Act(new EndTurnAction("p2"));
            Check.Eq(GameStatus.Finished, resumed.S.Status);
            Check.True(resumed.S.IsDraw, "a draw");
            Check.Eq(WinReason.TurnLimit, resumed.S.WinReason);
            Check.Eq(straight.S.TurnNumber, resumed.S.TurnNumber);
            Check.Eq(straight.Engine.Save(), resumed.Engine.Save());
        });

        yield return ("Turn limit and save: a game that ended on the limit saves and loads as finished - and accepts no more actions", () =>
        {
            var w = Duel(3, foe: "Big");
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.True(w.S.IsDraw, "ended on the limit");
            var other = Duel(r => r.Turn.MaxTurns = 3);
            other.Engine.Load(w.Engine.Save()); // loading checks the invariants, among them 'a draw by the turn limit needs the limit to have been reached'
            Check.Eq(GameStatus.Finished, other.S.Status);
            Check.Eq(WinReason.TurnLimit, other.S.WinReason);
            Check.False(other.Engine.WouldAdmit(new EndTurnAction(other.S.ActivePlayerId ?? "p1"), out _), "a finished game accepts nothing");
        });

        yield return ("Turn limit and save: a save is only for the ruleset it was played under - a limit that differs, or none, is refused", () =>
        {
            var limited = Duel(r => r.Turn.MaxTurns = 4);
            var save = limited.Engine.Save();
            Check.Throws<SaveIncompatibleException>(() => Duel(r => r.Turn.MaxTurns = 5).Engine.Load(save));
            Check.Throws<SaveIncompatibleException>(() => Duel(r => r.Turn.MaxTurns = null).Engine.Load(save));
        });
    }
}
