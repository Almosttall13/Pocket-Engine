using PocketEngine.Effects;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>The P2 structural work, pinned: per-engine registries, the effect toolkit, records instead of parallel lists, typed schema.</summary>
public static class RegistryAndTypedSchemaTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("P2 registries: a primitive, predicate check, denial kind or measure registered in one database is not visible in another, nor in a fresh one", () =>
        {
            var a = new CardDatabase(); var b = new CardDatabase();
            a.Registries.Effects.Register(new EffectPrimitive { Type = "OnlyInA", Execute = (_, _) => EffectResult.None });
            a.Registries.Denials.Register(new DenialKind("onlyInA", DenialSubject.Player));
            a.Registries.Measures.Register("onlyInA", (_, _) => 1);
            a.Registries.Predicates.Register(new PredicateCheck { Name = "onlyInA", Evaluate = (_, _, _) => true });
            Check.True(a.Registries.Effects.TryGet("OnlyInA", out _));
            Check.False(b.Registries.Effects.TryGet("OnlyInA", out _));
            Check.False(b.Registries.Denials.TryGet("onlyInA", out _));
            Check.False(b.Registries.Measures.IsKnown("onlyInA"));
            Check.False(b.Registries.Predicates.TryGet("onlyInA", out _));
            Check.False(new Registries().Effects.TryGet("OnlyInA", out _));
            Check.False(ReferenceEquals(a.Registries, b.Registries));
        });

        yield return ("P2 registries: a card using a primitive only one database knows loads there and is refused by the other", () =>
        {
            var json = """{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "Odd", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1, "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": 10, "effects": [ { "type": "OnlyInA" } ], "text": {} } ], "abilities": [] } } ] }""";
            var path = Path.GetTempFileName(); File.WriteAllText(path, json);
            try
            {
                var a = new CardDatabase(); a.Registries.Effects.Register(new EffectPrimitive { Type = "OnlyInA", Execute = (_, _) => EffectResult.None });
                a.LoadSetFile(path);
                Check.Throws<InvalidDataException>(() => new CardDatabase().LoadSetFile(path));
            }
            finally { File.Delete(path); }
        });

        yield return ("P2 typed schema: Special Conditions are kept and saved in one fixed order, whatever order they arrived in", () =>
        {
            var w = new World();
            var mon = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            mon.StatusConditions.Add(StatusCondition.Poisoned); mon.StatusConditions.Add(StatusCondition.Asleep); mon.StatusConditions.Add(StatusCondition.Burned);
            Check.Seq(new[] { "asleep", "burned", "poisoned" }, mon.StatusConditions.Select(c => c.Camel()));
            Check.True(w.Engine.Save().Contains("\"StatusConditions\":[\"asleep\",\"burned\",\"poisoned\"]"), "the save lists them in declaration order");
            Check.Seq(new[] { StatusCondition.Asleep, StatusCondition.Burned, StatusCondition.Poisoned }, w.Engine.ViewFor("p1").Players["p1"].Active!.StatusConditions);
        });

        yield return ("P2 typed schema: a word that is not a duration, direction, status or Energy type is refused when the card loads, and the refusal lists what is allowed", () =>
        {
            string Card(string effect) => "{ \"setId\": \"y\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Y-1\", \"name\": \"T\", \"cardType\": \"trainer\", \"trainer\": { \"kind\": \"item\", \"effects\": [" + effect + "] } } ] }";
            void Refused(string effect, string word, string allowed)
            {
                var path = Path.GetTempFileName(); File.WriteAllText(path, Card(effect));
                try { var ex = Check.Throws<System.Text.Json.JsonException>(() => new CardDatabase().LoadSetFile(path)); Check.True(ex.Message.Contains($"'{word}'") && ex.Message.Contains(allowed), ex.Message); }
                finally { File.Delete(path); }
            }
            Refused("{ \"type\": \"ApplyStatus\", \"target\": \"activeOpponent\", \"status\": \"sleepy\" }", "sleepy", "poisoned");
            Refused("{ \"type\": \"DamageModifier\", \"duration\": \"nextWeek\", \"amount\": 10 }", "nextWeek", "opponentNextTurn");
            Refused("{ \"type\": \"AttachEnergy\", \"target\": \"activeSelf\", \"energyType\": \"firee\" }", "firee", "colorless");
        });

        yield return ("P2 typed schema: definitions are init-only - no public setter on a card, an attack, an ability or an effect", () =>
        {
            var types = typeof(CardDefinition).Assembly.GetTypes().Where(t => t.Namespace == "PocketEngine.Model" && t.IsClass &&
                new[] { "CardDefinition", "PokemonDefinition", "AttackDefinition", "AbilityDefinition", "TrainerDefinition", "EffectData", "EffectCondition", "EffectPer", "DenialScope" }.Contains(t.Name));
            Check.True(types.Any(), "found the definition types");
            foreach (var t in types)
                foreach (var prop in t.GetProperties())
                {
                    var setter = prop.SetMethod; if (setter == null || !setter.IsPublic) continue;
                    Check.True(setter.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.Name == "IsExternalInit"), $"{t.Name}.{prop.Name} has a mutable setter");
                }
        });

        yield return ("P2 records: a stacked card and an attached Tool are each ONE entry with their own id - there is no second list to drift", () =>
        {
            var w = new World(); var mon = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var evo = new CardInstance("t:Water", "p1"); mon.Evolve(evo);
            var tool = mon.AttachTool("t:Fire");
            Check.Eq(1, mon.Under.Count); Check.Eq(mon.InstanceId, mon.Under[0].InstanceId); Check.Eq(evo.InstanceId, mon.TopCardId);
            Check.Eq(1, mon.AttachedTools.Count); Check.Eq(tool.InstanceId, mon.AttachedTools[0].InstanceId);
            var ids = mon.PhysicalCards().Select(c => c.InstanceId).ToList();
            Check.Seq(new[] { mon.InstanceId, evo.InstanceId, tool.InstanceId }, ids);
            var back = mon.DetachTool(); Check.Eq(tool.InstanceId, back.InstanceId); Check.Eq(0, mon.AttachedTools.Count);
        });
    }
}
