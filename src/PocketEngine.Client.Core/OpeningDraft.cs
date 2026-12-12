using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>Where a candidate goes in the opening placement: back to the hand, the Active slot, or the Bench.</summary>
public enum OpeningPlace { Hand, Active, Bench }

/// <summary>
/// The opening placement being built: the Active and the Bench, read from the session's draft. A move gives the next placement for the
/// engine to validate; nothing here knows a card, and the Bench size is the engine's.
/// </summary>
public sealed class OpeningDraft
{
    /// <summary>The Active's instance id, or empty while no Active is placed.</summary>
    public string Active { get; }
    public ImmutableArray<string> Bench { get; }
    public int BenchLimit { get; }

    public OpeningDraft(PlaceOpeningIntent? draft, int benchLimit)
    {
        Active = draft?.ActiveId ?? "";
        Bench = draft == null || draft.BenchIds.IsDefault ? [] : draft.BenchIds;
        BenchLimit = benchLimit;
    }

    /// <summary>The placement the session holds for <paramref name="opening"/> (none placed when the session has no draft).</summary>
    public static OpeningDraft Of(OpeningPresentation opening, ClientSession? session) => new(session?.OpeningDraft, opening.BenchLimit);

    /// <summary>Whether the card is placed, as the Active or on the Bench.</summary>
    public bool IsPlaced(string id) => Active == id || Bench.Contains(id);

    /// <summary>Where a tap sends a candidate: a placed card goes back to the hand; otherwise it fills the Active, then the next Bench place.</summary>
    public OpeningPlace TapTarget(string id) => IsPlaced(id) ? OpeningPlace.Hand : Active.Length == 0 ? OpeningPlace.Active : OpeningPlace.Bench;

    /// <summary>
    /// The placement after moving <paramref name="id"/> to <paramref name="to"/>: a card made Active replaces the one there (which goes back to
    /// the hand), a card sent to the Bench joins its end. Null when nothing moves, because the Bench is full.
    /// </summary>
    public PlaceOpeningIntent? Move(string id, OpeningPlace to)
    {
        if (to == OpeningPlace.Bench && !Bench.Contains(id) && Bench.Length >= BenchLimit) return null; // the Bench is full: nothing moves
        string active = Active == id ? "" : Active;
        var bench = Bench.Remove(id);
        if (to == OpeningPlace.Active) active = id;
        else if (to == OpeningPlace.Bench) bench = bench.Add(id);
        return new PlaceOpeningIntent(active, bench);
    }
}
