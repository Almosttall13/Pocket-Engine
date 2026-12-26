using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>Where a candidate goes in the opening placement: back to the hand, the Active slot, or the Bench.</summary>
public enum OpeningPlace { Hand, Active, Bench }

/// <summary>
/// The opening placement being built: the Active and the Bench, read from the session's draft. A move gives the next placement for the
/// engine to validate; nothing here knows a card, and the Bench size is the engine's. The Bench fills from its first spot, without gaps.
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
    public static OpeningDraft Of(OpeningPresentation opening, ClientSession? session) => new(session?.OpeningPlacement, opening.BenchLimit);

    /// <summary>Whether the card is placed, as the Active or on the Bench.</summary>
    public bool IsPlaced(string id) => Active == id || Bench.Contains(id);
    /// <summary>Whether a tap on a card in the hand can place it: a spot is empty.</summary>
    public bool HasRoom => Active.Length == 0 || Bench.Length < BenchLimit;

    /// <summary>Where a tap sends a candidate: a placed card goes back to the hand; otherwise it fills the Active, then the next Bench place.</summary>
    public OpeningPlace TapTarget(string id) => IsPlaced(id) ? OpeningPlace.Hand : Active.Length == 0 ? OpeningPlace.Active : OpeningPlace.Bench;

    /// <summary>
    /// The placement after moving <paramref name="id"/> to <paramref name="to"/>. A spot that is taken gives its card for this one: that card goes where
    /// this one came from, another spot or the hand. A card sent to an empty Bench spot, or to the Bench without a spot, joins its end.
    /// </summary>
    /// <param name="number">The Bench spot, from 1; 0 for the Bench as a whole.</param>
    /// <returns>Null when nothing moves: the card is there already, or the Bench is full.</returns>
    public PlaceOpeningIntent? Move(string id, OpeningPlace to, int number = 0)
    {
        string there = to == OpeningPlace.Active ? Active : to == OpeningPlace.Bench && number >= 1 && number <= Bench.Length ? Bench[number - 1] : "";
        if (there == id || to == OpeningPlace.Hand && !IsPlaced(id)) return null;
        if (there.Length > 0)
        {
            string Trade(string card) => card == there ? id : card == id ? there : card;
            return new PlaceOpeningIntent(Trade(Active), [.. Bench.Select(Trade)]);
        }
        var bench = Bench.Remove(id);
        if (to == OpeningPlace.Bench)
        {
            if (bench.Length >= BenchLimit) return null;
            bench = bench.Add(id);
            if (bench.SequenceEqual(Bench)) return null;
        }
        return new PlaceOpeningIntent(to == OpeningPlace.Active ? id : Active == id ? "" : Active, bench);
    }

    /// <summary>
    /// The board while <paramref name="model"/> asks for the opening placement, with the cards placed so far on their spots and out of the hand: what the player
    /// sees, before the engine knows of it. Any other board is returned as it is.
    /// </summary>
    public static BattlefieldPresentation Placed(BattlefieldPresentation model, PlaceOpeningIntent? placement)
    {
        if (placement == null || model.Decision?.Opening is not { } opening) return model;
        var draft = new OpeningDraft(placement, opening.BenchLimit);
        CardPresentation? Card(string id) => model.Hand.Cards.FirstOrDefault(c => c.InstanceId == id) is { } card ? card with { MaxHp = card.MaxHp ?? card.Face?.PrintedHp } : null;
        var hand = model.Hand.Cards.RemoveAll(c => draft.IsPlaced(c.InstanceId));
        if (hand.Length == model.Hand.Cards.Length) return model;
        return model with
        {
            Hand = new(hand),
            Player = model.Player with
            {
                HandCount = model.Player.HandCount - (model.Hand.Cards.Length - hand.Length),
                Active = model.Player.Active with { Pokemon = Card(draft.Active) },
                Bench = [.. model.Player.Bench.Select((slot, i) => slot with { Pokemon = i < draft.Bench.Length ? Card(draft.Bench[i]) : null })],
            },
        };
    }
}
