using PocketEngine.Effects;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// EffectData is one record for every primitive, so a field a primitive never reads loads silently and does nothing (review plan, A4). <see cref="EffectFields"/> says which fields each audited
/// primitive reads and the loader refuses the rest; these tests keep that table in step with the primitives and the real cards.
/// </summary>
public static class FieldAuditTests
{
    private static IEnumerable<EffectData> Walk(IEnumerable<EffectData>? list)
    {
        foreach (var e in list ?? Enumerable.Empty<EffectData>())
        {
            yield return e;
            foreach (var n in Walk(e.OnHeads).Concat(Walk(e.OnTails)).Concat(Walk(e.PerHeads)).Concat(Walk(e.Then))) yield return n;
        }
    }

    private static string Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""
        { "setId": "q", "setVersion": 1, "cards": [
          { "id": "Q-2", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effect}} ], "text": {} } } ] }
        """);
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Fields: the table names only primitives and fields that exist", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var known = EffectFields.AllFields.ToHashSet();
            foreach (var type in EffectFields.Declared.Keys)
                Check.True(registry.TryGet(type, out _), $"EffectFields lists '{type}', which is not a primitive");
            foreach (var type in registry.Types)
            {
                if (EffectFields.RowFor(registry, type) is not { } fields) continue;
                foreach (var f in fields) Check.True(known.Contains(f), $"the field row of {type} names '{f}', which is not an EffectData field");
                Check.True(fields.Distinct().Count() == fields.Length, $"the field row of {type} repeats a field");
            }
        });

        yield return ("Fields: a primitive states its fields in one place - `Reads` on the descriptor or a row in EffectFields.Declared, never both", () =>
        {
            var both = new CardDatabase().Registries.Effects.All.Where(p => p.Reads != null && EffectFields.Declared.ContainsKey(p.Type)).Select(p => p.Type).OrderBy(t => t).ToList();
            Check.True(both.Count == 0, "primitives with `Reads` and a row in EffectFields.Declared: " + string.Join(", ", both));
        });

        yield return ("Fields: Replace takes the replacement's `Reads` as it stands - a replacement that states none is unaudited, one that states some is checked against them", () =>
        {
            var db = new CardDatabase();
            var effect = new EffectData { Type = "AttachEnergy", Amount = NumberOrKeyword.OfNumber(1), Duration = Duration.ThisTurn };
            Check.True(EffectFields.Unread(db.Registries.Effects, effect).SequenceEqual(new[] { "duration" }), "the built-in AttachEnergy refuses `duration`");
            db.Registries.Effects.Replace(new EffectPrimitive { Type = "AttachEnergy", Execute = (_, _) => EffectResult.None });
            Check.Eq(0, EffectFields.Unread(db.Registries.Effects, effect).Count);
            db.Registries.Effects.Replace(new EffectPrimitive { Type = "AttachEnergy", Execute = (_, _) => EffectResult.None, Reads = new[] { "amount" } });
            Check.True(EffectFields.Unread(db.Registries.Effects, effect).SequenceEqual(new[] { "duration" }));
        });

        yield return ("Fields: every primitive that produces a result (so can be composed through id/ref) has a field row: none is left \"not audited yet\"", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var unaudited = registry.All.Where(p => p.Produces != ResultKinds.None && EffectFields.RowFor(registry, p.Type) == null).Select(p => p.Type).OrderBy(t => t).ToList();
            Check.True(unaudited.Count == 0, "primitives that produce a result but have no row in EffectFields.Declared: " + string.Join(", ", unaudited));
        });

        yield return ("Fields: a primitive with no row is passive-only, so it never runs and cannot read a result (register U11 refuses a reference there)", () =>
        {
            var registry = new CardDatabase().Registries.Effects;
            var loose = registry.All.Where(p => EffectFields.RowFor(registry, p.Type) == null && !p.PassiveOnly).Select(p => p.Type).OrderBy(t => t).ToList();
            Check.True(loose.Count == 0, "primitives that run, can read a result, and have no row in EffectFields.Declared: " + string.Join(", ", loose));
        });

        yield return ("Fields: every field the real cards set on an audited primitive is in its row (data is not refused by the new rule)", () =>
        {
            int checkedEffects = 0;
            var registry = new CardDatabase().Registries.Effects;
            foreach (var card in TestData.All.All())
            {
                var roots = new List<EffectData>();
                if (card.Trainer != null) { roots.AddRange(card.Trainer.Effects); roots.AddRange(card.Trainer.EndOfTurn ?? new()); }
                foreach (var a in card.Pokemon?.Attacks ?? new()) roots.AddRange(a.Effects);
                foreach (var a in card.Pokemon?.Abilities ?? new()) roots.AddRange(a.Effects);
                foreach (var e in Walk(roots))
                {
                    var unread = EffectFields.Unread(registry, e);
                    Check.True(unread.Count == 0, $"{card.Key} {card.Name}: {e.Type} sets {string.Join(", ", unread)} which its EffectFields row does not list");
                    if (EffectFields.RowFor(registry, e.Type) != null) checkedEffects++;
                }
            }
            Check.True(checkedEffects > 100, $"audited {checkedEffects} effects");
        });

        yield return ("Fields: a field the primitive does not read is refused at load, naming the fields it does take", () =>
        {
            var msg = Load("""{ "type": "Draw", "amount": 1, "energyType": "fire" }""");
            Check.True(msg.Contains("Draw does not read `energyType`") && msg.Contains("`amount`"), "Draw with energyType is refused: " + msg);
            Check.True(Load("""{ "type": "Draw", "amount": 1 }""") == "", "a plain Draw still loads");
            Check.True(Load("""{ "type": "Heal", "amount": 10, "target": "self", "chance": 0.5 }""") == "", "Heal reads `chance`");
            Check.True(Load("""{ "type": "ReduceDamage", "amount": 10, "target": "self" }""").Contains("does not read `target`"), "ReduceDamage has no target");
            Check.True(Load("""{ "type": "ForceNextCoin", "amount": 1 }""").Contains("no fields beyond"), "an empty row says so");
        });
    }
}
