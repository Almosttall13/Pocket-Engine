using System.Collections.Immutable;

namespace PocketEngine.Client.Core;

/// <summary>
/// What the player meant (client audit §4.4): the same for mouse, touch, pen and keys. The router produces the first group from gestures;
/// the table's explicit controls (End Turn, Start, OK, an action row) dispatch the second group themselves, so every session operation
/// goes through the coordinator as an intent with a correlation id.
/// </summary>
public enum IntentKind
{
    /// <summary>Nothing: the gesture means nothing here (or a control handles it itself).</summary>
    None,
    /// <summary>A sideways drag on the hand: the hand scrolls, nothing is carried.</summary>
    Pan,
    /// <summary>Open the card's pinned inspection (with its action rows when it has any).</summary>
    Inspect,
    /// <summary>Show the read-only Full preview (hover or hold).</summary>
    Preview,
    /// <summary>Close the read-only preview.</summary>
    ClosePreview,
    /// <summary>Raise the hand card under the mouse.</summary>
    Highlight,
    /// <summary>The mouse left a card: lower it and close its preview.</summary>
    Unhover,
    /// <summary>Open the collapsed hand (the first touch hold on it).</summary>
    ExpandHand,
    /// <summary>A press away from the hand collapses it.</summary>
    CollapseHand,
    /// <summary>Select a hand card's offered play; it then waits for its target.</summary>
    SelectSource,
    /// <summary>Select a hand card's offered play that needs no target, and inspect the card to show its action.</summary>
    SelectSourceAndInspect,
    /// <summary>Aim the selected card or Energy at this card or empty Bench slot.</summary>
    Target,
    /// <summary>Drop the targeting draft (a tap away from every target).</summary>
    CancelTargeting,
    /// <summary>Tap an opening candidate: it fills the Active, then the Bench, or goes back to the hand.</summary>
    PlaceOpening,
    /// <summary>Pick or unpick a choice candidate.</summary>
    PickEntry,
    /// <summary>Take a pick back out of its numbered slot.</summary>
    ReturnPick,
    /// <summary>Start carrying a hand card to a target (it is selected as the source).</summary>
    CarryCard,
    /// <summary>Start carrying a choice's candidate to the pick slots, or an opening one to a spot on the board or back to the hand.</summary>
    CarryPick,
    /// <summary>Start carrying this turn's Energy from the orb.</summary>
    CarryEnergy,
    /// <summary>Drag a row of cards sideways: it follows the pointer until it is let go.</summary>
    DragRow,
    /// <summary>The carried card or Energy was dropped on one eligible target: submit its one offer.</summary>
    Submit,
    /// <summary>The drop matched several offers: show the chooser.</summary>
    ChooseOffer,
    /// <summary>The carried card was dropped in the play zone with one play offer: play it.</summary>
    Play,
    /// <summary>The play zone holds several play offers: show the chooser.</summary>
    ChoosePlay,
    /// <summary>A carried candidate was let go on a pick slot.</summary>
    DropPick,
    /// <summary>A carried card was let go on the stage away from every target: it waits at the edge, still selected.</summary>
    Park,
    /// <summary>The carry ended without a drop.</summary>
    CancelGesture,
    /// <summary>One step back, in the state machine's order (invariant 3).</summary>
    Back,
    /// <summary>Close the open drawer or inspection.</summary>
    CloseOverlay,
    /// <summary>Hide the error notice.</summary>
    DismissNotice,

    // ----- Explicit controls -----

    /// <summary>Tap the Energy orb: select this turn's Energy.</summary>
    SelectEnergy,
    /// <summary>The Active's Retreat row: ask on the board which Benched Pokémon takes its place, then, when there is a choice, which Energy pays.</summary>
    SelectRetreat,
    /// <summary>End Turn (or Start before a match).</summary>
    EndTurn,
    /// <summary>A usable action row or offered action: submit its offer.</summary>
    SubmitOffer,
    /// <summary>Edit the pending choice's answer (a list pill, Yes, No, a stepper).</summary>
    EditChoice,
    /// <summary>OK on a choice.</summary>
    SubmitChoice,
    /// <summary>Edit the opening placement.</summary>
    EditOpening,
    /// <summary>Start on the opening placement.</summary>
    SubmitOpening,
    /// <summary>Start a match: New match's Start, Play again, a prepared match.</summary>
    StartMatch,
    /// <summary>Concede the match.</summary>
    Concede,
    /// <summary>The table's own work: attaching to the session, resuming after a pause.</summary>
    Lifecycle,
}

