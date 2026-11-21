using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// What happened earlier in the game, asked of a card (docs/examples/history-counters.json): Knock Outs suffered, points the opponent gained last turn, how often an attack was used, whether a
/// Pokemon evolved or was hit last turn, and "the first time this Pokemon attacks". Turn numbers are global: the opponent's last turn is N-1, your own last turn is N-2.
/// </summary>
public static class HistoryCounterTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "history-counters.json")));
    private static CardInstance Make(World w, string owner, string name) => new(w.Db.All().First(d => d.Name == name).Key, owner);
    private static CardInstance Place(World w, string owner, string name, string zone)
    {
        var c = Make(w, owner, name);
        var p = w.S.Player(owner);
        if (zone == "active") p.Active = c; else p.Bench.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static (World, CardInstance, CardInstance) Duel(string mine)
    {
        var w = Table();
        var me = Place(w, "p1", mine, "active");
        var foe = Place(w, "p2", "Plain Target", "active");
        return (w, me, foe);
    }
    private static int Hit(World w, CardInstance foe, string attack) { w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; var turn = w.S.TurnNumber; foe.Damage = 0; w.Engine.Act(new AttackAction("p1", attack)); var dealt = foe.Damage; w.S.TurnNumber = turn; return dealt; }
    private static string TryLoad(string abilityOrAttack)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "weakness": "water", "retreatCost": 1, {{abilityOrAttack}} } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }
    private static string Atk(string effect) => $$"""
        "abilities": [], "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": 10, "effects": [ {{effect}} ], "text": { "en": "x" } } ]
        """;

    public static void RegisterAll()
    {
        Test("history: the example file loads", () => { Table(); });

        Test("history (Kingambit): a Knock Out of your Pokemon is counted, and the count scales the attack", () =>
        {
            var (w, me, foe) = Duel("Kingly Blade");
            var d0 = Hit(w, foe, "blade");
            w.S.Player("p1").KnockedOutCount = 2;
            var d2 = Hit(w, foe, "blade");
            Assert.Equal(80, d2 - d0, "40 more per Pokemon Knocked Out");
        });

        Test("history: a real Knock Out raises the count, and it survives a save and load", () =>
        {
            var (w, me, foe) = Duel("Kingly Blade");
            Place(w, "p1", "Plain Target", "bench");
            ((IEffectHost)w.Engine).ApplyDamage("p1", me.InstanceId, 500, foe.InstanceId, fromAttack: true);
            Assert.Equal(1, w.S.Player("p1").KnockedOutCount, "counted at the Knock Out");
            Assert.Equal(1, w.S.Player("p1").KnockedOutByAttackTypes.Count, "its type is remembered for this turn");
            var save = w.Engine.Save();
            w.Engine.Load(save);
            Assert.Equal(1, w.S.Player("p1").KnockedOutCount, "kept through save and load");
        });

        Test("history (Basculegion): points the opponent gained last turn", () =>
        {
            var (w, _, foe) = Duel("Point Fang");
            Assert.Equal(0, Hit(w, foe, "fang"), "nothing gained");
            var p2 = w.S.Player("p2");
            p2.PointsGainedTurn = w.S.TurnNumber - 1; p2.PointsGainedOnThatTurn = 2;
            Assert.Equal(100, Hit(w, foe, "fang"), "50 per point gained during the opponent's last turn");
            p2.PointsGainedTurn = w.S.TurnNumber - 3;
            Assert.Equal(0, Hit(w, foe, "fang"), "an older gain does not count");
        });

        Test("history (Alcremie / Sweets Relay): how many times an attack was used, and used last turn", () =>
        {
            var (w, me, foe) = Duel("Sweets Cherubi");
            Assert.Equal(10, Hit(w, foe, "relay"), "no use last turn: no bonus");
            var p1 = w.S.Player("p1");
            Assert.Equal(1, p1.AttackUseTurns["sweets relay"].Count, "recorded by name");
            w.S.TurnNumber += 2; // your next turn
            Assert.Equal(30, Hit(w, foe, "relay"), "it was used on your last turn: +20");
            w.S.TurnNumber += 4;
            Assert.Equal(10, Hit(w, foe, "relay"), "not used on the turn before: no bonus");

            var (w2, _, foe2) = Duel("Sweet Tower");
            w2.S.Player("p1").AttackUseTurns["sweets relay"] = new List<int> { 1, 3, 5 };
            Assert.Equal(120, Hit(w2, foe2, "tower"), "40 per use");
        });

        Test("history (Zarude): a Knock Out last turn, optionally of a given type", () =>
        {
            var (w, _, foe) = Duel("Zarude Dark");
            var p1 = w.S.Player("p1");
            Assert.Equal(30, Hit(w, foe, "rage"), "none Knocked Out");
            p1.KnockedOutByAttackOnTurn = w.S.TurnNumber - 1; p1.KnockedOutByAttackTypes = new List<string> { "fire" };
            Assert.Equal(30, Hit(w, foe, "rage"), "a Fire Pokemon was Knocked Out, not a Darkness one");
            p1.KnockedOutByAttackTypes = new List<string> { "fire", "darkness" };
            Assert.Equal(110, Hit(w, foe, "rage"), "a Darkness Pokemon was: +80");
            p1.KnockedOutByAttackOnTurn = w.S.TurnNumber - 3;
            Assert.Equal(30, Hit(w, foe, "rage"), "too long ago");
        });

        Test("history (Wobbuffet): damaged by an attack last turn while Active - not while Benched", () =>
        {
            var (w, me, foe) = Duel("Wobbly Wobbler");
            Assert.Equal(10, Hit(w, foe, "counter"));
            w.S.TurnNumber += 1; // the opponent's turn
            ((IEffectHost)w.Engine).ApplyDamage("p1", me.InstanceId, 10, foe.InstanceId, fromAttack: true);
            Assert.Equal(me.InstanceId == w.S.Player("p1").Active?.InstanceId, true);
            w.S.TurnNumber += 1; // your turn again
            Assert.Equal(60, Hit(w, foe, "counter"), "hit during the opponent's last turn: +50");

            var (w2, me2, foe2) = Duel("Wobbly Wobbler");
            var p1 = w2.S.Player("p1"); p1.Active = Make(w2, "p1", "Plain Target"); p1.Bench.Add(me2); w2.Engine.RebaselineInvariants();
            ((IEffectHost)w2.Engine).ApplyDamage("p1", me2.InstanceId, 10, foe2.InstanceId, fromAttack: true);
            Assert.Equal(null, me2.DamagedByAttackOnTurn, "a Benched Pokemon is not 'in the Active Spot'");
        });

        Test("history (Politoed): evolved this turn, with and without a named pre-evolution", () =>
        {
            var w = Table();
            var basic = Place(w, "p1", "Poliwag Pup", "active");
            Place(w, "p2", "Plain Target", "active");
            var foe = w.S.Player("p2").Active!;
            var host = (IEffectHost)w.Engine;
            host.EvolveInPlace(basic, Make(w, "p1", "Poliwhirl Cub"), fromEffect: false);
            Assert.Equal(10 + 20 + 20, Hit(w, foe, "splash"), "evolved this turn: +20 (and the foe's Water weakness: +20)");
            w.S.TurnNumber += 2;
            Assert.Equal(10 + 20, Hit(w, foe, "splash"), "evolved last turn: no bonus");
            w.S.TurnNumber += 2; basic.TurnEvolved = 0;
            host.EvolveInPlace(basic, Make(w, "p1", "Politoed King"), fromEffect: false);
            Assert.Equal(10 + 50 + 20, Hit(w, foe, "croak"), "evolved from a Poliwhirl Cub this turn: +50");
        });

        Test("history (Iron Bundle): the first attack since coming into play, and the count resets on leaving play", () =>
        {
            var (w, me, foe) = Duel("Iron Bundle");
            Assert.Equal(10 + 20 + 20, Hit(w, foe, "rush"), "first attack: +20");
            Assert.Equal(1, me.AttacksUsed);
            Assert.Equal(10 + 20, Hit(w, foe, "rush"), "second attack: no bonus");
            me.ResetOnLeavingPlay();
            Assert.Equal(0, me.AttacksUsed, "back in the hand it starts over");
        });

        Test("history: the loader refuses what cannot work", () =>
        {
            Assert.True(TryLoad(Atk("""{ "type": "VariableDamage", "target": "self", "amount": 10, "per": { "subject": "player", "count": "attackUses:" } }""")) != "", "an attack name is required");
            Assert.True(TryLoad(Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 10, "duration": "instant", "condition": [ { "subject": "player", "check": "usedAttackLastTurn" } ] }""")) != "", "usedAttackLastTurn needs names");
            Assert.True(TryLoad(Atk("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 10, "duration": "instant", "condition": [ { "subject": "player", "check": "usedAttackLastTurn", "value": ["Anything"] } ] }""")) == "", "a named attack is fine");
        });

        Test("history: a game with nothing recorded saves exactly as before", () =>
        {
            var (w, _, _) = Duel("Kingly Blade");
            var json = w.Engine.Save();
            foreach (var f in new[] { "AttacksUsed", "DamagedByAttackOnTurn", "KnockedOutByAttackTypes", "KnockedOutCount", "PointsGainedTurn", "PointsGainedOnThatTurn", "AttackUseTurns" })
                Assert.True(!json.Contains("\"" + f + "\""), f + " is not written while empty");
        });
    }
}
