using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>Where the table's surface is in its life (Milestone 4 B2, audit §4.3). <see cref="SceneTransitions.Surface"/> lists every move.</summary>
public enum SurfaceState
{
    /// <summary>No view on screen: before the first attach and after a detach.</summary>
    Detached,
    /// <summary>Attached, waiting for the packaged content (cards, art, prepared matches).</summary>
    Loading,
    /// <summary>The table is drawn and live.</summary>
    Ready,
    /// <summary>The app is in the background (Android) or its window is minimized (desktop): nothing is drawn and nothing is admitted.</summary>
    Suspended,
    /// <summary>The content could not be loaded; the table shows why and admits nothing until it is detached.</summary>
    LoadFailed,
}

/// <summary>What moves the surface from one <see cref="SurfaceState"/> to another.</summary>
public enum SurfaceTrigger { Attach, ContentLoaded, ContentFailed, Suspend, Resume, Detach }

/// <summary>Where the match on screen is, as the player sees it (audit §4.3). <see cref="SceneTransitions.Match"/> lists the moves the table expects.</summary>
public enum MatchPhase
{
    /// <summary>The start screen: no match has been started yet.</summary>
    NoMatch,
    /// <summary>A match is being dealt or restored (Start, New match, Play again, a prepared match).</summary>
    Starting,
    /// <summary>You are placing your opening Active and Bench.</summary>
    Opening,
    /// <summary>Nothing for you to do: the opponent is moving, or your answer is being sent.</summary>
    Waiting,
    /// <summary>The engine offers you actions.</summary>
    MyTurn,
    /// <summary>A card or the Energy is selected and the table waits for its target.</summary>
    Targeting,
    /// <summary>The engine asks you to answer a choice (a pick, a confirmation).</summary>
    Choosing,
    /// <summary>The match is over and its result is on screen.</summary>
    Result,
    /// <summary>The controller is closing: the table shows nothing new and admits nothing, for good.</summary>
    Closed,
}

/// <summary>
/// Whether the table admits input for a stamp. It keeps the session's exact rule (<see cref="ClientSession.CanAdmit"/>): input is admitted
/// only for the publication that is actually laid out on screen.
/// </summary>
public enum AdmissionState
{
    /// <summary>Nothing is admitted: no match, no surface, busy, peeking, suspended, closing, a read-only or stale publication, or a load failure.</summary>
    Blocked,
    /// <summary>The publication is not (or no longer) the one laid out on screen: the table waits for its layout to be acknowledged.</summary>
    Unacknowledged,
    /// <summary>Input for this stamp may go to the session.</summary>
    Admitted,
}

/// <summary>What a new render means for the table's local state (invariant 4).</summary>
public enum PublicationChange
{
    /// <summary>The first render on this surface.</summary>
    First,
    /// <summary>The same publication drawn again (a language or text-size change, a resume): inspection, the open drawer and the offer chooser stay.</summary>
    Same,
    /// <summary>A new publication in the same match: inspection, drawers and the offer chooser of the old one close.</summary>
    NewStamp,
    /// <summary>Another match: everything local to the old one is dropped.</summary>
    NewScope,
}

/// <summary>What a render does to the table (Milestone 4 B4, TD-02): only a change of scope rebuilds it.</summary>
public enum SceneChange
{
    /// <summary>The table is drawn from scratch: the first render, another match, a language or text-size change, or the table was replaced meanwhile (paused, loading).</summary>
    Rebuild,
    /// <summary>A new publication in the same match: the stage and the hand are reconciled by instance id, and overlays of the old publication close.</summary>
    Publication,
    /// <summary>The same publication again (a draft edit, targeting, busy): only cues, admission and the layers that follow the session's state are refreshed.</summary>
    Interaction,
}

