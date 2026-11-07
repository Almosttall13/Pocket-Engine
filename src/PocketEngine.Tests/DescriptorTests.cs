using System.Text.RegularExpressions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>Effect primitives say what they are themselves: no engine code recognises one by comparing its type name.</summary>
public static class DescriptorTests
{
    private static string Src(string rel) => File.ReadAllText(Path.Combine(World.RepoRoot(), "src", "PocketEngine", rel));

    private static CardDatabase Load(Action<EffectRegistry> register, string effectsJson)
    {
        var db = new CardDatabase();
        register(db.Registries.Effects);
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""
            { "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "Hitter", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1,
              "attacks": [ { "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": 10, "effects": [ {{effectsJson}} ], "text": {} } ], "abilities": [] } } ] }
            """);
        try { return db.LoadSetFile(path); } finally { File.Delete(path); }
    }

    private static EffectPrimitive Custom(string type, Func<EffectData, string?>? dependent = null, string[]? answers = null) => new()
    {
        Type = type, Execute = (_, _) => EffectResult.None, Produces = ResultKinds.None, DependentChoices = dependent, AnswersEvents = answers,
    };

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("descriptors: no engine file recognises an effect by comparing its type name to a string", () =>
        {
            var dirs = new[] { "Effects", "Engine", "Continuations", "Targeting" };
            var offenders = new List<string>();
            foreach (var dir in dirs)
                foreach (var file in Directory.GetFiles(Path.Combine(World.RepoRoot(), "src", "PocketEngine", dir), "*.cs", SearchOption.AllDirectories))
                {
                    if (file.Contains(Path.Combine("obj", "")) || file.EndsWith("CardSetDesugarer.cs") || file.EndsWith("TargetSpecValidator.cs")) continue; // the desugarer works on raw JSON before any primitive exists; the spec validator compares a RELATIONSHIP type
                    var text = Regex.Replace(File.ReadAllText(file), @"//.*", "");
                    foreach (Match m in Regex.Matches(text, @"\.Type\s*(==|!=)\s*""|\.Type\s+is\s+(not\s+)?\(?""|switch\s*\(\s*\w+\.Type\s*\)"))
                        offenders.Add(Path.GetFileName(file) + ": " + m.Value);
                }
            Check.True(offenders.Count == 0, "type-name string comparisons: " + string.Join("; ", offenders));
        });

        yield return ("descriptors: the runtime knows none of the follow-ups by name; the part that owns each registers it", () =>
        {
            var runtime = Regex.Replace(Src("Engine/EffectRuntime.cs"), @"//.*", "");
            foreach (var kind in new[] { "DiscardTrainerCard", "MarkAbilityUsed", "MarkStadiumUsed", "AttackDealDamage", "AttackEndTurn" })
                Check.False(runtime.Contains("FollowUpKind." + kind), $"EffectRuntime names {kind}");
            var root = Src("Engine/EngineContext.cs");
            foreach (var kind in Enum.GetValues<PocketEngine.Continuations.FollowUpKind>().Where(k => k != PocketEngine.Continuations.FollowUpKind.None))
                Check.True(root.Contains($"RegisterFollowUp(FollowUpKind.{kind},"), $"no owner registers {kind}");
        });

        yield return ("descriptors: a primitive's own DependentChoices is what the loader reports", () =>
        {
            var ex = Check.Throws<Exception>(() => Load(r => r.Register(Custom("Twice", dependent: _ => "asks twice, split it")), """{ "type": "Twice" }"""));
            Check.True(ex.Message.Contains("asks twice, split it") || ex.InnerException?.Message.Contains("asks twice, split it") == true, ex.Message);
            Load(r => r.Register(Custom("Once", dependent: _ => null)), """{ "type": "Once" }"""); // null: nothing to report
        });

        yield return ("descriptors: a primitive that declares AnswersEvents is refused outside a Reaction on one of them", () =>
        {
            var ex = Check.Throws<Exception>(() => Load(r => r.Register(Custom("Soften", answers: new[] { ReactionEvents.DamageIncoming })), """{ "type": "Soften" }"""));
            Check.True(ex.Message.Contains("only works inside a Reaction") || ex.InnerException?.Message.Contains("only works inside a Reaction") == true, ex.Message);
        });
    }
}
