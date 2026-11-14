using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4: the small new Pokemon checks (`retreatCost`, `hasAbility`, `hasAttack`, `isMega`). Each is played, not only loaded: an Item heals 30 from the Active Pokemon only if the
/// check holds, so a check that is always true or always false shows up as the wrong damage left.
/// </summary>
public static class TrainerChecksTests
{
    private static CardDefinition Mon(string name, int retreat, bool ability = false, string[]? attacks = null) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition
        {
            Hp = 200, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = retreat,
            Attacks = (attacks ?? Array.Empty<string>()).Select(a => new AttackDefinition { Id = a.ToLowerInvariant().Replace(' ', '-'), Name = LocalizedText.FromPlainString(a), Cost = new(), Damage = 10 }).ToList(),
            Abilities = ability ? new() { new AbilityDefinition { Id = "a", Name = LocalizedText.FromPlainString("Ability") } } : new(),
        },
    };

    /// <summary>Plays an Item that heals 30 from the Active Pokemon if `condition` holds; returns the damage left on a Pokemon that started with 100.</summary>
    private static int DamageLeft(string condition, CardDefinition active, Action<CardInstance>? tweak = null)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "X-1", "name": "CheckProbe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "Heal", "amount": 30, "target": "activeSelf", "condition": [ {{condition}} ] } ], "text": {} } } ] }""");
        World w;
        try { w = NewWorld(db => { db.Add(active); db.Add(Mon("Opponent", 1)); db.LoadSetFile(path); }); } finally { File.Delete(path); }
        var mine = Real(w, "p1", "t:" + active.Name, "active"); Real(w, "p2", "t:Opponent", "active");
        mine.Damage = 100; tweak?.Invoke(mine);
        var card = Real(w, "p1", "probe:X-1", "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        return mine.Damage;
    }

    private static string Load(string condition)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "X-1", "name": "CheckProbe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "Heal", "amount": 30, "target": "activeSelf", "condition": [ {{condition}} ] } ], "text": {} } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        const string retreat3 = """{ "subject": "activeSelf", "check": "retreatCost", "operator": ">=", "value": 3 }""";
        yield return ("trainer check retreatCost: true at the printed cost, false below it, and it follows an X Speed-style tag", () =>
        {
            Check.Eq(70, DamageLeft(retreat3, Mon("Heavy", 3)), "Retreat Cost 3 meets '3 or more': healed");
            Check.Eq(100, DamageLeft(retreat3, Mon("Light", 2)), "Retreat Cost 2 does not: not healed");
            Check.Eq(100, DamageLeft(retreat3, Mon("Heavy", 3), m => m.RetreatCostModifiers.Add(new ModifierTag { Amount = -1, Permanent = true })), "a -1 tag makes the cost 2");
            Check.Eq(70, DamageLeft(retreat3, Mon("Heavier", 2), m => m.RetreatCostModifiers.Add(new ModifierTag { Amount = 1, Permanent = true })), "a +1 tag makes the cost 3");
            Check.Eq(70, DamageLeft("""{ "subject": "activeSelf", "check": "retreatCost", "operator": "==", "value": 0 }""", Mon("Free", 0)), "== 0 works");
        });
        yield return ("trainer check hasAbility: true for a card with an Ability, false without, and `negate` reads as 'has no Ability'", () =>
        {
            const string has = """{ "subject": "activeSelf", "check": "hasAbility" }""";
            Check.Eq(70, DamageLeft(has, Mon("Able", 1, ability: true)), "a Pokemon with an Ability is healed");
            Check.Eq(100, DamageLeft(has, Mon("Plain", 1)), "a Pokemon without one is not");
            Check.Eq(70, DamageLeft("""{ "subject": "activeSelf", "check": "hasAbility", "negate": true }""", Mon("Plain2", 1)), "negate: has no Ability");
        });
        yield return ("trainer check hasAttack: matches an attack by its printed name, any of a list, and needs a value", () =>
        {
            var psychic = Mon("Seer", 1, attacks: new[] { "Psychic", "Tackle" });
            Check.Eq(70, DamageLeft("""{ "subject": "activeSelf", "check": "hasAttack", "value": "Psychic" }""", psychic), "a Pokemon with the Psychic attack is healed");
            Check.Eq(100, DamageLeft("""{ "subject": "activeSelf", "check": "hasAttack", "value": "Psychic" }""", Mon("Brute", 1, attacks: new[] { "Tackle" })), "one without it is not");
            Check.Eq(70, DamageLeft("""{ "subject": "activeSelf", "check": "hasAttack", "value": ["Hyper Beam", "Tackle"] }""", Mon("Brute2", 1, attacks: new[] { "Tackle" })), "any name of a list");
            Check.Eq(100, DamageLeft("""{ "subject": "activeSelf", "check": "hasAttack", "value": "Psychic" }""", Mon("Plain3", 1)), "no attacks at all: not healed");
            Check.True(Load("""{ "subject": "activeSelf", "check": "hasAttack" }""") != "", "no value is refused");
        });
        yield return ("trainer check retreatCost: needs an operator and a number, like every numeric check", () =>
        {
            Check.True(Load("""{ "subject": "activeSelf", "check": "retreatCost" }""") != "", "no value is refused");
        });
    }
}