/// <summary>The rule from a render's <see cref="PublicationChange"/> to its <see cref="SceneChange"/>.</summary>
public static class SceneChanges
{
    /// <param name="publication">What the publication drawn means (<see cref="SceneStateMachine.BeginRender"/>).</param>
    /// <param name="tableReplaced">The table on screen is not the one last drawn (never drawn, paused, loading, or the language or text size changed).</param>
    public static SceneChange Of(PublicationChange publication, bool tableReplaced) =>
        tableReplaced || publication is PublicationChange.First or PublicationChange.NewScope ? SceneChange.Rebuild
        : publication == PublicationChange.NewStamp ? SceneChange.Publication : SceneChange.Interaction;
}

/// <summary>What the scene does after the session changes.</summary>
public enum SceneUpdate
{
    /// <summary>The surface is not live (loading, suspended, detached, failed): nothing is drawn.</summary>
    Ignore,
    /// <summary>Draw the current publication.</summary>
    Render,
    /// <summary>Another match replaced the one on screen: show the loading placeholder, then render.</summary>
    ScopeChanged,
    /// <summary>The controller is closing: show that the match ended and draw nothing more.</summary>
    Closed,
}

/// <summary>What Back or Escape does, in order (invariant 3).</summary>
public enum BackStep
{
    /// <summary>A drag is in progress: it is cancelled and nothing else happens.</summary>
    CancelGesture,
    /// <summary>An overlay (a drawer, an inspected card, the offer chooser) is open: it closes.</summary>
    CloseOverlay,
    /// <summary>A card or the Energy waits for its target: targeting is cancelled.</summary>
    CancelTargeting,
    /// <summary>The player is peeking at the board under a choice: the choice comes back.</summary>
    LeavePeek,
    /// <summary>A required choice is pending: Back never abandons it.</summary>
    KeepChoice,
    /// <summary>Nothing is open.</summary>
    Nothing,
}

/// <summary>A surface move from <see cref="SceneTransitions.Surface"/>.</summary>
public readonly record struct SurfaceTransition(SurfaceState From, SurfaceTrigger Trigger, SurfaceState To, string Meaning);

/// <summary>A match-phase move from <see cref="SceneTransitions.Match"/>.</summary>
public readonly record struct MatchTransition(MatchPhase From, MatchPhase To, string Meaning);

/// <summary>
/// The transition tables (Milestone 4 B2), published in <c>docs/client/architecture/scene-state-machine.md</c>; a portable test keeps the page
/// and these tables the same.
/// </summary>
public static class SceneTransitions
{
    /// <summary>Every surface move. A trigger that is not listed for the current state is ignored and leaves the state as it is.</summary>
    public static ImmutableArray<SurfaceTransition> Surface { get; } =
    [
        new(SurfaceState.Detached, SurfaceTrigger.Attach, SurfaceState.Loading, "the view is attached to a window or activity"),
        new(SurfaceState.Loading, SurfaceTrigger.ContentLoaded, SurfaceState.Ready, "the packaged content is loaded: the session's surface is attached and the table is drawn"),
        new(SurfaceState.Loading, SurfaceTrigger.ContentFailed, SurfaceState.LoadFailed, "the content could not be loaded"),
        new(SurfaceState.Loading, SurfaceTrigger.Detach, SurfaceState.Detached, "detached before the content arrived; the late content is dropped"),
        new(SurfaceState.Ready, SurfaceTrigger.Suspend, SurfaceState.Suspended, "the app went to the background (Android) or the window was minimized (desktop)"),
        new(SurfaceState.Ready, SurfaceTrigger.Detach, SurfaceState.Detached, "the view left the window"),
        new(SurfaceState.Suspended, SurfaceTrigger.Resume, SurfaceState.Ready, "back in the foreground: the session synchronizes, then the table is drawn again"),
        new(SurfaceState.Suspended, SurfaceTrigger.Detach, SurfaceState.Detached, "the view left the window while paused"),
        new(SurfaceState.LoadFailed, SurfaceTrigger.Detach, SurfaceState.Detached, "the failed view left the window"),
    ];

