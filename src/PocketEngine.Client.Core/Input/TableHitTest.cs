using System.Collections.Immutable;

namespace PocketEngine.Client.Core;

/// <summary>A drop target the stage drew: a Pokémon (<see cref="CardId"/>) or one of the player's empty Bench slots (<see cref="EmptyBench"/>, from 1).</summary>
public sealed record StageTarget(string? CardId, int? EmptyBench, InputRect Bounds);

/// <summary>A slot a carried candidate can be let go on: a choice's numbered slot, or in the opening the Active Spot, a Bench spot or the hand.</summary>
public enum PickSlotKind { ChoiceSlot, OpeningActive, OpeningBench, OpeningHand, ChoiceRow }

/// <summary>A registered pick slot and where it is; rows are the whole strip of slots, which catches a drop between two slots.</summary>
public sealed record PickSlot(PickSlotKind Kind, int Number, InputRect Bounds)
{
    public bool IsRow => Kind is PickSlotKind.ChoiceRow;
}

/// <summary>
/// The geometry half of the hit tester (Milestone 4 B3): where a drop lands, over the stage's target snapshot and the typed pick-slot registry,
/// following the interaction table's drop rule. It works on snapshots of rectangles, so it runs without a window.
/// </summary>
public static class TableHitTest
{
    /// <summary>
    /// The eligible targets under a point in stage coordinates: the eligible targets the point is on, or, when it is on none, those within
    /// <paramref name="expansion"/> of the point, clipped to the stage. An ineligible target under the point never masks an eligible one
    /// nearby, and an expanded area never makes an ineligible target eligible. Several results are a tie for the chooser.
    /// </summary>
    public static ImmutableArray<StageTarget> Targets(InputPoint point, InputRect stage, IEnumerable<StageTarget> snapshot, Func<StageTarget, bool>? eligible = null,
        double expansion = 24)
    {
        var local = new InputRect(0, 0, stage.Width, stage.Height);
        if (!local.Contains(point)) return [];
        var candidates = snapshot.Where(t => eligible?.Invoke(t) != false).ToArray();
        var exact = candidates.Where(t => t.Bounds.Contains(point)).ToImmutableArray();
        return exact.Length > 0 ? exact : [.. candidates.Where(t => t.Bounds.Inflate(expansion).Intersect(local).Contains(point))];
    }

    /// <summary>
    /// The pick slot under a point: a slot when the point is on it or within 8 dp of it, otherwise a row when the point is within 24 dp of it
    /// (between two slots), otherwise null.
    /// </summary>
    public static PickSlot? PickSlotAt(InputPoint point, IEnumerable<PickSlot> slots)
    {
        PickSlot? row = null;
        foreach (var slot in slots)
        {
            if (slot.IsRow) { if (row == null && slot.Bounds.Inflate(24).Contains(point)) row = slot; }
            else if (slot.Bounds.Inflate(8).Contains(point)) return slot;
        }
        return row;
    }

    /// <summary>
    /// Where a card of the opening placement is let go: the spot the point is on, then the hand, then the nearest spot within <paramref name="expansion"/>.
    /// </summary>
    public static PickSlot? OpeningSpotAt(InputPoint point, IReadOnlyCollection<PickSlot> slots, double expansion = 24)
    {
        static double Away(InputPoint p, InputRect r) => Math.Max(Math.Max(r.X - p.X, p.X - r.X - r.Width), Math.Max(r.Y - p.Y, p.Y - r.Y - r.Height));
        var spots = slots.Where(s => s.Kind != PickSlotKind.OpeningHand).ToArray();
        return spots.FirstOrDefault(s => s.Bounds.Contains(point)) ?? slots.FirstOrDefault(s => s.Kind == PickSlotKind.OpeningHand && s.Bounds.Contains(point))
            ?? spots.Where(s => s.Bounds.Inflate(expansion).Contains(point)).MinBy(s => Away(point, s.Bounds));
    }
}