/// <summary>One intent: its kind and the card, Bench number or answer it is about.</summary>
public sealed record Intent(IntentKind Kind, string? CardId = null, int? Bench = null, string? Entry = null)
{
    public static readonly Intent None = new(IntentKind.None);
    public static Intent Of(IntentKind kind, InputTarget target) => new(kind, target.CardId, target.Number, target.Entry);
}

/// <summary>
/// The table's facts the router reads, from the scene state machine, the session and the drafts on screen. Card questions take the card's
/// instance id.
/// </summary>
public interface IIntentFacts
{
    /// <summary>The render the gesture began on is the one on screen (its token is live).</summary>
    bool Live { get; }
    /// <summary>The match phase the state machine reads from the session.</summary>
    MatchPhase Phase { get; }
    /// <summary>A match has been started (before that, Start and the prepared matches are all there is).</summary>
    bool Started { get; }
    /// <summary>Input is admitted for the publication on screen (A4).</summary>
    bool Admitted { get; }
    /// <summary>A card or the Energy waits for its target.</summary>
    bool Targeting { get; }
    /// <summary>The overlay is up (a drawer, inspection or the offer chooser).</summary>
    bool OverlayVisible { get; }
    /// <summary>The overlay holds a drawer or an inspection (which a backdrop tap closes).</summary>
    bool OverlayClosable { get; }
    /// <summary>The hand is shown whole.</summary>
    bool HandExpanded { get; }
    /// <summary>The pending choice is drawn as a hand pick (the hand stays open).</summary>
    bool HandPick { get; }
    /// <summary>A card choice is answered by tapping cards on the board or in the hand.</summary>
    bool PicksOnTable { get; }
    /// <summary>Candidates can be carried to slots (the opening's spots on the board, or the numbered slots of a list or hand pick that is not a quantity).</summary>
    bool PicksBySlot { get; }
    /// <summary>The choice is hidden by the eye button.</summary>
    bool Peeking { get; }
    /// <summary>This turn's Energy can be attached now.</summary>
    bool CanAttachEnergy { get; }
    /// <summary>The card (or, with a null card, the empty Bench slot) is an eligible target of the current targeting draft.</summary>
    bool IsTarget(string? card, int? emptyBench);
    /// <summary>The card is a candidate of the pending choice or opening.</summary>
    bool IsCandidate(string card);
    /// <summary>The hand card has an offered play.</summary>
    bool IsPlayable(string card);
    /// <summary>The hand card's offered play needs a target (a Pokémon or a Bench slot).</summary>
    bool NeedsTarget(string card);
}

/// <summary>One row of the routing table: a gesture on some kinds of target, a condition on the table's facts, and the intent it means.</summary>
public sealed record IntentRule(GestureKind Gesture, ImmutableArray<TargetKind> Targets, string When, IntentKind Intent, string Row,
    Func<IIntentFacts, Gesture, bool> Test)
{
    public bool Matches(Gesture gesture, IIntentFacts facts) =>
        gesture.Kind == Gesture && (Targets.IsEmpty || Targets.Contains(gesture.Target.Kind)) && Test(facts, gesture);
}

/// <summary>
/// Gesture, target and the table's facts to an intent (Milestone 4 B3, TD-09). The rules are an ordered table: the first rule that matches
/// wins, and a gesture no rule matches means nothing. The table is published on the input page and checked against it; its tests follow
/// the design package's interaction table. No pointer kind reaches the router.
/// </summary>
public static class IntentRouter
{
    private static readonly ImmutableArray<TargetKind> Any = [];
    private static readonly ImmutableArray<TargetKind> Cards = [TargetKind.HandCard, TargetKind.BoardCard, TargetKind.ParkedCard, TargetKind.CandidateCard, TargetKind.ShownCard];
    private static readonly ImmutableArray<TargetKind> Play = [TargetKind.HandCard, TargetKind.BoardCard];
    private static readonly ImmutableArray<TargetKind> Hand = [TargetKind.HandCard];

    private static IntentRule Rule(GestureKind gesture, ImmutableArray<TargetKind> targets, string when, IntentKind intent, string row,
        Func<IIntentFacts, Gesture, bool>? test = null) => new(gesture, targets, when, intent, row, test ?? ((_, _) => true));

    private static string Card(Gesture g) => g.Target.CardId ?? "";

