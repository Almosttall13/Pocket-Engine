using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// Re-validates the EXECUTABLE data a save carries. Tags left on the board by an attack are not references into the card database: a Reaction's whole effect (and its `then` list),
/// a denial's kind, scope and filters, and the conditions of every modifier are stored inside the save and run later. A card is checked when it is loaded; without this a damaged
/// or hand-edited save could put an unknown primitive, a reference to a result that never exists, or a predicate the engine does not know on the board, to fault in the middle of a game
/// (or, worse, quietly do nothing). Returns every problem, each saying where in the save it is.
/// </summary>
public static class SavedTagValidator
{
    public static List<string> Validate(Registries reg, GameState state)
    {
        var errors = new List<string>();
        foreach (var player in state.Players.Values)
        {
            string side = $"save: player {player.PlayerId}";
            Denials(reg, player.Denials, side + " denials", errors);
            Modifiers(reg, player.TeamOutgoingDamageModifiers, side + " team outgoing damage modifiers", errors);
            Modifiers(reg, player.TeamIncomingDamageModifiers, side + " team incoming damage modifiers", errors);
            Modifiers(reg, player.TeamAttackCostModifiers, side + " team attack cost modifiers", errors);
            Modifiers(reg, player.TeamExtraPicks, side + " team extra picks", errors);
            foreach (var pick in player.TeamExtraPicks) if (pick.Amount < 1 || string.IsNullOrEmpty(pick.AttackId)) errors.Add($"{side} team extra picks: a tag needs an attack and a whole number of extra picks (1 or more)");
            for (int i = 0; i < player.SpotReactions.Count; i++)
            {
                var tag = player.SpotReactions[i];
                string at = $"{side} spot reactions[{i}]";
                Modifiers(reg, new[] { tag.Lifetime }, at + " lifetime", errors);
                if (tag.Position is not ("active" or "bench")) errors.Add($"{at}: unknown position '{tag.Position}' (expected 'active' or 'bench')");
                if (tag.BenchIndex < 0 || (tag.Position == "active" && tag.BenchIndex != 0)) errors.Add($"{at}: the Bench position must be 0 or more (and 0 for the Active Spot)");
                if (!state.Players.ContainsKey(tag.SourcePlayerId)) errors.Add($"{at}: unknown player '{tag.SourcePlayerId}' left it");
                if (!(reg.Effects.TryGet(tag.Effect.Type, out var granting) && granting.IsReaction) || tag.Effect.Anchor != ReactionAnchor.Spot) { errors.Add($"{at}: the saved effect is not a Reaction with `anchor: \"spot\"`"); continue; }
                errors.AddRange(EffectListValidator.Validate(reg, at, new[] { tag.Effect }, passive: false, inAttack: true));
            }
            foreach (var card in player.Hand.Concat(player.Deck).Concat(player.Discard).Concat(player.AllBoardPokemon()))
            {
                string at = $"save: {card.InstanceId}";
                Modifiers(reg, card.OutgoingDamageModifiers, at + " outgoing damage modifiers", errors);
                Modifiers(reg, card.IncomingDamageModifiers, at + " incoming damage modifiers", errors);
                Modifiers(reg, card.IncomingDamageImmunities, at + " damage immunities", errors);
                Modifiers(reg, card.IncomingEffectImmunities, at + " effect immunities", errors);
                Modifiers(reg, card.RetreatCostModifiers, at + " retreat cost modifiers", errors);
                Modifiers(reg, card.AttackCostModifiers, at + " attack cost modifiers", errors);
                Denials(reg, card.Denials, at + " denials", errors);
                for (int i = 0; i < card.Reactions.Count; i++)
                {
                    var tag = card.Reactions[i];
                    Modifiers(reg, new[] { tag.Lifetime }, $"{at} reactions[{i}] lifetime", errors);
                    if (!(reg.Effects.TryGet(tag.Effect.Type, out var granting) && granting.IsReaction)) { errors.Add($"{at} reactions[{i}]: the saved effect is a '{tag.Effect.Type}', not a Reaction"); continue; }
                    // The same checks the card got when it was loaded: a known primitive in every `then` effect, results that exist, conditions the engine can read.
                    errors.AddRange(EffectListValidator.Validate(reg, $"{at} reactions[{i}]", new[] { tag.Effect }, passive: false, inAttack: true));
                }
            }
        }
        return errors;
    }

    private static void Modifiers(Registries reg, IEnumerable<ModifierTag> tags, string where, List<string> errors)
    {
        int i = 0;
        foreach (var tag in tags)
        {
            if (tag.AppliesWhen != null) EffectListValidator.ValidateConditions(reg, tag.AppliesWhen, $"{where}[{i}].appliesWhen", errors, allowAttack: false, allowEvent: false);
            if (tag.EnergyType != null && !EnergyTypes.IsKnown(tag.EnergyType)) errors.Add($"{where}[{i}]: unknown Energy type '{tag.EnergyType}'");
            i++;
        }
    }

    private static void Denials(Registries reg, IEnumerable<DenialTag> tags, string where, List<string> errors)
    {
        int i = 0;
        foreach (var tag in tags)
        {
            string at = $"{where}[{i++}]";
            if (!reg.Denials.TryGet(tag.Kind, out var kind)) { errors.Add($"{at}: unknown denial kind '{tag.Kind}' (known: {string.Join(", ", reg.Denials.Names)})"); continue; }
            Modifiers(reg, new[] { tag.Lifetime }, at + " lifetime", errors);
            if (tag.Position is not (null or "active" or "bench")) errors.Add($"{at}: unknown position '{tag.Position}' (expected 'active' or 'bench')");
            if (tag.Gate is { } gate && (!Enum.IsDefined(gate) || !kind.AllowsCoinGate)) errors.Add($"{at}: a '{kind.Name}' denial cannot carry the gate '{tag.Gate}'");
            if (tag.AttackId != null && tag.Kind != DenialKinds.Attack) errors.Add($"{at}: `attackId` only applies to an `attack` denial");
            if (tag.Statuses != null && tag.Kind != DenialKinds.SpecialCondition) errors.Add($"{at}: `statuses` only applies to a `specialCondition` denial");
            if (tag.EndsWhenLeavingActive && kind.Subject != DenialSubject.Pokemon) errors.Add($"{at}: only a Pokemon-bound denial can end when its Pokemon leaves the Active Spot");
            if (tag.Filters != null)
                foreach (var f in tag.Filters)
                {
                    if (!PredicateChecks.IsKnown(reg, f.Check)) { errors.Add($"{at}.filters: unknown check '{f.Check}'"); continue; }
                    if (reg.Predicates.TryGet(f.Check, out var check)) check.Validate?.Invoke(f, at + ".filters", errors);
                }
        }
    }
}
