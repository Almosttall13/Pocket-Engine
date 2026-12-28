using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

public enum MotionPlaceKind
{
    Deck, Hand, Discard, Stadium,
    /// <summary>The Active Spot (0) or a Bench slot (from 1): the card there, or something on it.</summary>
    Spot,
    /// <summary>The middle of the table, where a Trainer is shown while its effect runs.</summary>
    Middle,
    EnergyZone, EnergyDiscard, Score,
    /// <summary>Outside the game: a card an effect made.</summary>
    Outside,
}

/// <summary>A place on the table, without coordinates: <see cref="TableGeometry"/> has those.</summary>
/// <param name="PlayerId">Whose it is.</param>
public readonly record struct MotionPlace(MotionPlaceKind Kind, string? PlayerId, int Spot = 0);

/// <summary>
/// Something that travels. A card with <see cref="Card"/> null is face down: the viewer may not know which it is. When <see cref="Energy"/> is set, or for the
/// Score, it is no card.
/// </summary>
/// <param name="Count">How many travel together: cards, units of Energy or points. A Pokémon that leaves the board counts the forms under it and its Tools.</param>
public sealed record MotionMove(MotionPlace From, MotionPlace To, MotionCard? Card = null, int Count = 1, EnergyType? Energy = null);

/// <summary>One thing the table shows.</summary>
/// <param name="Player">Whose step it is, or null for both.</param>
/// <param name="Start">When it starts, in milliseconds from the start of the plan.</param>
/// <param name="After">The table once the step is over. What a step does not touch keeps the picture it had.</param>
public sealed record MotionStep(MotionKind Kind, string? Player, int Start, int Time, MotionBoard After)
{
    public MotionLook Look { get; init; }
    public ImmutableArray<MotionMove> Moves { get; init; } = [];
    /// <summary>The Pokémon whose picture changes, or that acts, where it is: the attacker, the ones that are hit, healed or get a condition.</summary>
    public ImmutableArray<string> Cards { get; init; } = [];
    /// <summary>The engine's events it shows. A <see cref="CardMomentPresentation"/> with one of these numbers belongs to this step.</summary>
    public ImmutableArray<int> Events { get; init; } = [];
    /// <summary>How much of its time at its end shows nothing new: what it says stays that long because the same card has more to say next.</summary>
    public int Rest { get; init; }
    public int End => Start + Time;
}

public enum MotionOutcome
{
    /// <summary>There is something to play.</summary>
    Play,
    /// <summary>Nothing moved: the same board, or only its words or choices changed.</summary>
    Nothing,
    /// <summary>Show the published board at once; <see cref="MotionPlan.Why"/> says why.</summary>
    Jump,
}

/// <summary>
/// How the table gets from the board it shows to the one just published (Milestone 7 A1): which cards move, where, and in what order. It holds no UI types and
/// decides nothing: the published board is always the end (<see cref="End"/>), and a table that cannot or need not play the plan shows that.
/// </summary>
public sealed record MotionPlan(MotionOutcome Outcome, MotionBoard End)
{
    public ImmutableArray<MotionStep> Steps { get; init; } = [];
    /// <summary>Why the table jumps, for the log.</summary>
    public string? Why { get; init; }
    /// <summary>
    /// Changes that the boards show and no event explained. They happen with the last step, so the end is right all the same; the coverage check requires that
    /// there are none for a released card.
    /// </summary>
    public ImmutableArray<string> Unexplained { get; init; } = [];
    /// <summary>Changes that have no motion on purpose (<see cref="MotionPlanner.Quiet"/>).</summary>
    public ImmutableArray<string> Quiet { get; init; } = [];
    /// <summary>How long it plays, in milliseconds.</summary>
    public int Length => Steps.IsEmpty ? 0 : Steps.Max(s => s.End);
}
