using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Dual-type Pokemon (Dual Fusion: Mega Mewtwo X ex is Psychic/Fighting, Mega Greninja ex is Water/Darkness), docs/examples/dual-fusion.json. A Pokemon's `types` is a list; this pins what each
/// rule does with a second type. Energy is NOT affected: the Energy Zone draws from the deck's own Energy types (data/decks), so a dual-type Pokemon needs no extra Energy type.
/// </summary>
public static class C1DualTypeTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    private static CardInstance Place(World w, string owner, string name, string zone = "active")
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner);
        var p = w.S.Player(owner);
        if (zone == "active") p.Active = c; else p.Bench.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static int Hit(World w, CardInstance foe, string attack)
    {
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        var turn = w.S.TurnNumber; foe.Damage = 0;
        w.Engine.Act(new AttackAction("p1", attack));
        var dealt = foe.Damage; w.S.TurnNumber = turn; return dealt;
    }
    private static int HitWithDefender(string defender, string attack)
    {
        var w = Table();
        Place(w, "p1", "Dual Duelist");
        var foe = Place(w, "p2", defender);
        return Hit(w, foe, attack);
    }

    public static void RegisterAll()
    {
        Test("dual type: the example file loads, and both types are on the card", () =>
        {
            var w = Table();
            var duelist = w.Db.All().First(d => d.Name == "Dual Duelist");
            Check.Seq(new[] { "water", "darkness" }, duelist.Pokemon!.Types);
        });

        Test("dual type: weakness applies through the FIRST type", () =>
            Assert.Equal(20 + 20, HitWithDefender("Weak To Water", "strike"), "20 + 20 weakness"));

        Test("dual type: weakness applies through the SECOND type", () =>
            Assert.Equal(20 + 20, HitWithDefender("Weak To Darkness", "strike"), "20 + 20 weakness"));

        Test("dual type: no weakness bonus when neither type matches, and it is never applied twice", () =>
        {
            Assert.Equal(20, HitWithDefender("Weak To Fire", "strike"), "a Fire weakness is not hit by Water/Darkness");
            var w = Table();
            Place(w, "p1", "Dual Duelist");
            var foe = Place(w, "p2", "Weak To Water");
            Assert.Equal(40, Hit(w, foe, "strike"), "one weakness bonus");
        });

        Test("dual type: the `type` check matches either type, and not a third", () =>
        {
            Assert.Equal(20 + 30, HitWithDefender("Mono Water", "dark-boost"), "the Darkness check passes on the second type (a Water-only defender has no weakness)");
        });

        Test("dual type: a Darkness-or-Water boost fires for each type, a Fire boost does not", () =>
        {
            Assert.Equal(20 + 30, HitWithDefender("Weak To Fire", "dark-boost"), "second type matches");
            Assert.Equal(20 + 40, HitWithDefender("Weak To Fire", "water-boost"), "first type matches");
            Assert.Equal(20, HitWithDefender("Weak To Fire", "fire-boost"), "neither matches");
        });

        Test("dual type: a Knock Out remembers BOTH types of the Pokemon (Zarude-style history)", () =>
        {
            var w = Table();
            var duelist = Place(w, "p1", "Dual Duelist");
            Place(w, "p1", "Mono Water", "bench");
            var foe = Place(w, "p2", "Mono Water");
            ((IEffectHost)w.Engine).ApplyDamage("p1", duelist.InstanceId, 900, foe.InstanceId, fromAttack: true);
            var types = w.S.Player("p1").KnockedOutByAttackTypes;
            Check.True(types.Contains("water") && types.Contains("darkness"), "both types recorded: " + string.Join(",", types));
        });

        Test("dual type: a game with a dual-type Pokemon saves and loads unchanged", () =>
        {
            var w = Table();
            var duelist = Place(w, "p1", "Dual Duelist");
            Place(w, "p2", "Weak To Water");
            var save = w.Engine.Save();
            w.Engine.Load(save);
            Check.Seq(new[] { "water", "darkness" }, w.Db.All().First(d => d.Name == "Dual Duelist").Pokemon!.Types);
            Check.Eq(duelist.InstanceId, w.S.Player("p1").Active!.InstanceId, "same Active after a round trip");
        });
    }
}
