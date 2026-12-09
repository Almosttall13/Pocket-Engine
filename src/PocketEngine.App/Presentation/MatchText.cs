using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.App.Presentation;

internal sealed class MatchText(CardDatabase cards, EnglishTextResolver resolver)
{
    public string Name(string key) => cards.Get(key).Name;

    private static TextArgument T(string name, string? value) => new(name, value ?? "");
    private static NumberArgument N(string name, long value) => new(name, value);
    private static MessageRef R(string key, params MessageArgument[] args) => MessageRef.Create(key, args);
    private static MessageRef Content(string? value) => R("content.text", T("text", value));
    public string Describe(string key, CardView? card) => resolver.Resolve(DescribeMessage(key, card));
    public MessageRef DescribeMessage(string key, CardView? card)
    {
        var definition = cards.Get(key);
        var lines = new List<MessageRef> { Content(definition.Name) };
        if (definition.Trainer is { } trainer)
        {
            lines.Add(Content(trainer.Kind.ToString()));
            if (trainer.Text is { } text) lines.Add(Content(text.English));
            if (trainer.Ability is { } ability) lines.Add(AbilityText(ability));
        }
        if (definition.InPlayPokemon is { } pokemon)
        {
            lines.Add(R("card.printed", T("stage", pokemon.Stage.ToString()), T("types", Join(pokemon.Types)), N("hp", pokemon.Hp), N("cost", pokemon.RetreatCost)));
            if (pokemon.EvolvesFrom is { } previous) lines.Add(R("card.evolves", T("card", previous)));
            if (card?.MaxHp is int hp)
            {
                lines.Add(R("card.hp", N("remaining", Math.Max(0, hp - card.Damage)), N("max", hp), N("damage", card.Damage)));
                lines.Add(R("card.energy.status", T("energy", Join(card.AttachedEnergy)), T("status", Join(card.StatusConditions))));
                lines.Add(R("card.tools.under", T("tools", Join(card.AttachedTools.Select(Name))), T("under", Join(card.Under.Select(Name)))));
                lines.AddRange(card.StandingEffects.Select(EffectMessage));
                foreach (string tool in card.AttachedTools) lines.Add(R("card.tool", T("card", Name(tool)), T("text", cards.Get(tool).Trainer?.Text?.English)));
            }
            lines.AddRange(pokemon.Abilities.Select(AbilityText));
            lines.AddRange(pokemon.Attacks.Select(a => R("card.attack", T("attack", a.Name.English), T("energy", Join(a.Cost)),
                T("damage", a.Damage?.ToString(resolver.Culture) ?? "—"), T("text", a.Text?.English))));
        }
        return R("card.description", new MessageListArgument("paragraphs", [.. lines], MessageListStyle.Paragraphs));
    }
    private static MessageRef AbilityText(AbilityDefinition ability) =>
        R("card.ability", T("ability", ability.Name.English), T("text", ability.Text?.English ?? ability.Description));
    public static MessageRef EffectMessage(StandingEffectView effect) => R("effect",
        new StandingEffectArgument("effect", effect.Name, effect.Amount, effect.Detail, effect.Turn, effect.Conditional));
    public static string Effect(StandingEffectView effect, EnglishTextResolver resolver) => resolver.Resolve(EffectMessage(effect));
    public MessageRef ActionMessage(GameView view, PlayerAction action)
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
            PlayBasicPokemonAction { BenchSlot: int slot } a => R("action.bench.slot", T("card", Card(a.InstanceId)), N("slot", slot + 1)),
            PlayBasicPokemonAction a => R("action.bench", T("card", Card(a.InstanceId))),
            EvolvePokemonAction a => R("action.evolve", T("target", Card(a.TargetInstanceId)), T("card", Card(a.HandCardInstanceId))),
            AttachEnergyAction a => R("action.attach", T("energy", player.NextEnergy?.ToString()), T("target", Card(a.TargetInstanceId))),
            PlayTrainerAction { BenchSlot: int slot } a => R("action.bench.slot", T("card", Card(a.HandCardInstanceId)), N("slot", slot + 1)),
            PlayTrainerAction a => R("action.play", T("card", Card(a.HandCardInstanceId))),
            RetreatAction a => R("action.retreat", T("target", Card(a.BenchInstanceId)), T("cost", Join(a.EnergyToDiscard ?? Array.Empty<string>()))),
            AttackAction a => R("action.attack", T("attack", Attack(a))),
            UseAbilityAction a => R("action.ability", T("ability", Ability(a)), T("card", Card(a.SourceInstanceId))),
            EndTurnAction => R("action.end"),
            _ => Content(action.GetType().Name),
        };
    }
    public string CandidateName(GameView view, string id)
    {
        if (CandidateIds.TryEnergyAssign(id, out var target, out var assigned))
            return resolver.Text("candidate.assign", T("energy", EnergyName(assigned)), T("target", VisibleName(view, target)));
        if (CandidateIds.TryDiscardEnergy(id, out var player, out var discarded))
            return resolver.Text("candidate.discard", T("energy", discarded), T("player", player));
        if (CandidateIds.TryAttachedEnergy(id, out var holder, out var attached))
            return resolver.Text("candidate.attached", T("energy", attached), T("target", VisibleName(view, holder)));
        if (CandidateIds.TryTool(id, out var host))
        {
            string tool = view.PendingChoice?.CardKeys is { } keys && keys.TryGetValue(id, out var key) ? Name(key) : resolver.Text("card.tool.unknown");
            return resolver.Text("candidate.tool", T("tool", tool), T("target", VisibleName(view, host)));
        }
        return VisibleName(view, CandidateIds.ToRaw(id));
    }

    public static string EnergyName(string id) => EnergyTypes.IsKnown(id) ? EnergyTypes.Parse(id).ToString() : id;

    public string VisibleName(GameView view, string id)
    {
        if (view.Stadium is { } stadium && stadium.InstanceId == id) return Name(stadium.DefinitionKey);
        foreach (var player in view.Players.Values)
        {
            if (player.Active is { } active && active.InstanceId == id)
                return resolver.Text("card.active", T("card", Name(active.DefinitionKey)), T("player", player.PlayerId));
            for (int index = 0; index < player.Bench.Count; index++)
            {
                var benched = player.Bench[index];
                if (benched.InstanceId == id)
                    return resolver.Text("card.bench", T("card", Name(benched.DefinitionKey)), T("player", player.PlayerId), N("slot", player.BenchSlots[index] + 1));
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