    /// <summary>The routing table, in order.</summary>
    public static ImmutableArray<IntentRule> Rules { get; } =
    [
        // Back and cancellation come first: they apply to anything.
        Rule(GestureKind.Back, Any, "always", IntentKind.Back, "Draft: Escape, right-click, Android Back"),
        Rule(GestureKind.Cancel, Any, "always", IntentKind.CancelGesture, "Pointer cancellation, second pointer or focus loss"),
        Rule(GestureKind.Down, Any, "away from the hand, hand expanded, not a hand pick", IntentKind.CollapseHand, "Hand holds",
            (f, g) => g.Target.Kind is not (TargetKind.HandCard or TargetKind.HandArea) && f.HandExpanded && !f.HandPick),

        // Hover (mouse) and hold (touch, pen): the read-only preview, and the hand's two-hold rule.
        Rule(GestureKind.HoverEnter, Hand, "always", IntentKind.Highlight, "Visible card: desktop hover"),
        Rule(GestureKind.HoverExit, Cards, "always", IntentKind.Unhover, "Visible card: desktop hover"),
        Rule(GestureKind.Hover, Cards, "live", IntentKind.Preview, "Visible card: desktop hover", (f, _) => f.Live),
        Rule(GestureKind.HoverEnd, Cards, "always", IntentKind.ClosePreview, "Visible card: desktop hover"),
        Rule(GestureKind.Hold, Hand, "live, hand collapsed", IntentKind.ExpandHand, "Hand holds", (f, _) => f.Live && !f.HandExpanded),
        Rule(GestureKind.Hold, Cards, "live", IntentKind.Preview, "Visible card: touch hold", (f, _) => f.Live),
        Rule(GestureKind.HoldEnd, Cards, "always", IntentKind.ClosePreview, "Visible card: touch hold"),

        // Taps on what is not a card.
        Rule(GestureKind.Tap, [TargetKind.Backdrop], "drawer or inspection open", IntentKind.CloseOverlay, "Read-only or opponent card: tap/click", (f, _) => f.OverlayClosable),
        Rule(GestureKind.Tap, [TargetKind.Backdrop], "targeting", IntentKind.Back, "Parked draft: tap outside", (f, _) => f.Targeting),
        Rule(GestureKind.Tap, [TargetKind.Background, TargetKind.HandArea], "targeting, no overlay", IntentKind.CancelTargeting, "Parked draft: tap outside",
            (f, _) => f.Targeting && !f.OverlayVisible),
        Rule(GestureKind.Tap, [TargetKind.Notice], "always", IntentKind.DismissNotice, "Submission or displayed-state catch-up"),
        Rule(GestureKind.Tap, [TargetKind.EmptyBench], "live, targeting, eligible", IntentKind.Target, "Parked draft: tap an eligible target",
            (f, g) => f.Live && f.Targeting && f.IsTarget(null, g.Target.Number)),
        Rule(GestureKind.Tap, [TargetKind.EmptyBench], "live, targeting", IntentKind.CancelTargeting, "Parked draft: tap outside", (f, _) => f.Live && f.Targeting),
        Rule(GestureKind.Tap, [TargetKind.ParkedCard, TargetKind.ShownCard], "live", IntentKind.Inspect, "Read-only or opponent card: tap/click", (f, _) => f.Live),
        Rule(GestureKind.Tap, [TargetKind.CandidateCard], "live", IntentKind.PickEntry, "Required engine pending choice", (f, _) => f.Live),
        Rule(GestureKind.Tap, [TargetKind.ChoiceSlotCard], "live", IntentKind.ReturnPick, "Choice cardinality", (f, _) => f.Live),

        // Taps on cards in the hand and in play.
        Rule(GestureKind.Tap, Play, "not live", IntentKind.None, "Token/scope change", (f, _) => !f.Live),
        Rule(GestureKind.Tap, Play, "no match, or not admitted", IntentKind.Inspect, "Submission or displayed-state catch-up", (f, _) => !f.Started || !f.Admitted),
        Rule(GestureKind.Tap, Play, "targeting, eligible", IntentKind.Target, "Parked draft: tap an eligible target", (f, g) => f.Targeting && f.IsTarget(Card(g), null)),
        Rule(GestureKind.Tap, Play, "targeting", IntentKind.CancelTargeting, "Parked draft: tap outside", (f, _) => f.Targeting),
        Rule(GestureKind.Tap, Play, "phase Opening, candidate", IntentKind.PlaceOpening, "Required engine pending choice", (f, g) => f.Phase == MatchPhase.Opening && f.IsCandidate(Card(g))),
        Rule(GestureKind.Tap, Play, "picks on the table, candidate", IntentKind.PickEntry, "Required engine pending choice", (f, g) => f.PicksOnTable && f.IsCandidate(Card(g))),
        Rule(GestureKind.Tap, Hand, "playable, needs a target", IntentKind.SelectSource, "Current own card: tap/click", (f, g) => f.IsPlayable(Card(g)) && f.NeedsTarget(Card(g))),
        Rule(GestureKind.Tap, Hand, "playable", IntentKind.SelectSourceAndInspect, "Current own card: tap/click", (f, g) => f.IsPlayable(Card(g))),
        Rule(GestureKind.Tap, Play, "otherwise", IntentKind.Inspect, "Read-only or opponent card: tap/click"),

        // Drags: a sideways hand drag pans; candidates go to slots; offered hand cards and the Energy go to targets.
        Rule(GestureKind.DragStart, Hand, "sideways", IntentKind.Pan, "Own hand card: drag", (_, g) => g.Horizontal),
        Rule(GestureKind.DragStart, [TargetKind.HandCard, TargetKind.BoardCard, TargetKind.CandidateCard], "live, admitted, candidate, picks by slot, not peeking",
            IntentKind.CarryPick, "Own hand card: drag", (f, g) => f.Live && f.Admitted && !f.Peeking && f.PicksBySlot && f.IsCandidate(Card(g))),
        Rule(GestureKind.DragStart, Hand, "live, admitted, playable", IntentKind.CarryCard, "Own hand card: drag", (f, g) => f.Live && f.Admitted && f.IsPlayable(Card(g))),
        Rule(GestureKind.DragStart, [TargetKind.EnergyOrb], "Energy attachable", IntentKind.CarryEnergy, "Own hand card: drag", (f, _) => f.CanAttachEnergy),

        Rule(GestureKind.DragStart, [TargetKind.CardRow], "always", IntentKind.DragRow, "Deck editor: drag the deck's row"),

        // Drops: the hit tester's findings decide.
        Rule(GestureKind.Drop, Any, "candidate on a pick slot, admitted", IntentKind.DropPick, "Draft: release on one unambiguous eligible target",
            (_, g) => g.Drop is { Carry: CarryKind.Pick, OnPickSlot: true, StampAdmitted: true }),
        Rule(GestureKind.Drop, Any, "candidate elsewhere", IntentKind.None, "Draft: release inside the stage away from an eligible target", (_, g) => g.Drop?.Carry == CarryKind.Pick),
        Rule(GestureKind.Drop, Any, "publication changed", IntentKind.CancelTargeting, "Token/scope change", (_, g) => g.Drop is not { StampAdmitted: true }),
        Rule(GestureKind.Drop, Any, "outside the stage", IntentKind.CancelTargeting, "Draft: release outside the stage", (_, g) => g.Drop is { InsideStage: false }),
        Rule(GestureKind.Drop, Any, "one offer", IntentKind.Submit, "Draft: release on one unambiguous eligible target", (_, g) => g.Drop is { TargetOffers: 1 }),
        Rule(GestureKind.Drop, Any, "several offers", IntentKind.ChooseOffer, "Drop hit testing", (_, g) => g.Drop is { TargetOffers: > 1 }),
        Rule(GestureKind.Drop, Any, "Energy off every target", IntentKind.CancelTargeting, "Draft: release inside the stage away from an eligible target",
            (_, g) => g.Drop?.Carry == CarryKind.Energy),
        Rule(GestureKind.Drop, Any, "play zone, one play", IntentKind.Play, "Draft: release on one unambiguous eligible target", (_, g) => g.Drop is { InPlayZone: true, PlayOffers: 1 }),
        Rule(GestureKind.Drop, Any, "play zone, several plays", IntentKind.ChoosePlay, "Drop hit testing", (_, g) => g.Drop is { InPlayZone: true, PlayOffers: > 1 }),
        Rule(GestureKind.Drop, Any, "otherwise", IntentKind.Park, "Draft: release inside the stage away from an eligible target"),
    ];

    /// <summary>The intent a gesture means: the first rule that matches, or <see cref="Intent.None"/>.</summary>
    public static Intent Route(Gesture gesture, IIntentFacts facts) => Match(gesture, facts) is { } rule ? Intent.Of(rule.Intent, gesture.Target) : Intent.None;

    /// <summary>The rule that decides a gesture, or null when none does.</summary>
    public static IntentRule? Match(Gesture gesture, IIntentFacts facts)
    {
        foreach (var rule in Rules) if (rule.Matches(gesture, facts)) return rule;
        return null;
    }
}
