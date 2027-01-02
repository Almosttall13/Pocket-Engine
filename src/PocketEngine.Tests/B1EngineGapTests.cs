using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Set Coverage - B1, Lane B step 1 (docs/cards/coverage/set-coverage-b1.md): the four small gaps, each played through real attacks on a board.
///   G1 `eventDamage` (Silcoon / Cascoon, Harden), G3 the `retreatCost` measure (Whimsicott ex, Grass Knot),
///   G4 `eventSourceStage` (Carracosta, Blocking Shell), G8 `boardSize` with `filter.hasAbility` (Honchkrow, Evil Admonition).
/// The cards are written from the PRINTED text. Each test has the case the text distinguishes (damage 40 and 50, a Basic and a Stage 1 attacker, ...).
/// </summary>
public static class B1EngineGapTests
{
    private const string Cards = """
    { "setId": "B1T", "setVersion": 1, "cards": [
      { "id": "T-1", "name": "Hitter", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [
          { "id": "h30", "name": { "en": "h30" }, "cost": [], "damage": 30, "effects": [], "text": {} },
          { "id": "h40", "name": { "en": "h40" }, "cost": [], "damage": 40, "effects": [], "text": {} },
          { "id": "h50", "name": { "en": "h50" }, "cost": [], "damage": 50, "effects": [], "text": {} } ], "abilities": [] } },
      { "id": "T-2", "name": "Hitter Two", "cardType": "pokemon", "pokemon": { "stage": "stage1", "evolvesFrom": "Hitter", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [
          { "id": "h50", "name": { "en": "h50" }, "cost": [], "damage": 50, "effects": [], "text": {} } ], "abilities": [] } },
      { "id": "T-3", "name": "Cocoon", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["grass"], "retreatCost": 1, "attacks": [
          { "id": "harden", "name": { "en": "Harden" }, "cost": [], "damage": 0, "text": {}, "effects": [
            { "type": "Reaction", "on": "damageIncoming", "target": "self", "duration": "opponentNextTurn",
              "condition": [ { "subject": "event", "check": "eventDamage", "operator": "<=", "value": 40 } ],
              "then": [ { "type": "ReduceDamage", "amount": "all" } ] } ] } ], "abilities": [] } },
      { "id": "T-4", "name": "Shell", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["water"], "retreatCost": 1, "attacks": [
          { "id": "block", "name": { "en": "Blocking Shell" }, "cost": [], "damage": 0, "text": {}, "effects": [
            { "type": "Reaction", "on": "damageIncoming", "target": "self", "duration": "opponentNextTurn",
              "condition": [ { "subject": "event", "check": "eventSourceStage", "value": "basic" } ],
              "then": [ { "type": "ReduceDamage", "amount": "all" } ] } ] } ], "abilities": [] } },
      { "id": "T-5", "name": "Knotter", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["grass"], "retreatCost": 1, "attacks": [
          { "id": "knot", "name": { "en": "Grass Knot" }, "cost": [], "damage": 30, "text": {}, "effects": [
            { "type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": { "subject": "activeOpponent", "count": "retreatCost" } } ] } ], "abilities": [] } },
      { "id": "T-6", "name": "Heavy", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 3, "attacks": [], "abilities": [] } },
      { "id": "T-7", "name": "Admonisher", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["darkness"], "retreatCost": 1, "attacks": [
          { "id": "evil", "name": { "en": "Evil Admonition" }, "cost": [], "damage": 0, "text": {}, "effects": [
            { "type": "VariableDamage", "target": "activeOpponent", "amount": 40, "per": { "subject": "opponent", "count": "boardSize", "filter": { "hasAbility": "true" } } } ] } ], "abilities": [] } },
      { "id": "T-9", "name": "Spiky", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [
          { "id": "s", "name": { "en": "Spikes" }, "usage": "passive", "text": {}, "effects": [
            { "type": "Reaction", "on": "damaged", "condition": [ { "subject": "event", "check": "eventDamage", "operator": ">=", "value": 40 } ],
              "then": [ { "type": "Damage", "amount": 20, "target": { "ref": "attacker", "of": "target" } } ] } ] } ] } },
      { "id": "T-10", "name": "Padding", "cardType": "trainer", "trainer": { "kind": "tool", "text": "-30 damage from attacks.",
          "effects": [ { "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -30, "duration": "permanent" } ] } },
      { "id": "T-11", "name": "Knockdown", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["fighting"], "retreatCost": 1, "attacks": [
          { "id": "before", "name": { "en": "Slapping Knockdown" }, "cost": [], "damage": 80, "text": {}, "effects": [
            { "type": "Discard", "beforeDamage": true, "target": { "query": { "entity": "tool", "zone": { "location": "attached", "attachedTo": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" } }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "all" } } } } ] },
          { "id": "after", "name": { "en": "Playful Knockdown" }, "cost": [], "damage": 80, "text": {}, "effects": [
            { "type": "Discard", "target": { "query": { "entity": "tool", "zone": { "location": "attached", "attachedTo": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" } }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "all" } } } } ] } ], "abilities": [] } },
      { "id": "T-12", "name": "Powder", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["grass"], "retreatCost": 1, "attacks": [
          { "id": "select", "name": { "en": "Select Powder" }, "cost": [], "damage": 30, "text": {}, "effects": [
            { "type": "Choose", "options": [
              { "id": "poison", "label": { "en": "Poisoned" }, "condition": [ { "subject": "attack", "check": "defenderKnockedOut", "negate": true } ], "effects": [ { "type": "ApplyStatus", "target": "activeOpponent", "status": "poisoned" } ] },
              { "id": "confuse", "label": { "en": "Confused" }, "condition": [ { "subject": "attack", "check": "defenderKnockedOut", "negate": true }, { "subject": "activeOpponent", "check": "status", "value": "confused", "negate": true } ], "effects": [ { "type": "ApplyStatus", "target": "activeOpponent", "status": "confused" } ] } ] } ] } ], "abilities": [] } },
      { "id": "T-8", "name": "Talent", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [
          { "id": "a", "name": { "en": "Talent" }, "usage": "passive", "text": {}, "effects": [ { "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": 0, "duration": "permanent" } ] } ] } }
    ] }
    """;

