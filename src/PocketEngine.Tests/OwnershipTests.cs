using System.Text.RegularExpressions;

namespace PocketEngine.Tests;

/// <summary>
/// "Every important state transition has one canonical owner" (docs/architecture.md), enforced: a source scan that fails the build when a transition is written
/// from a file that does not own it. The table below IS the owner table of the document; keep them in step.
/// Everything is matched on the engine's own source (src/PocketEngine, comments removed); the tests are free to set up whatever they like.
/// </summary>
internal static class OwnershipTests
{
    internal sealed record Rule(string Name, string Pattern, string[] Owners);

    internal static readonly Rule[] Rules =
    {
        new("The game finishes (Status = Finished)", @"\.Status\s*=\s*GameStatus\.Finished", new[] { "Engine/GameEndResolver.cs" }),
        new("The game's status changes (Setup, InProgress, Finished)", @"\.Status\s*=[^=]", new[] { "Engine/GameEndResolver.cs", "Engine/RulesEngine.Setup.cs" }),
        new("The winner / the win reason is recorded", @"\.(WinnerId|WinReason)\s*=[^=]", new[] { "Engine/GameEndResolver.cs" }),
        new("Points are awarded", @"\.Points\s*(\+\+|--|[-+*]?=[^=])|(\+\+|--)\s*[\w.]*\.Points\b", new[] { "Engine/KnockoutResolver.cs" }),
        new("A choice is raised or cleared (PendingChoice =)", @"\.PendingChoice\s*=(?![=>])", new[] { "Engine/EffectRuntime.cs", "Engine/ChoiceManager.cs", "Engine/GameEndResolver.cs" }),
        new("The frame awaiting an answer is set or cleared (Awaiting =)", @"\.Awaiting\s*=[^=]", new[] { "Engine/EffectRuntime.cs", "Engine/ChoiceManager.cs", "Continuations/ContinuationStack.cs" }),
        new("Frames are queued or dropped", @"\.(Frames|Deferred)\.(Add|Insert|Remove\w*|Clear)\(|Continuations\.Clear\(", new[] { "Engine/EffectRuntime.cs", "Engine/GameEndResolver.cs", "Continuations/ContinuationStack.cs" }),
        new("The turn moves on (active player, turn number, turns taken)", @"\.(ActivePlayerId|TurnNumber|TurnsTaken)\s*(\+=|-=|=[^=])", new[] { "Engine/TurnManager.cs" }),
        new("The turn phase changes", @"\.Phase\s*=[^=]", new[] { "Engine/TurnManager.cs", "Engine/AttackResolver.cs" }),
        new("A card enters a hand (the hand limit is checked there)", @"\.Hand\.(Add|AddRange|Insert)\(", new[] { "Model/GameState.cs" /* PlayerState.AddToHand */ }),
        new("A rental card is kept out of a deck (rental.handToDeck is decided in one place)", @"\.RentalsLeaveHandToDiscard\b|\.Rental\??\.HandToDeck|RentalConfig\.Discard\b",
            new[] { "Effects/CardEffects.cs" /* RentalGoesToDiscardInstead */, "Engine/RulesEngine.cs" /* the port that reads the ruleset */, "Engine/Determinizer.cs" /* where a hidden rental can be: reads the same port */, "Model/Ruleset.cs" }),
        new("A player's Energy Preview is rolled or changed (EnergyPreview =)", @"\.EnergyPreview\s*=[^=]", new[] { "Engine/EnergyZone.cs" }),
        new("A Pokemon enters, leaves or swaps a slot (Active / Bench)", @"\.Active\s*=[^=]|\.Bench\.(Add|Insert|Remove\w*|Clear)\(|\.Bench\s*=[^=]",
            new[] { "Engine/KnockoutResolver.cs", "Engine/RulesEngine.Setup.cs", "Engine/RulesEngine.HandActions.cs", "Engine/TrainerResolver.cs", "Engine/RulesEngine.Retreat.cs",
                    "Effects/CardEffects.cs" /* documented exception: an effect that puts a Pokemon from the deck onto the Bench */,
                    "Model/GameState.cs" /* PlayerState.Clone fills a copy's Active and Bench: copying a player is not a Pokemon moving */ }),
    };

    private static IEnumerable<(string Rel, int Line, string Text)> EngineSource()
    {
        var root = Path.Combine(World.RepoRoot(), "src", "PocketEngine");
        var sep = Path.DirectorySeparatorChar;
        foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}")))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                var code = Regex.Replace(lines[i], @"//.*$", "");
                if (code.Trim().Length > 0) yield return (rel, i + 1, code);
            }
        }
    }

    internal static List<string> Offenders(IEnumerable<(string Rel, int Line, string Text)> source)
    {
        var offenders = new List<string>();
        foreach (var (rel, line, text) in source)
            foreach (var rule in Rules)
                if (Regex.IsMatch(text, rule.Pattern) && !rule.Owners.Contains(rel))
                    offenders.Add($"{rel}:{line} [{rule.Name}] owned by {string.Join(", ", rule.Owners)}");
        return offenders;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Ownership: every important state transition is written only by its owner (source scan of the engine)", () =>
        {
            var offenders = Offenders(EngineSource());
            Check.Eq(0, offenders.Count, "transition written outside its owner: " + string.Join("; ", offenders));
        });

        yield return ("Ownership: the scan catches a write from the wrong place (each rule matches an example, and an owner is not an offender)", () =>
        {
            var examples = new (string Text, string RuleName)[]
            {
                ("State.Status = GameStatus.Finished;", "The game finishes (Status = Finished)"),
                ("State.WinnerId = x;", "The winner / the win reason is recorded"),
                ("opponent.Points += worth;", "Points are awarded"),
                ("p.Points++;", "Points are awarded"),
                ("State.PendingChoice = pending;", "A choice is raised or cleared (PendingChoice =)"),
                ("Stack.Awaiting = receiver;", "The frame awaiting an answer is set or cleared (Awaiting =)"),
                ("Stack.Deferred.Add(f);", "Frames are queued or dropped"),
                ("State.TurnNumber += 1;", "The turn moves on (active player, turn number, turns taken)"),
                ("State.Phase = TurnPhase.Draw;", "The turn phase changes"),
                ("player.Hand.Add(card);", "A card enters a hand (the hand limit is checked there)"),
                ("owner.Hand.AddRange(cards);", "A card enters a hand (the hand limit is checked there)"),
                ("if (ctx.Engine.RentalsLeaveHandToDiscard) {}", "A rental card is kept out of a deck (rental.handToDeck is decided in one place)"),
                ("player.EnergyPreview = x;", "A player's Energy Preview is rolled or changed (EnergyPreview =)"),
                ("player.Bench.Add(x);", "A Pokemon enters, leaves or swaps a slot (Active / Bench)"),
                ("player.Active = x;", "A Pokemon enters, leaves or swaps a slot (Active / Bench)"),
            };
            foreach (var (text, name) in examples)
            {
                var found = Offenders(new[] { ("Engine/SomethingElse.cs", 1, text) });
                Check.True(found.Any(f => f.Contains(name)), $"'{text}' was not caught as '{name}'");
                var owner = Rules.First(r => r.Name == name).Owners[0];
                Check.False(Offenders(new[] { (owner, 1, text) }).Any(f => f.Contains(name)), $"the owner {owner} must be allowed to write '{text}'");
            }
            Check.Eq(0, Offenders(new[] { ("Engine/SomethingElse.cs", 1, "if (State.Status == GameStatus.Finished) return; var a = p.Points >= 2; DecisionKind.PendingChoice => answer;") }).Count);
        });
    }
}