    /// <summary>
    /// The match-phase moves the table expects. The phase is read from the session after every change (<see cref="MatchPhases.Of"/>); a move
    /// not listed here is reported to the scene's observer as unexpected, and the phase still follows the session.
    /// </summary>
    public static ImmutableArray<MatchTransition> Match { get; } = BuildMatch();

    private static ImmutableArray<MatchTransition> BuildMatch()
    {
        var moves = ImmutableArray.CreateBuilder<MatchTransition>();
        void Add(MatchPhase from, MatchPhase to, string meaning) => moves.Add(new(from, to, meaning));
        Add(MatchPhase.NoMatch, MatchPhase.Starting, "Start, New match or a prepared match");
        Add(MatchPhase.Starting, MatchPhase.NoMatch, "the start did not deal a match");
        Add(MatchPhase.Starting, MatchPhase.Opening, "a new match was dealt: your opening placement");
        Add(MatchPhase.Starting, MatchPhase.Waiting, "the opponent moves first");
        Add(MatchPhase.Starting, MatchPhase.MyTurn, "a prepared match starts on your turn");
        Add(MatchPhase.Starting, MatchPhase.Choosing, "a prepared match starts on a pending choice");
        Add(MatchPhase.Starting, MatchPhase.Result, "a prepared match is already over");
        Add(MatchPhase.Opening, MatchPhase.Waiting, "Start was pressed: the placement is sent");
        Add(MatchPhase.Waiting, MatchPhase.Opening, "the placement was refused, or the opponent placed first");
        Add(MatchPhase.Waiting, MatchPhase.MyTurn, "a publication offers you actions");
        Add(MatchPhase.Waiting, MatchPhase.Choosing, "a choice is raised (on either turn)");
        Add(MatchPhase.Waiting, MatchPhase.Targeting, "an answer that kept the selected card was refused");
        Add(MatchPhase.MyTurn, MatchPhase.Targeting, "a card or the Energy is selected");
        Add(MatchPhase.MyTurn, MatchPhase.Choosing, "a publication with a pending choice");
        Add(MatchPhase.MyTurn, MatchPhase.Waiting, "End Turn or an action was sent");
        Add(MatchPhase.Targeting, MatchPhase.MyTurn, "the target was cancelled");
        Add(MatchPhase.Targeting, MatchPhase.Waiting, "the target was sent");
        Add(MatchPhase.Choosing, MatchPhase.Waiting, "the answer was sent");
        Add(MatchPhase.Choosing, MatchPhase.MyTurn, "the choice was answered and your turn goes on");
        foreach (var live in new[] { MatchPhase.Opening, MatchPhase.Waiting, MatchPhase.MyTurn, MatchPhase.Targeting, MatchPhase.Choosing })
        {
            Add(live, MatchPhase.Result, "the match ended (a Knockout, deck-out or concede)");
            Add(live, MatchPhase.Starting, "New match replaces the match on screen");
        }
        Add(MatchPhase.Result, MatchPhase.Starting, "Play again or New match");
        foreach (var phase in Enum.GetValues<MatchPhase>().Where(p => p != MatchPhase.Closed))
            Add(phase, MatchPhase.Closed, "the controller is closing");
        return moves.ToImmutable();
    }

    /// <summary>Whether <paramref name="from"/> → <paramref name="to"/> is in <see cref="Match"/>.</summary>
    public static bool Expected(MatchPhase from, MatchPhase to) => Match.Any(m => m.From == from && m.To == to);
}

