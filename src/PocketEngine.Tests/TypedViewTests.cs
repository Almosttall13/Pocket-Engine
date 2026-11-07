using System.Text.RegularExpressions;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>The <see cref="GameView"/> a client reads is typed: Energy, Special Conditions and the kind of a pending choice are enums, not words to compare.</summary>
public static class TypedViewTests
{
    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Typed view: every kind of choice the engine can raise is a ChoiceKind, and the wire words round-trip", () =>
        {
            foreach (var kind in Enum.GetValues<ChoiceKind>()) Check.Eq(kind, ChoiceKinds.Parse(kind.Wire()));
            // Every literal kind the engine source raises ("Kind = \"...\"", the confirm constant) must be known - a new kind without an enum value fails here, not in a UI.
            var src = Path.Combine(World.RepoRoot(), "src", "PocketEngine");
            var raised = new HashSet<string>();
            foreach (var file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            {
                var text = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(text, "\\bKind = \"([a-zA-Z]+)\"")) raised.Add(m.Groups[1].Value);
                foreach (Match m in Regex.Matches(text, "ConfirmKind = \"([a-zA-Z]+)\"")) raised.Add(m.Groups[1].Value);
            }
            Check.True(raised.Count >= 2, "the scan found the kinds the engine raises");
            foreach (var word in raised) Check.True(ChoiceKinds.Parse(word) is var _, word);
            Check.Throws<InvalidOperationException>(() => ChoiceKinds.Parse("mystery"));
        });

        yield return ("Typed view: Energy, Special Conditions and the choice kind in a view are the state's, as enums, at every step of seeded real games", () =>
        {
            int energies = 0, statuses = 0, choices = 0; var kinds = new HashSet<ChoiceKind>();
            foreach (var seed in new long[] { 6, 17, 28, 39, 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14 })
                EventGoldenTests.PlayGame(seed, new EventBus(), engine =>
                {
                    var s = engine.State;
                    // The pre-constructed decks rarely inflict a Special Condition in random play, so put one on the Active Pokemon at the start of each game's third turn: the view must show it.
                    if (s.TurnNumber == 3 && s.Phase == TurnPhase.Action && s.Player(s.ActivePlayerId!).Active is { } victim && victim.StatusConditions.Count == 0) victim.StatusConditions.Add(StatusCondition.Poisoned);
                    foreach (var p in s.Players.Values)
                    {
                        var view = engine.ViewFor(null).Player(p.PlayerId);
                        Check.Seq(p.EnergyTypes, view.EnergyTypes.Select(t => t.Camel()));
                        Check.Seq(p.EnergyDiscard, view.EnergyDiscard.Select(t => t.Camel()));
                        Check.Eq(p.NextEnergy, view.NextEnergy?.Camel());
                        foreach (var mon in p.AllBoardPokemon())
                        {
                            var v = view.Find(mon.InstanceId)!;
                            Check.Seq(mon.AttachedEnergy, v.AttachedEnergy.Select(t => t.Camel()));
                            Check.Seq(mon.StatusConditions, v.StatusConditions);
                            energies += v.AttachedEnergy.Count; statuses += v.StatusConditions.Count;
                        }
                    }
                    if (s.PendingChoice != null)
                    {
                        var pv = engine.ViewFor(s.PendingChoice.PlayerId).PendingChoice!;
                        Check.Eq(s.PendingChoice.Kind, pv.Kind.Wire());
                        kinds.Add(pv.Kind); choices++;
                    }
                });
            Check.True(energies > 100 && statuses > 0 && choices > 5, $"the sweep saw Energy ({energies}), conditions ({statuses}) and choices ({choices})");
            Check.True(kinds.Contains(ChoiceKind.Select), $"and the common kind of choice ({string.Join(", ", kinds)})");
        });

        yield return ("Typed view: EnergyTypes.Parse reads the Energy words an energyType choice offers, and refuses anything else", () =>
        {
            foreach (var word in EnergyTypes.All) Check.Eq(word, EnergyTypes.Parse(word).Camel());
            foreach (var bad in new[] { "Fire", "plasma", "", "3" }) Check.Throws<ArgumentException>(() => EnergyTypes.Parse(bad));
            Check.False(EnergyTypes.TryParse(null, out _));
        });

        yield return ("Typed view: a view goes out as JSON with the enums as words, and comes back equal", () =>
        {
            var engine = EventGoldenTests.PlayGame(12, new EventBus(), null);
            var view = engine.ViewFor("A");
            var json = System.Text.Json.JsonSerializer.Serialize(view, ActionJson.Options);
            Check.True(json.Contains("\"energyTypes\":[\""), "Energy as words");
            var back = System.Text.Json.JsonSerializer.Deserialize<GameView>(json, ActionJson.Options)!;
            Check.Eq(json, System.Text.Json.JsonSerializer.Serialize(back, ActionJson.Options));
        });
    }
}
