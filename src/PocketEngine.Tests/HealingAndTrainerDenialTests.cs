using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Denial kinds `healing` (Claydol's Heal Block), `tool` and `stadium` (Flutter Mane ex's Spellbinding Start), Set Coverage - Round 3, gap G4.</summary>
public static class HealingAndTrainerDenialTests
{
    private static string Pokemon(string name, string attacks, string abilities = "") =>
        $$"""{ "id": "{{name}}", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 200, "types": ["colorless"], "retreatCost": 1, "attacks": [ {{attacks}} ], "abilities": [ {{abilities}} ] } }""";

    private static string Attack(string effects) => $$"""{ "id": "a", "name": { "en": "A" }, "cost": [], "damage": 0, "effects": [ {{effects}} ], "text": {} }""";

    private const string HealBlock = """{ "id": "hb", "name": { "en": "Heal Block" }, "usage": "passive", "effects": [ { "type": "Denial", "deny": "healing", "binding": "global" } ], "text": {} }""";

    private static string Trainer(string name, string kind) =>
        $$"""{ "id": "{{name}}", "name": "{{name}}", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [], "text": {} } }""";

    private static World Table(params string[] cards)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{string.Join(", ", cards)}} ] }""");
        try { return new World(db => db.LoadSetFile(path)); } finally { File.Delete(path); }
    }

    private static CardInstance Make(World w, string name, string owner) => new(w.Db.All().First(d => d.Name == name).Key, owner);

    private static string? Load(string card)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{card}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static int HealedTo(bool claydolOn, string? side, string healEffect)
    {
        var w = Table(Pokemon("Healer", Attack(healEffect)), Pokemon("Claydol", "", HealBlock));
        var me = Make(w, "Healer", "p1"); me.Damage = 50;
        w.P1.Active = me; w.P2.Active = Make(w, "Healer", "p2");
        if (claydolOn) (side == "p1" ? w.P1 : w.P2).Bench.Add(Make(w, "Claydol", side!));
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", "a"));
        return me.Damage;
    }

    public static void RegisterAll()
    {
        Test("healing denial (Claydol): a Heal does nothing while Claydol is in play, on either side, and works again once it is gone", () =>
        {
            const string heal = """{ "type": "Heal", "target": "self", "amount": 30 }""";
            Assert.Equal(20, HealedTo(false, null, heal), "no Claydol: healed");
            Assert.Equal(50, HealedTo(true, "p2", heal), "the opponent's Claydol blocks it");
            Assert.Equal(50, HealedTo(true, "p1", heal), "your own Claydol blocks it too");
        });

        Test("healing denial: also stops the multi-target Heal", () =>
        {
            const string heal = """{ "type": "Heal", "target": "allSelf", "amount": 30 }""";
            Assert.Equal(20, HealedTo(false, null, heal), "no Claydol: healed");
            Assert.Equal(50, HealedTo(true, "p2", heal), "blocked");
        });

        Test("tool and stadium denial: Flutter Mane ex's attack removes Tool and Stadium cards from the opponent's legal actions for their next turn only", () =>
        {
            string D(string k) => $$"""{ "type": "Denial", "deny": "{{k}}", "target": "allOpponent", "duration": "opponentNextTurn" }""";
            var w = Table(Pokemon("Hexer", Attack(string.Join(", ", new[] { "item", "supporter", "tool", "stadium" }.Select(D)))),
                          Trainer("Gadget", "item"), Trainer("Helper", "supporter"), Trainer("Gear", "tool"), Trainer("Arena", "stadium"));
            w.P1.Active = Make(w, "Hexer", "p1"); w.P2.Active = Make(w, "Hexer", "p2");
            var hand = new[] { "Gadget", "Helper", "Gear", "Arena" }.Select(n => Make(w, n, "p2")).ToList();
            w.P2.Hand.AddRange(hand);
            w.Engine.RebaselineInvariants();
            List<string> Offered() => w.Engine.GenerateLegalActions(w.S, "p2").OfType<PlayTrainerAction>().Select(a => a.HandCardInstanceId).Distinct().ToList();
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new AttackAction("p1", "a"));
            Assert.Equal("p2", w.S.ActivePlayerId, "setup: it is p2's turn");
            Assert.Equal(0, Offered().Count, "nothing from hand is offered");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p2", hand[2].InstanceId)));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p2", hand[3].InstanceId)));
            w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1"));
            Assert.True(Offered().Count > 0, "the turn after, Trainers are offered again");
        });

        Test("healing, tool and stadium denial load; healing is Pokemon-bound (a player target is refused)", () =>
        {
            Assert.True(Load(Pokemon("Q", "", HealBlock)) == null, "Claydol's shape loads");
            Assert.True(Load(Pokemon("Q", Attack("""{ "type": "Denial", "deny": "tool", "target": "allOpponent", "duration": "opponentNextTurn" }"""))) == null, "tool loads");
            Assert.True(Load(Pokemon("Q", Attack("""{ "type": "Denial", "deny": "stadium", "target": "allOpponent", "duration": "opponentNextTurn" }"""))) == null, "stadium loads");
            Assert.True(Load(Pokemon("Q", "", HealBlock.Replace("\"binding\": \"global\"", "\"target\": \"allOpponent\", \"binding\": \"global\""))) != null, "a passive healing denial with a player target is refused");
        });
    }
}