/// <summary>What the session tells the scene about the match, in one snapshot. Language-independent.</summary>
/// <param name="Started">A match has been started on this session (it stays true across New match).</param>
/// <param name="Starting">A start is in progress.</param>
/// <param name="Sending">An answer or action is being sent to the engine.</param>
/// <param name="Closing">The controller is closing.</param>
/// <param name="Targeting">A card or the Energy waits for its target.</param>
/// <param name="HasResult">The publication carries the match's result.</param>
/// <param name="HasOpening">Your opening placement is pending.</param>
/// <param name="HasChoice">A choice is pending for you.</param>
/// <param name="HasActions">The publication offers you actions (it is writable and current).</param>
public readonly record struct SceneFacts(bool Started, bool Starting, bool Sending, bool Closing, bool Targeting,
    bool HasResult, bool HasOpening, bool HasChoice, bool HasActions)
{
    /// <summary>The facts of a presentation, with the session's own flags.</summary>
    public static SceneFacts Of(BattlefieldPresentation? model, bool started, bool starting, bool sending, bool closing, bool targeting) => new(
        started, starting, sending, closing, targeting, model?.Result != null, model?.Decision?.Opening != null, model?.Decision?.Choice != null,
        model is { IsReadOnly: false, IsStale: false, Decision: { } decision } && !decision.Actions.IsEmpty);
}

/// <summary>Reads the match phase from the session's facts.</summary>
public static class MatchPhases
{
    /// <summary>
    /// The phase the facts describe. Closing wins over everything, then a start in progress, then no match, then a result. While an answer is
    /// being sent the table waits whatever decision is still on screen.
    /// </summary>
    public static MatchPhase Of(SceneFacts facts) =>
        facts.Closing ? MatchPhase.Closed
        : facts.Starting ? MatchPhase.Starting
        : !facts.Started ? MatchPhase.NoMatch
        : facts.HasResult ? MatchPhase.Result
        : facts.Sending ? MatchPhase.Waiting
        : facts.HasOpening ? MatchPhase.Opening
        : facts.HasChoice ? MatchPhase.Choosing
        : facts.HasActions ? facts.Targeting ? MatchPhase.Targeting : MatchPhase.MyTurn
        : MatchPhase.Waiting;
}

/// <summary>The order Back and Escape follow (invariant 3).</summary>
public static class SceneBack
{
    /// <summary>
    /// The one step Back takes: a drag first, then an open overlay, then targeting, then peeking. A pending choice is never abandoned.
    /// </summary>
    public static BackStep Next(bool gesture, bool overlay, bool targeting, bool peeking, bool choicePending) =>
        gesture ? BackStep.CancelGesture
        : overlay ? BackStep.CloseOverlay
        : targeting ? BackStep.CancelTargeting
        : peeking ? BackStep.LeavePeek
        : choicePending ? BackStep.KeepChoice
        : BackStep.Nothing;

    /// <summary>
    /// Whether the platform's Back (Android) is the table's to handle: whenever <see cref="Next"/> has a step to take (a gesture to cancel, an
    /// overlay to close, targeting to cancel, peeking to leave). Otherwise the platform handles it (leaving the app). Both read the same
    /// order, so the table never lets the platform take a Back that its own order would have used.
    /// </summary>
    public static bool Handles(bool gesture, bool overlay, bool targeting, bool peeking) =>
        Next(gesture, overlay, targeting, peeking, choicePending: false) != BackStep.Nothing;
}

/// <summary>
/// A scope that ends when the state it was handed out in ends. It replaces the view's generation counter: a closure built for one render (a
/// button's click, an artwork lease) holds that render's token and does nothing once the token is no longer live. A render's token is a child
/// of its surface's, so detaching or suspending the surface ends every render of it.
/// </summary>
public sealed class SceneToken
{
    private readonly SceneToken? _parent;
    private bool _revoked;
    internal SceneToken(SceneToken? parent) => _parent = parent;
    /// <summary>A token that was never live (before the first attach).</summary>
    public static SceneToken None { get; } = Ended();
    private static SceneToken Ended() { var token = new SceneToken(null); token._revoked = true; return token; }
    /// <summary>Whether the state this token was handed out in is still the current one.</summary>
    public bool IsLive => !_revoked && (_parent?.IsLive ?? true);
    /// <summary>A token that ends when this one ends, or earlier when it is revoked itself (a component's drawing that lives across renders).</summary>
    public SceneToken Child() => new(this);
    /// <summary>Ends this token and every token under it.</summary>
    public void Revoke() => _revoked = true;
}
