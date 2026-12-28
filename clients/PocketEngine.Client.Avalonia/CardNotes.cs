using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>The notes below an inspected card (<see cref="CardInspection"/>): what its face cannot show.</summary>
internal static class CardNotes
{
    /// <summary>Everything the face does not show, in reading order. Nothing is added for the preview, which is the face alone.</summary>
    public static void Fill(StackPanel body, CardPresentation card, bool spanish, double scale, ArtworkCache cache, ArtworkSource? art, Func<bool> authorized)
    {
        var face = card.Face;
        // The printed card shows printed HP; what this Pokémon has left is said here.
        if (PrintedCards.Prints(card) && (card.Damage > 0 || card.MaxHp is { } changedMax && changedMax != face!.PrintedHp))
        {
            int most = card.MaxHp ?? face!.PrintedHp ?? 0;
            body.Children.Add(SceneText.Prose(SceneText.T(spanish, "hp") + " " + Math.Max(0, most - card.Damage).ToString(CultureInfo.InvariantCulture)
                + " / " + most.ToString(CultureInfo.InvariantCulture), 13 * scale));
        }
        if (face?.PrintedHp is { } printed && card.MaxHp is { } maximum && printed != maximum)
            body.Children.Add(SceneText.Prose(SceneText.T(spanish, "printed-hp") + " " + printed.ToString(CultureInfo.InvariantCulture), 13 * scale));
        // What the face draws on a "changed" pill, said in words with the printed value: the face only shows the value in force.
        if (face is { RetreatCostChanged: true })
            body.Children.Add(Wrapped(SceneText.T(spanish, "printed-retreat") + " " + (face.RetreatCost ?? 0).ToString(CultureInfo.InvariantCulture)
                + " · " + SceneText.T(spanish, "now") + " " + (face.ShownRetreatCost ?? 0).ToString(CultureInfo.InvariantCulture), 13 * scale));
        foreach (var attack in face?.Attacks ?? [])
        {
            if (attack.CostChanged)
                body.Children.Add(Wrapped(attack.Name + ": " + SceneText.T(spanish, "printed-cost") + " " + Energies(attack.Cost, spanish)
                    + " · " + SceneText.T(spanish, "now") + " " + Energies(attack.ShownCost, spanish), 13 * scale));
            if (attack.DamageChanged)
                body.Children.Add(Wrapped(attack.Name + ": " + SceneText.T(spanish, "printed-damage") + " " + (attack.PrintedDamage ?? 0).ToString(CultureInfo.InvariantCulture)
                    + " · " + SceneText.T(spanish, "now") + " " + (attack.ShownDamage ?? 0).ToString(CultureInfo.InvariantCulture), 13 * scale));
        }
        {
            // When the face's rows could not show everything, the complete text follows here at the user's text scale.
            var complete = new StackPanel { Spacing = 6, IsVisible = false, Name = "complete_text" };
            if (face != null)
            {
                foreach (var row in face.Abilities.Concat(face.Attacks))
                {
                    var rowName = SceneText.Name(row.Name, 15 * scale); rowName.TextWrapping = TextWrapping.Wrap; rowName.TextTrimming = TextTrimming.None;
                    complete.Children.Add(rowName);
                    if (!string.IsNullOrWhiteSpace(row.Text)) complete.Children.Add(Wrapped(row.Text, 14 * scale));
                }
                if (!string.IsNullOrWhiteSpace(face.RulesText)) complete.Children.Add(Wrapped(face.RulesText, 14 * scale));
            }
            else if (!string.IsNullOrWhiteSpace(card.Description)) complete.Children.Add(Wrapped(card.Description, 14 * scale));
            if (complete.Children.Count > 0) body.Children.Add(complete);
        }
        if (face != null)
        {
            foreach (var tool in face.Tools)
            {
                var toolName = SceneText.Name(tool.Name, 15 * scale); toolName.TextWrapping = TextWrapping.Wrap; toolName.TextTrimming = TextTrimming.None;
                body.Children.Add(toolName); body.Children.Add(Wrapped(tool.Text, 13 * scale));
            }
            if (face.EvolutionStackCount > 0)
                body.Children.Add(SceneText.Prose(SceneText.T(spanish, "evolution-stack") + " " + face.EvolutionStackCount.ToString(CultureInfo.InvariantCulture), 13 * scale));
        }
        if (!card.AttachedEnergy.IsEmpty)
        {
            body.Children.Add(SceneText.Prose(SceneText.T(spanish, "attached-energy"), 13 * scale));
            var energies = new WrapPanel(); foreach (var energy in card.AttachedEnergy) energies.Children.Add(SemanticIcons.Energy(energy, 22 * scale)); body.Children.Add(energies);
        }
        if (!card.StatusConditions.IsEmpty)
        {
            var conditions = new WrapPanel(); foreach (var condition in card.StatusConditions) conditions.Children.Add(SemanticIcons.Condition(condition, 22 * scale, cache, authorized));
            body.Children.Add(conditions); body.Children.Add(SceneText.Prose(string.Join(", ", card.StatusConditions), 13 * scale));
        }
        foreach (var effect in card.StandingEffects) body.Children.Add(Wrapped(effect, 13 * scale));
        if (!string.IsNullOrWhiteSpace(art?.Credit)) body.Children.Add(Wrapped(art.Credit, 11 * scale));
    }

    public static string Energies(IEnumerable<EnergyType> cost, bool spanish)
    {
        var names = cost.Select(type => SceneText.Energy(type, spanish)).ToArray();
        return names.Length == 0 ? "0" : string.Join(", ", names);
    }

    public static TextBlock Wrapped(string text, double size)
    {
        var block = SceneText.Prose("", size); EnergyText.SetWords(block, text); block.TextWrapping = TextWrapping.Wrap; block.TextTrimming = TextTrimming.None;
        return block;
    }
}
