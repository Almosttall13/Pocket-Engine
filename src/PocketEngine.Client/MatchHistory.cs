using PocketEngine.App;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Client;

/// <summary>Formats events already projected for one seat. Never reads the engine or another seat's history.</summary>
internal sealed class MatchHistory(CardDatabase cards)
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly List<string> _entries = [];
    public IReadOnlyList<string> Entries => _entries;
    public string Recent { get; private set; } = "";

    public void Add(SeatUpdate update)
    {
        foreach (var player in update.View.Players.Values)
            foreach (var card in player.AllBoardPokemon().Concat(player.Hand).Concat(player.Discard))
                _names.TryAdd(card.InstanceId, card.DefinitionKey);

        var recent = new List<string>();
        foreach (var evt in update.Events)
        {
            if (Describe(evt) is not { } line) continue;
            _entries.Add(line);
            if (evt.Type is not (nameof(TurnStarted) or nameof(TurnEnded) or nameof(ChoicePending))) recent.Add(line);
        }
        if (recent.Count > 0) Recent = string.Join("  •  ", recent.TakeLast(2));
    }

    private string Name(string key) => cards.Get(key).Name;
    private string Mon(string id) => _names.TryGetValue(id, out var key) ? Name(key) : "a Pokémon";
    private string Remember(string id, string key)
    {
        _names[id] = key;
        return Name(key);
    }

    private string Attack(string id, string instanceId, string? from)
    {
        string? key = from ?? _names.GetValueOrDefault(instanceId);
        return (key == null ? null : cards.Get(key).InPlayPokemon?.Attacks.FirstOrDefault(a => a.Id == id)?.Name.English)
            ?? cards.All().SelectMany(card => card.InPlayPokemon?.Attacks ?? [])
                .FirstOrDefault(a => a.Id == id)?.Name.English ?? id;
    }

    private string? Describe(GameEvent evt) => evt.Data switch
    {
        GameStarted e => $"Match started. {e.FirstPlayer} goes first.",
        SetupPlacement e => $"{e.PlayerId} placed an opening board.",
        BoardRevealed => "Opening boards revealed.",
        TurnStarted e => $"Turn {e.TurnNumber} — {e.PlayerId}",
        TurnEnded e => $"{e.PlayerId} ended their turn.",
        GameEnded e => $"{(e.WinnerId == null ? "Draw" : $"{e.WinnerId} wins")} ({e.Reason}).",
        PointAwarded e => $"{e.PlayerId} now has {e.Points} point(s).",
        CardDrawn e when _names.TryGetValue(e.InstanceId, out var key) => $"{e.PlayerId} drew {Name(key)}.",
        CardDrawn e => $"{e.PlayerId} drew a card.",
        TrainerPlayed e => $"{e.PlayerId} played {Name(e.DefinitionKey)}.",
        PokemonPlayed e => $"{e.PlayerId} put {Remember(e.InstanceId, e.DefinitionKey)} into play.",
        PokemonEvolved e => $"{e.PlayerId} evolved {Name(e.PreviousDefinitionKey)} into {Remember(e.InstanceId, e.NewDefinitionKey)}.",
        PokemonDevolved e => $"{Mon(e.InstanceId)} devolved into {Remember(e.InstanceId, e.NewDefinitionKey)}.",
        RetreatDeclared e => $"{e.PlayerId} retreated to {Mon(e.NewActiveInstanceId)}.",
        ActivePromoted e => $"{e.PlayerId} promoted {Mon(e.InstanceId)}.",
        PokemonKnockedOut e => $"{Remember(e.InstanceId, e.DefinitionKey)} was Knocked Out.",
        ToolAttached e => $"{e.PlayerId} attached {Name(e.DefinitionKey)} to {Mon(e.InstanceId)}.",
        EnergyAttached e => $"{e.PlayerId} attached {e.EnergyType} Energy to {Mon(e.InstanceId)}.",
        EnergyMoved e => $"{e.PlayerId} moved {e.Count} {e.EnergyType} Energy to {Mon(e.DestinationInstanceId)}.",
        EnergyDiscarded e => $"{Mon(e.InstanceId)} lost {e.Count} {e.EnergyType} Energy.",
        AbilityUsed e => $"{e.PlayerId} used an Ability on {Mon(e.InstanceId)}.",
        StadiumAbilityUsed e => $"{e.PlayerId} used the Stadium Ability.",
        AttackDeclared e => $"{e.PlayerId} used {Attack(e.AttackId, e.AttackerInstanceId, e.FromCardKey)}.",
        CoinsFlipped e => $"{e.PlayerId} flipped {e.Heads} heads and {e.Coins - e.Heads} tails.",
        DamageApplied e => $"{Mon(e.InstanceId)} took {e.Amount} damage.",
        DamageHealed e => $"{Mon(e.InstanceId)} healed {e.Amount} damage.",
        StatusApplied e => $"{Mon(e.InstanceId)} became {e.Status}.",
        StatusCleared e => $"{Mon(e.InstanceId)} recovered from {e.Status}.",
        StatusRemoved e => $"{Mon(e.InstanceId)} recovered from a Special Condition.",
        ChoicePending e => $"{e.PlayerId} was asked to choose.",
        _ when evt.Data == null => DescribeRedacted(evt),
        _ => null,
    };

    private static string? DescribeRedacted(GameEvent evt)
    {
        if (!evt.Payload.TryGetValue("playerId", out var id) || id is not string player) return null;
        return evt.Type switch
        {
            nameof(CardDrawn) => $"{player} drew a card.",
            nameof(SetupPlacement) => $"{player} placed an opening board.",
            nameof(ChoicePending) => $"{player} was asked to choose.",
            _ => null,
        };
    }
}
