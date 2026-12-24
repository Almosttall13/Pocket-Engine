using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>A card the viewer may see. `DefinitionKey` is null for one that was only seen by its id (drawn and shuffled away again before any board showed it).</summary>
public sealed record MotionCard(string Id, string? DefinitionKey);

/// <summary>A Pokémon in play as a board draws it. Energy, Tools (by definition) and Special Conditions are kept in a fixed order, so two of them can be compared.</summary>
public sealed record MotionPokemon(string Id, string DefinitionKey, int? MaxHp, int Damage, ImmutableArray<EnergyType> Energy, ImmutableArray<string> Tools, ImmutableArray<StatusCondition> Statuses, int Under)
{
    public static MotionPokemon Of(CardPresentation card) => new(card.InstanceId, card.DefinitionKey, card.MaxHp, card.Damage, [.. card.AttachedEnergy.Order()],
        [.. (card.Face?.Tools ?? []).Select(t => t.DefinitionKey).Order(StringComparer.Ordinal)], [.. card.StatusConditions.Order()], card.Face?.EvolutionStackCount ?? 0);

    /// <summary>How many cards leave the board with it: the Pokémon, the forms under it and its Tools.</summary>
    public int Cards => 1 + Under + Tools.Length;
}

/// <summary>One player's cards, as the viewer sees them.</summary>
public sealed record MotionSide(string PlayerId, bool Own, int Points, int DeckCount, int HandCount)
{
    /// <summary>The viewer's own hand; always empty for the opponent, whose hand is only <see cref="HandCount"/>.</summary>
    public ImmutableArray<MotionCard> Hand { get; init; } = [];
    public ImmutableArray<MotionCard> Discard { get; init; } = [];
    /// <summary>The Active Spot, then the Bench slots, gaps included.</summary>
    public ImmutableArray<MotionPokemon?> Spots { get; init; } = [];
    /// <summary>Opening Pokémon that lie face down, before both boards are revealed.</summary>
    public int FaceDown { get; init; }

    public int SpotOf(string? id) { for (int i = 0; i < Spots.Length; i++) if (id != null && Spots[i]?.Id == id) return i; return -1; }
}

/// <summary>The Stadium in play, or a Trainer whose effect is not over yet.</summary>
public sealed record MotionTableCard(MotionCard Card, string PlayerId);

/// <summary>
/// Where every card is on a published board, and what each Pokémon in play shows (Milestone 7 A1). Made only from the viewer's own
/// <see cref="BattlefieldPresentation"/>, so nothing hidden can be in it. A <see cref="MotionPlan"/> goes from one of these to the next.
/// </summary>
public sealed record MotionBoard(ImmutableArray<MotionSide> Sides, MotionTableCard? Stadium, MotionTableCard? Resolving)
{
    public MotionSide? Side(string? playerId) => Sides.FirstOrDefault(s => s.PlayerId == playerId);

    public static MotionBoard Of(BattlefieldPresentation model)
    {
        MotionSide Side(PlayerBoardPresentation player, bool own)
        {
            int slots = Math.Max(model.Table?.BenchCapacity ?? 0, player.Bench.Select(s => s.BenchNumber ?? 0).DefaultIfEmpty().Max());
            var spots = new MotionPokemon?[1 + slots];
            spots[0] = player.Active.Pokemon is { } active ? MotionPokemon.Of(active) : null;
            foreach (var slot in player.Bench) if (slot is { BenchNumber: int number, Pokemon: { } benched }) spots[number] = MotionPokemon.Of(benched);
            return new(player.PlayerId, own, player.Points, player.DeckCount, player.HandCount)
            {
                Hand = own ? [.. model.Hand.Cards.Select(Card)] : [], Discard = [.. player.Discard.Select(Card)], Spots = [.. spots], FaceDown = player.HiddenOpeningCount,
            };
        }
        return new([Side(model.Player, true), Side(model.Opponent, false)],
            model.Stadium is { } stadium ? new(Card(stadium.Card), stadium.OwnerId) : null,
            model.Events.Resolving is { } trainer ? new(new(trainer.InstanceId, trainer.DefinitionKey), trainer.PlayerId) : null);
    }
    private static MotionCard Card(CardPresentation card) => new(card.InstanceId, card.DefinitionKey);

    /// <summary>What is not the same on two boards, in words, for tests and logs; empty when they are the same.</summary>
    public static ImmutableArray<string> Differences(MotionBoard a, MotionBoard b)
    {
        var found = ImmutableArray.CreateBuilder<string>();
        void Compare(string what, object? x, object? y) { if (!Equals(x, y)) found.Add($"{what}: {x ?? "none"} -> {y ?? "none"}"); }
        Compare("Stadium", a.Stadium, b.Stadium); Compare("resolving", a.Resolving, b.Resolving);
        Compare("players", string.Join(",", a.Sides.Select(s => s.PlayerId)), string.Join(",", b.Sides.Select(s => s.PlayerId)));
        foreach (var (x, y) in a.Sides.Zip(b.Sides))
        {
            string p = x.PlayerId + " ";
            Compare(p + "points", x.Points, y.Points); Compare(p + "deck", x.DeckCount, y.DeckCount); Compare(p + "hand count", x.HandCount, y.HandCount); Compare(p + "face down", x.FaceDown, y.FaceDown);
            Compare(p + "hand", Ids(x.Hand), Ids(y.Hand)); Compare(p + "discard", Ids(x.Discard), Ids(y.Discard));
            Compare(p + "spots", x.Spots.Length, y.Spots.Length);
            for (int i = 0; i < Math.Min(x.Spots.Length, y.Spots.Length); i++) Compare(p + "spot " + i, Text(x.Spots[i]), Text(y.Spots[i]));
        }
        return found.ToImmutable();
    }
    private static string Ids(ImmutableArray<MotionCard> cards) => string.Join(",", cards.Select(c => c.Id + "=" + c.DefinitionKey));
    private static string? Text(MotionPokemon? p) => p == null ? null
        : $"{p.Id}={p.DefinitionKey} hp {p.MaxHp}-{p.Damage} energy [{string.Join(",", p.Energy)}] tools [{string.Join(",", p.Tools)}] status [{string.Join(",", p.Statuses)}] under {p.Under}";
}