    private static World Table()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Cards);
        try { return new World(db => db.LoadSetFile(path)); } finally { File.Delete(path); }
    }

    private static CardInstance Place(World w, string owner, string name, bool active)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner);
        if (active) w.S.Player(owner).Active = c; else w.S.Player(owner).Bench.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static void Attack(World w, string player, string attack) => w.Engine.Act(new AttackAction(player, attack));
    private static void EndTurn(World w, string player) => w.Engine.Act(new EndTurnAction(player));

    public static void RegisterAll()
    {
        // ---- G1: Harden (Silcoon, Cascoon)
        Test("b1 G1 Harden: damage of 40 or less is prevented, 50 is not (the boundary is inclusive)", () =>
        {
            foreach (var (attack, expected) in new[] { ("h30", 0), ("h40", 0), ("h50", 50) })
            {
                var w = Table();
                var cocoon = Place(w, "p1", "Cocoon", true); Place(w, "p2", "Hitter", true);
                Attack(w, "p1", "harden"); // an attack ends the turn
                Attack(w, "p2", attack);
                Assert.Equal(expected, cocoon.Damage, $"{attack} against Harden");
            }
        });
        Test("b1 G1 Harden: it lasts only through the opponent's next turn", () =>
        {
            var w = Table();
            var cocoon = Place(w, "p1", "Cocoon", true); Place(w, "p2", "Hitter", true);
            Attack(w, "p1", "harden"); // an attack ends the turn: p2 is up
            EndTurn(w, "p2"); EndTurn(w, "p1");
            Attack(w, "p2", "h40");
            Assert.Equal(40, cocoon.Damage, "two turns later the hit lands");
        });
        Test("b1 G1 Harden: without it the same 40 lands", () =>
        {
            var w = Table();
            var cocoon = Place(w, "p1", "Cocoon", true); Place(w, "p2", "Hitter", true);
            EndTurn(w, "p1"); Attack(w, "p2", "h40");
            Assert.Equal(40, cocoon.Damage);
        });

        // ---- the same check on the `damaged` event (the C2 rumor Tool, R11: "if the holder takes at least N damage, it deals M back")
        Test("b1 G1 eventDamage on a `damaged` Reaction: 40 or more is answered, 30 is not", () =>
        {
            foreach (var (attack, back) in new[] { ("h30", 0), ("h40", 20), ("h50", 20) })
            {
                var w = Table();
                Place(w, "p1", "Spiky", true); var foe = Place(w, "p2", "Hitter", true);
                EndTurn(w, "p1"); Attack(w, "p2", attack);
                Assert.Equal(back, foe.Damage, $"{attack} against Spikes");
            }
        });

        // ---- G10: Slapping Knockdown (Hariyama, Starly, Rookidee, Corvisquire) vs Playful Knockdown (Purrloin)
        Test("b1 G10 \"Before doing damage, discard all Pokemon Tools\": the Tool no longer cuts the hit; without `beforeDamage` it still does", () =>
        {
            foreach (var (attack, expectedDamage) in new[] { ("before", 80), ("after", 50) })
            {
                var w = Table();
                Place(w, "p1", "Knockdown", true); var foe = Place(w, "p2", "Hitter", true);
                var tool = new CardInstance(w.Db.All().First(d => d.Name == "Padding").Key, "p2");
                foe.AttachedTools.Add(new CardRef(tool.InstanceId, tool.DefinitionKey)); w.Engine.RebaselineInvariants();
                Attack(w, "p1", attack);
                Assert.Equal(expectedDamage, foe.Damage, $"{attack}: the damage that landed");
                Assert.Equal(0, foe.AttachedTools.Count, $"{attack}: the Tool is gone either way");
                Assert.Equal(1, w.P2.Discard.Count(c => c.DefinitionKey == tool.DefinitionKey), $"{attack}: it went to its owner's discard pile");
            }
        });
        Test("b1 G10: with no Tool attached the attack still does its damage (nothing to discard is not a failure)", () =>
        {
            var w = Table();
            Place(w, "p1", "Knockdown", true); var foe = Place(w, "p2", "Hitter", true);
            Attack(w, "p1", "before");
            Assert.Equal(80, foe.Damage);
        });

        // ---- G2: Select Powder (Dustox): "Choose either Poisoned or Confused" in an attack
        Test("b1 G2 Select Powder: the damage lands, the player is asked, and the turn ends only after the answer", () =>
        {
            var w = Table();
            Place(w, "p1", "Powder", true); var foe = Place(w, "p2", "Hitter", true);
            Attack(w, "p1", "select");
            Assert.Equal(30, foe.Damage, "the attack's damage landed before the question");
            Assert.Equal("mode", w.S.PendingChoice?.Kind, "a mode question is open");
            Assert.Equal("p1", w.S.PendingChoice!.PlayerId, "the attacker answers");
            Assert.Equal(2, w.S.PendingChoice.Options!.Count, "both options on offer");
            Assert.Equal("p1", w.S.ActivePlayerId, "still the attacker's turn while the question is open");
            Assert.Equal(0, foe.StatusConditions.Count, "no condition yet");
        });
        Test("b1 G2 Select Powder: each pick gives exactly its Special Condition, then the turn passes", () =>
        {
            foreach (var (pick, expected) in new[] { ("poison", StatusCondition.Poisoned), ("confuse", StatusCondition.Confused) })
            {
                var w = Table();
                Place(w, "p1", "Powder", true); var foe = Place(w, "p2", "Hitter", true);
                Attack(w, "p1", "select");
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, pick)));
                Assert.True(foe.StatusConditions.SetEquals(new[] { expected }), $"{pick}: only {expected}");
                Assert.Equal("p2", w.S.ActivePlayerId, $"{pick}: the turn passed to the opponent");
                Assert.True(w.S.PendingChoice == null, $"{pick}: nothing left to answer");
            }
        });
        Test("b1 G2 Select Powder: an option whose condition fails is not offered, and one left is applied without a question", () =>
        {
            var w = Table();
            Place(w, "p1", "Powder", true); var foe = Place(w, "p2", "Hitter", true);
            foe.StatusConditions.Add(StatusCondition.Confused); w.Engine.RebaselineInvariants();
            Attack(w, "p1", "select");
            Assert.True(w.S.PendingChoice == null, "no question: Confused is not on offer, Poisoned is the only one");
            Assert.True(foe.StatusConditions.Contains(StatusCondition.Poisoned), "Poisoned applied");
            Assert.Equal("p2", w.S.ActivePlayerId, "turn passed");
        });
        Test("b1 G2 Select Powder: saved while the question is open, loading and answering gives the same game as not pausing", () =>
        {
            var w = Table();
            Place(w, "p1", "Powder", true); Place(w, "p2", "Hitter", true);
            Attack(w, "p1", "select");
            var save = w.Engine.Save();
            void Finish(World x) => x.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(x.S.PendingChoice!.ContextId, "confuse")));
            Finish(w); var straight = w.Engine.Save();
            w.Engine.Load(save); Finish(w);
            Assert.Equal(straight, w.Engine.Save(), "same game after save, load and answer");
        });
        Test("b1 G2 Select Powder: when the attack Knocks the Defending Pokemon Out there is nothing to affect, so the attacker is not asked; the promotion still is", () =>
        {
            var w = Table();
            Place(w, "p1", "Powder", true); var foe = Place(w, "p2", "Hitter", true); var bench = Place(w, "p2", "Hitter", false); Place(w, "p2", "Hitter", false);
            foe.Damage = 290; w.Engine.RebaselineInvariants();
            Attack(w, "p1", "select");
            Assert.Equal("select", w.S.PendingChoice?.Kind, "the defender is asked who promotes");
            Assert.Equal("p2", w.S.PendingChoice!.PlayerId, "p2 promotes");
            var q = w.S.PendingChoice;
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForSelected(q.ContextId, new[] { new Candidate(q.Candidates!.First().Id) })));
            Assert.True(w.S.PendingChoice == null, "no mode question: both options need a Defending Pokemon that is still there");
            Assert.Equal(1, w.S.Player("p1").Points, "the point was scored");
            Assert.Equal(0, w.S.Player("p2").Active!.StatusConditions.Count, "the Pokemon that came in is not affected (the Defending Pokemon was the one Knocked Out)");
            Assert.Equal("p2", w.S.ActivePlayerId, "turn passed");
        });
        Test("b1 G2: Choose in an attack must be the last effect, and an option may not hold damage that belongs inside the hit", () =>
        {
            static string Refusal(string afterChoose, string optionEffect, bool inAbility = false)
            {
                string choose = "{ \"type\": \"Choose\", \"options\": [ { \"id\": \"a\", \"label\": { \"en\": \"A\" }, \"effects\": [ " + optionEffect + " ] }, { \"id\": \"b\", \"label\": { \"en\": \"B\" }, \"effects\": [ { \"type\": \"ApplyStatus\", \"target\": \"activeOpponent\", \"status\": \"confused\" } ] } ] }";
                string effects = choose + afterChoose;
                string body = inAbility
                    ? "\"attacks\": [], \"abilities\": [ { \"id\": \"x\", \"name\": { \"en\": \"X\" }, \"usage\": \"onceEachTurn\", \"text\": {}, \"effects\": [ " + effects + " ] } ]"
                    : "\"attacks\": [ { \"id\": \"x\", \"name\": { \"en\": \"X\" }, \"cost\": [], \"damage\": 10, \"text\": {}, \"effects\": [ " + effects + " ] } ], \"abilities\": []";
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"B1U\", \"setVersion\": 1, \"cards\": [ { \"id\": \"U-1\", \"name\": \"U\", \"cardType\": \"pokemon\", \"pokemon\": { \"stage\": \"basic\", \"hp\": 60, \"types\": [\"colorless\"], \"retreatCost\": 1, " + body + " } } ] }");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            const string poison = "{ \"type\": \"ApplyStatus\", \"target\": \"activeOpponent\", \"status\": \"poisoned\" }";
            Assert.Equal("", Refusal("", poison), "the last effect of an attack loads");
            Assert.True(Refusal(", { \"type\": \"Draw\", \"amount\": 1 }", poison).Contains("LAST"), "an effect after the Choose is refused");
            Assert.Equal("", Refusal("", poison, inAbility: true), "so does the last effect of an Ability the player uses (Unown's CHECK)");
            Assert.True(Refusal(", { \"type\": \"Draw\", \"amount\": 1 }", poison, inAbility: true).Contains("LAST"), "and only the last one");
            var bonus = Refusal("", "{ \"type\": \"VariableDamage\", \"target\": \"activeOpponent\", \"amount\": 10, \"per\": { \"subject\": \"self\", \"count\": \"energyAttached\" } }");
            Assert.True(bonus.Contains("runs before or inside the attack's damage"), "a damage bonus in an option is refused: " + bonus);
        });

        // ---- G4: Blocking Shell (Carracosta)
        Test("b1 G4 Blocking Shell: damage from a Basic attacker is prevented, from a Stage 1 it is not", () =>
        {
            var w = Table();
            var shell = Place(w, "p1", "Shell", true); Place(w, "p2", "Hitter", true);
            Attack(w, "p1", "block"); Attack(w, "p2", "h50");
            Assert.Equal(0, shell.Damage, "a Basic attacker");
            var w2 = Table();
            var shell2 = Place(w2, "p1", "Shell", true); Place(w2, "p2", "Hitter Two", true);
            Attack(w2, "p1", "block"); Attack(w2, "p2", "h50");
            Assert.Equal(50, shell2.Damage, "a Stage 1 attacker");
        });

        // ---- G3: Grass Knot (Whimsicott ex)
        Test("b1 G3 Grass Knot: 30 more for each Energy in the Defending Pokemon's Retreat Cost", () =>
        {
            var w = Table();
            Place(w, "p1", "Knotter", true); var heavy = Place(w, "p2", "Heavy", true);
            Attack(w, "p1", "knot");
            Assert.Equal(30 + 3 * 30, heavy.Damage, "Retreat Cost 3");
            var w2 = Table();
            Place(w2, "p1", "Knotter", true); var light = Place(w2, "p2", "Hitter", true);
            Attack(w2, "p1", "knot");
            Assert.Equal(30 + 30, light.Damage, "Retreat Cost 1");
        });
        // ---- G8: Evil Admonition (Honchkrow)
        Test("b1 G8 Evil Admonition: 40 for each of the opponent's Pokemon in play that has an Ability (Active and Bench)", () =>
        {
            var w = Table();
            Place(w, "p1", "Admonisher", true);
            var foe = Place(w, "p2", "Talent", true); Place(w, "p2", "Talent", false); Place(w, "p2", "Hitter", false);
            Attack(w, "p1", "evil");
            Assert.Equal(80, foe.Damage, "two of three have an Ability");
        });
        Test("b1 G8 Evil Admonition: none with an Ability, no damage; only the opponent's Pokemon count", () =>
        {
            var w = Table();
            Place(w, "p1", "Admonisher", true); Place(w, "p1", "Talent", false);
            var foe = Place(w, "p2", "Hitter", true);
            Attack(w, "p1", "evil");
            Assert.Equal(0, foe.Damage, "your own Ability does not count");
        });
        Test("b1 G8: `hasAbility` must be written \"true\" (\"false\" would count the same Pokemon)", () =>
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path, Cards.Replace("\"hasAbility\": \"true\"", "\"hasAbility\": \"false\""));
            string? error = null;
            try { new CardDatabase().LoadSetFile(path); } catch (Exception ex) { error = ex.Message; }
            finally { File.Delete(path); }
            Assert.True(error != null && error.Contains("hasAbility"), $"expected a refusal naming hasAbility, got: {error ?? "nothing"}");
        });
    }
}
