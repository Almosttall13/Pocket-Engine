using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client;

internal sealed class MatchText(CardDatabase cards)
{
    public string Name(string key) => cards.Get(key).Name;

    public string Describe(string key, CardView? card)
    {
        var definition = cards.Get(key);
        var lines = new List<string> { definition.Name };
        if (definition.Trainer is { } trainer)
        {
            lines.Add(trainer.Kind.ToString());
            if (trainer.Text is { } text) lines.Add(text.English);
            if (trainer.Ability is { } ability) lines.Add(AbilityText(ability));
        }
        if (definition.InPlayPokemon is { } pokemon)
        {
            lines.Add($"{pokemon.Stage}  •  {Join(pokemon.Types)}  •  Printed HP {pokemon.Hp}  •  Retreat {pokemon.RetreatCost}");
            if (pokemon.EvolvesFrom is { } previous) lines.Add($"Evolves from {previous}");
            if (card?.MaxHp is int hp)
            {
                lines.Add($"HP {Math.Max(0, hp - card.Damage)}/{hp}  •  {card.Damage} damage");
                lines.Add($"Energy: {Join(card.AttachedEnergy)}  •  Status: {Join(card.StatusConditions)}");
                lines.Add($"Tools: {Join(card.AttachedTools.Select(Name))}  •  Under: {Join(card.Under.Select(Name))}");
                lines.AddRange(card.StandingEffects.Select(Effect));
                foreach (string tool in card.AttachedTools)
                    lines.Add($"Tool — {Name(tool)}: {cards.Get(tool).Trainer?.Text?.English}");
            }
            lines.AddRange(pokemon.Abilities.Select(AbilityText));
            lines.AddRange(pokemon.Attacks.Select(a => $"{a.Name.English}  •  Energy: {Join(a.Cost)}  •  {a.Damage?.ToString() ?? "—"} damage\r\n{a.Text?.English}"));
        }
        return string.Join("\r\n\r\n", lines);
    }

    private static string AbilityText(AbilityDefinition ability) =>
        $"Ability — {ability.Name.English}\r\n{ability.Text?.English ?? ability.Description}";

    public static string Effect(StandingEffectView effect) =>
        $"{effect.Name}{(effect.Amount is int amount ? $" {amount:+#;-#;0}" : "")}" +
        $"{(effect.Detail == null ? "" : $" · {effect.Detail}")}{(effect.Turn is int turn ? $" · turn {turn}" : "")}" +
        (effect.Conditional ? " · conditional" : "");

    public string Action(GameView view, PlayerAction action)
    {
        var player = view.Player(action.PlayerId);
        string Card(string id) => VisibleName(view, id);
        string? SourceKey(string id) => player.Find(id)?.DefinitionKey
            ?? (view.Stadium is { } stadium && stadium.InstanceId == id ? stadium.DefinitionKey : null);
        string Attack(AttackAction attack)
        {
            string? key = attack.FromCardKey ?? player.Active?.DefinitionKey;
            return key == null ? attack.AttackId :
                cards.Get(key).InPlayPokemon?.Attacks.FirstOrDefault(a => a.Id == attack.AttackId)?.Name.English ?? attack.AttackId;
        }
        string Ability(UseAbilityAction use)
        {
            string? key = SourceKey(use.SourceInstanceId);
            if (key == null) return use.AbilityId;
            var definition = cards.Get(key);
            return definition.InPlayPokemon?.Abilities.FirstOrDefault(a => a.Id == use.AbilityId)?.Name.English
                ?? definition.Trainer?.Ability?.Name.English ?? use.AbilityId;
        }
        return action switch
        {
            PlayBasicPokemonAction a => $"Bench {Card(a.InstanceId)}",
            EvolvePokemonAction a => $"Evolve {Card(a.TargetInstanceId)} into {Card(a.HandCardInstanceId)}",
            AttachEnergyAction a => $"Attach {player.NextEnergy} Energy to {Card(a.TargetInstanceId)}",
            PlayTrainerAction a => $"Play {Card(a.HandCardInstanceId)}",
            RetreatAction a => $"Retreat to {Card(a.BenchInstanceId)} · discard {Join(a.EnergyToDiscard ?? Array.Empty<string>())}",
            AttackAction a => $"Attack with {Attack(a)}",
            UseAbilityAction a => $"Use {Ability(a)} · {Card(a.SourceInstanceId)}",
            EndTurnAction => "End turn",
            SubmitChoiceAction a => Choice(view, a.Response),
            _ => action.GetType().Name,
        };
    }

    public static bool UsesCard(PlayerAction action, string id) => action switch
    {
        PlayBasicPokemonAction a => a.InstanceId == id,
        EvolvePokemonAction a => a.HandCardInstanceId == id,
        PlayTrainerAction a => a.HandCardInstanceId == id,
        _ => false,
    };

    private string Choice(GameView view, ChoiceResponse response)
    {
        var units = response.Allocations ?? response.Selected;
        if (units != null)
            return units.Count == 0 ? "Choose none" : Join(units.Select(unit =>
                $"{CandidateName(view, unit.Id)} × {unit.Count}"));
        if (response.EnergyType is { } energy) return energy;
        return response.GetInstanceIds().Count == 0 ? "Choose none"
            : string.Join(view.PendingChoice?.Kind == ChoiceKind.Order ? " → " : ", ", response.GetInstanceIds().Select(id => VisibleName(view, id)));
    }

    private string CandidateName(GameView view, string id)
    {
        if (CandidateIds.TryDiscardEnergy(id, out var player, out var discarded))
            return $"{discarded} Energy from {player}'s discard";
        if (CandidateIds.TryAttachedEnergy(id, out var holder, out var attached))
            return $"{attached} Energy on {VisibleName(view, holder)}";
        if (CandidateIds.TryTool(id, out var host))
            return $"Tool on {VisibleName(view, host)}";
        return VisibleName(view, CandidateIds.ToRaw(id));
    }

    private string VisibleName(GameView view, string id)
    {
        if (view.Stadium is { } stadium && stadium.InstanceId == id) return Name(stadium.DefinitionKey);
        foreach (var player in view.Players.Values)
        {
            if (player.Active is { } active && active.InstanceId == id)
                return $"{Name(active.DefinitionKey)} ({player.PlayerId} Active)";
            for (int index = 0; index < player.Bench.Count; index++)
            {
                var benched = player.Bench[index];
                if (benched.InstanceId == id)
                    return $"{Name(benched.DefinitionKey)} ({player.PlayerId} Bench {index + 1})";
            }
            if (player.Find(id) is { } visible) return Name(visible.DefinitionKey);
        }
        if (view.PendingChoice?.CardKeys is { } keys && keys.TryGetValue(id, out string? key)) return Name(key);
        if (view.PendingChoice?.Kind == ChoiceKind.Attack)
            return cards.All().SelectMany(card => card.InPlayPokemon?.Attacks ?? []).FirstOrDefault(a => a.Id == id)?.Name.English ?? id;
        return id;
    }

    public static string Join<T>(IEnumerable<T> items)
    {
        string result = string.Join(", ", items);
        return result.Length == 0 ? "—" : result;
    }
}
