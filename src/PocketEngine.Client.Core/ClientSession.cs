using System.Collections.Immutable;
using System.Globalization;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

public readonly record struct DisplayStamp(ViewScope Scope, long Revision, int EventCursor, DecisionToken? Token)
{
    public static DisplayStamp Of(BattlefieldPresentation model) => new(model.Scope, model.Revision, model.EventCursor, model.Token);
}

/// <summary>Thin UI adapter over the existing App controller. One survives Android activity recreation.</summary>
public sealed partial class ClientSession : ISceneSession
{
    private readonly PreparedMatchCatalog _catalog;
    private readonly TimeProvider _clock;
    private DisplayStamp? _displayed;
    private long _surface, _pendingSince;
    private bool _active, _sending, _validating, _starting;
    private BattlefieldPresentation? _english, _spanish;
    // Only the language on screen is projected when the controller publishes; the other is projected when it is first asked for (TD-05).
    private bool _englishCurrent, _spanishCurrent, _shownSpanish;
    public MatchController Controller { get; }
    /// <summary>Which revealed cards the player has closed, kept while the app makes its table again.</summary>
    public RevealLedger Reveals { get; } = new();
    /// <summary>The results of finished matches (Milestone 6 G4). The app keeps them on the device; by default they are not written.</summary>
    public ResultHistory History { get; init; } = ResultHistory.InMemory();
    private SessionId? _recorded;
    public bool Started { get; private set; }
    /// <summary>The prepared match Start loads, then the one last started.</summary>
    public string Scenario { get; private set; }
    /// <summary>The prepared matches the content carries.</summary>
    public System.Collections.Immutable.ImmutableArray<string> Scenarios => _catalog.Scenarios;
    public bool Peeking { get; private set; }
    /// <summary>How long each opponent (AI) move stays on screen before the next; the App's own sessions use app's <c>App.OpponentPacing</c>.</summary>
    public TimeSpan AiPacing { get => Controller.AiPacing; init => Controller.AiPacing = value; }
    public int WatchdogActivations { get; private set; }
    public event Action? Changed;
    public bool Busy => _sending || _validating || _starting || Controller.Busy;
    public bool Active => _active;
    /// <summary>Whether the controller is closing the match: the table shows nothing new and admits nothing.</summary>
    public bool Closing => Controller.Closing;
    /// <summary>Whether the drafted answer (a choice or the opening placement) has passed the engine's validation and can be sent.</summary>
    public bool CanSubmit => Controller.Interaction.CanSubmit;
    /// <summary>The choice answer being drafted, when the pending decision is a choice; null otherwise.</summary>
    public ChoiceAnswer? ChoiceDraftAnswer => (Controller.Interaction.Draft as AnswerChoiceIntent)?.Response;
    /// <summary>Startup markers (Start requested, the session's start time); none by default. The app passes its startup trace.</summary>
    public IClientDiagnostics Diagnostics { get; init; } = ClientDiagnostics.None;
    public string Feedback => Controller.DecisionRefusal ?? Controller.Message;
    /// <summary><see cref="Feedback"/> worded in the table's language, from the controller's message keys.</summary>
    public string FeedbackIn(bool spanish) => (Controller.DecisionRefusalMessage ?? Controller.MessageReference) is { } message
        ? Resolver(spanish).Resolve(message) : Feedback;
    public string ValidationText => ValidationTextIn(false);
    /// <summary>Why the drafted answer cannot be sent yet, in the table's language; empty when it can.</summary>
    public string ValidationTextIn(bool spanish) => Controller.Interaction.Validation is { CanSubmit: false } validation
        ? Resolver(spanish).Resolve(validation.Message) : "";
    private static readonly PocketEngine.App.Presentation.EnglishTextResolver EnglishText = new(CultureInfo.GetCultureInfo("en")), SpanishText = new(CultureInfo.GetCultureInfo("es"));
    private static PocketEngine.App.Presentation.EnglishTextResolver Resolver(bool spanish) => spanish ? SpanishText : EnglishText;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en"), Spanish = CultureInfo.GetCultureInfo("es");
    /// <summary>
    /// The current presentation worded in one language. The language asked for last is the one on screen: it is projected as soon as the
    /// controller publishes; the other is projected only when it is asked for (a Settings switch), and kept until the next publication.
    /// </summary>
    public BattlefieldPresentation? Project(bool spanish)
    {
        _shownSpanish = spanish;
        if (spanish ? _spanishCurrent : _englishCurrent) return spanish ? _spanish : _english;
        return ProjectNow(spanish);
    }
    private BattlefieldPresentation? ProjectNow(bool spanish)
    {
        var model = Controller.ProjectLocale(spanish ? Spanish : English); Projections++;
        if (spanish) { _spanish = model; _spanishCurrent = true; } else { _english = model; _englishCurrent = true; }
        return model;
    }
    /// <summary>How many localized projections this session has made; checks use it to see that only the language on screen is projected.</summary>
    internal int Projections { get; private set; }
    /// <summary>The stamp of the controller's current presentation, the same in either language; null before the first one.</summary>
    public DisplayStamp? CurrentStamp => Controller.Presentation is { } current ? DisplayStamp.Of(current) : null;
    /// <param name="startScenario">The prepared match Start loads; by default a new match when the content carries one, else the prepared turn.</param>
    /// <param name="nextSeed">Seeds for new matches started from decks; random by default. Checks pass a fixed sequence.</param>
    public ClientSession(PreparedMatchCatalog catalog, TimeProvider? clock = null, string? startScenario = null, Func<long>? nextSeed = null)
    {
        _catalog = catalog; _clock = clock ?? TimeProvider.System; Controller = catalog.CreateController(nextSeed);
        // Start deals a new match when the content carries one (the player places their own opening Basics); otherwise the prepared turn.
        Scenario = startScenario ?? (catalog.Scenarios.Contains(ClientScenarios.NewMatch) ? ClientScenarios.NewMatch : ClientScenarios.Default);
        Controller.ViewChanged += () =>
        {
            _englishCurrent = _spanishCurrent = false; _english = _spanish = null;
            if (Controller.Presentation is { } published) { Reveals.Follow(published); Record(published); }
            ProjectNow(_shownSpanish); Notify();
        };
        Controller.ViewSeen = SeenAsync;
        Controller.CommandStateChanged += Notify; Controller.Interaction.Changed += Notify;
    }
    /// <summary>Puts a match that has just ended into the history, once. Prepared matches are left out: they start halfway and name no decks.</summary>
    private void Record(BattlefieldPresentation published)
    {
        if (_starting || !Started || LastDecks == null || _recorded == published.SessionId || Summarize(published) is not { } summary) return;
        _recorded = published.SessionId;
        History.Add(new(_clock.GetUtcNow(), summary));
    }
    /// <summary>The result of <paramref name="model"/>, a match of this session, with the names of its decks; null while it has none.</summary>
    public MatchSummary? Summarize(BattlefieldPresentation model)
    {
        return MatchSummary.Of(model, LastDecks?.PlayerName, LastDecks?.OpponentName) is { } summary ? summary with { Level = LastDecks?.Level } : null;
    }
    private void Notify() { _displayed = null; _pendingSince = _clock.GetTimestamp(); Changed?.Invoke(); }
    public long AttachSurface() { _active = true; _displayed = null; _underway = default; _pendingSince = _clock.GetTimestamp(); return ++_surface; }
    public void DetachSurface(long surface) { if (surface == _surface) { _active = false; _displayed = null; Seen(); } }
    public void Acknowledge(long surface, DisplayStamp stamp)
    {
        if (surface == _surface && _active && Controller.Presentation is { } current && DisplayStamp.Of(current) == stamp) { _displayed = _seen = stamp; _underway = default; Seen(); }
    }
    /// <summary>
    /// The surface plays its way to the current publication, which takes <paramref name="time"/> at most: for that long nothing is wrong when it has not shown it yet.
    /// The display watchdog, and the opponent's next step, wait for it. <see cref="Acknowledge"/> ends it; so does <see cref="TimeSpan.Zero"/>, when the board is
    /// about to be drawn after all.
    /// </summary>
    public void Underway(TimeSpan time) { _underway = time; _pendingSince = _clock.GetTimestamp(); }
    private TimeSpan _underway;
    // The publication the surface showed last, however often the session changed since, and who waits for the next one.
    private DisplayStamp? _seen;
    private TaskCompletionSource? _seeing;
    private void Seen() { _seeing?.TrySetResult(); _seeing = null; }
    /// <summary>Whether a surface has shown this publication, also one that is gone since: a table made again does not play it from the start.</summary>
    public bool HasShown(DisplayStamp stamp) => _seen == stamp;
    /// <summary>
    /// A surface has started to deal this match. The session remembers it, and not the table: Android can make the table again before the cards have landed, when
    /// nothing has been acknowledged yet, and a match is dealt once.
    /// </summary>
    public void DealStarted(SessionId match) => _dealt = match;
    /// <summary>Whether a surface has started to deal this match, also one that is gone since.</summary>
    public bool HasDealt(SessionId match) => _dealt == match;
    private SessionId? _dealt;
    /// <summary>
    /// Waits until the surface has laid out the current publication, which it does once its cards have come to rest. Without a surface there is nothing to wait
    /// for, and one that never answers is waited for as long as the display watchdog does.
    /// </summary>
    private async Task<bool> SeenAsync()
    {
        if (!_active || CurrentStamp is not { } stamp || _seen == stamp) return false;
        var seeing = _seeing ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.WhenAny(seeing.Task, Task.Delay(Watchdog));
        // Cards on their way are waited for as long as they said they take.
        if (!seeing.Task.IsCompleted && _underway > TimeSpan.Zero) await Task.WhenAny(seeing.Task, Task.Delay(_underway));
        return true;
    }
    /// <summary>How long a surface may take to show a publication, beside the time its cards are on their way (<see cref="Underway"/>).</summary>
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(3);
    public bool CanAdmit(DisplayStamp stamp) => Admission(stamp) == AdmissionState.Admitted;
    /// <summary>
    /// The admission rule (A4): blocked without a started match, an attached surface, or while busy, peeking, closing, input-blocked or on a
    /// read-only or stale publication; otherwise admitted only for the current stamp once the surface has acknowledged laying it out.
    /// </summary>
    public AdmissionState Admission(DisplayStamp stamp)
    {
        if (!Started || !_active || Busy || Peeking || Controller.Closing || Controller.InputBlocked
            || Controller.Presentation is not { IsReadOnly: false, IsStale: false } current) return AdmissionState.Blocked;
        return DisplayStamp.Of(current) == stamp && _displayed == stamp ? AdmissionState.Admitted : AdmissionState.Unacknowledged;
    }
    /// <summary>
    /// Whether the match on screen can go on (Milestone 6 G5). While it cannot, <see cref="Admission"/> is blocked and the table says so with a way out:
    /// <see cref="TryAgainAsync"/> when nothing was lost, a new match otherwise.
    /// </summary>
    public MatchTrouble Trouble => !Started || Busy || Controller.Closing || !Controller.InputBlocked ? MatchTrouble.None
        : Controller.CanRetry ? MatchTrouble.Paused : MatchTrouble.Stopped;
    /// <summary>Takes up a paused match again: draws the board that could not be drawn, or asks the opponent again.</summary>
    public Task TryAgainAsync() => Controller.ExecutionContext.InvokeAsync(async () =>
    {
        if (Trouble != MatchTrouble.Paused) return;
        _sending = true; Notify();
        try { await Controller.RecoverAsync(); }
        finally { _sending = false; Notify(); }
    });
    /// <summary>A start (Start, New match, a prepared match) is in progress.</summary>
    public bool Starting => _starting;
    /// <summary>An answer or action is being sent to the engine.</summary>
    public bool Sending => _sending;
    /// <summary>The match as the scene's state machine reads it.</summary>
    public SceneFacts Facts => SceneFacts.Of(Controller.Presentation, Started, _starting, _sending, Controller.Closing, IsTargeting);
    public bool IsTargeting => Controller.Interaction.SelectedHandId != null || Controller.Interaction.EnergyTargeting || Retreating;
    public string? TargetingCard => Controller.Interaction.SelectedHandId;
    public Task SelectSourceAsync(DisplayStamp stamp, string instance) => Controller.ExecutionContext.InvokeAsync(() =>
    {
        if (CanAdmit(stamp) && Controller.Presentation?.Decision?.Actions.Any(a => a.HandCardId == instance) == true) Controller.Interaction.SelectSource(instance, fromHand: true);
        return Task.CompletedTask;
    });
    public Task SelectEnergyAsync(DisplayStamp stamp) => Controller.ExecutionContext.InvokeAsync(() =>
    { if (CanAdmit(stamp)) Controller.Interaction.SetEnergyTargeting(true); return Task.CompletedTask; });
    /// <summary>The Active is to retreat: the Benched Pokémon it can retreat to are the targets.</summary>
    public bool Retreating => Controller.Interaction.RetreatTargeting;
    /// <summary>The Benched Pokémon the Active retreats to, while the player chooses which Energy pays for it.</summary>
    public string? RetreatDestination => Controller.Interaction.RetreatDestinationId;
    /// <summary>The ways to pay for the retreat to <see cref="RetreatDestination"/>; empty before one is chosen.</summary>
    public ImmutableArray<ActionPresentation> RetreatPayments => Targets(RetreatDestination, null);
    /// <summary>Asks where the Active retreats to, or with a destination, which Energy pays for it. Submits nothing.</summary>
    public Task SelectRetreatAsync(DisplayStamp stamp, string? destination = null) => Controller.ExecutionContext.InvokeAsync(() =>
    { if (CanAdmit(stamp)) Controller.Interaction.SelectRetreat(destination); return Task.CompletedTask; });
    public ImmutableArray<ActionPresentation> Targets(string? instance, int? emptyBench)
    {
        var interaction = Controller.Interaction;
        if (interaction.RetreatTargeting) return Controller.Presentation?.Decision is { } retreat ? interaction.RetreatOffers(retreat.Token, instance) : [];
        return Controller.Presentation?.Decision is { } d
            ? interaction.DropOffers(d.Token, interaction.SelectedHandId, interaction.EnergyTargeting, instance, emptyBench) : [];
    }
    /// <summary>The offers that play a hand card without a target on the board: a drop on the play zone makes one of these.</summary>
    public ImmutableArray<ActionPresentation> PlayOffers(string? instance) =>
        Controller.Presentation?.Decision is { } d ? Controller.Interaction.PlayOffers(d.Token, instance) : [];
    public Task CancelTargetAsync() => Controller.ExecutionContext.InvokeAsync(() =>
    {
        if (!Busy && Controller.Presentation?.Decision?.Choice == null) Controller.Interaction.Cancel();
        return Task.CompletedTask;
    });
    public void Peek(bool enabled) { Peeking = enabled; Notify(); }
    public Task StartAsync(string scenario) => Controller.ExecutionContext.InvokeAsync(() => StartCoreAsync(scenario));
    private async Task StartCoreAsync(string scenario)
    {
        if (Busy || Controller.Closing) return;
        var startup = System.Diagnostics.Stopwatch.StartNew();
        Diagnostics.Mark("start-requested");
        _starting = true; Peeking = false; Notify();
        var previous = Controller.Presentation?.SessionId;
        var outcome = Controller.LastOutcome;
        try
        {
            await _catalog.RestoreAsync(Controller, scenario);
            if (Controller.Presentation is { } model && model.SessionId != previous) { Scenario = scenario; Started = true; LastDecks = null; }
            else RequireStarted(outcome);
        }
        finally { _starting = false; Notify(); Diagnostics.Stage("session.start", startup.Elapsed.TotalMilliseconds); }
    }
    /// <summary>The rulesets a new match can be played under, the default first.</summary>
    public System.Collections.Immutable.ImmutableArray<string> RulesetIds => _catalog.RulesetIds;
    /// <summary>The ids of the levels the computer can play a new match at, weakest first.</summary>
    public System.Collections.Immutable.ImmutableArray<string> Levels => [.. _catalog.Levels.All.Select(level => level.Id)];
    /// <summary>The level New match starts on when none was picked before.</summary>
    public string DefaultLevel => _catalog.Levels.DefaultId;
    /// <summary>The ruleset a new match uses when none is named.</summary>
    public string DefaultRulesetId => _catalog.DefaultRulesetId;
    /// <summary>
    /// Starts a new match from decks: you play <paramref name="playerDeckId"/>, the AI plays <paramref name="opponentDeckId"/>, under
    /// <paramref name="rulesetId"/> (the default when null), at <paramref name="level"/>, one of <see cref="Levels"/> (the simple player when null). The engine deals and flips the coin; the first decision is your opening placement.
    /// Ignored while busy. A deck that cannot be played under the ruleset is refused by the catalog (ArgumentException) before anything starts.
    /// </summary>
    public Task StartNewMatchAsync(string playerDeckId, string opponentDeckId, string? rulesetId = null, string? level = null) =>
        Controller.ExecutionContext.InvokeAsync(() => StartNewMatchCoreAsync(playerDeckId, opponentDeckId, rulesetId, level));
    private async Task StartNewMatchCoreAsync(string playerDeckId, string opponentDeckId, string? rulesetId, string? level)
    {
        if (Busy || Controller.Closing) return;
        var startup = System.Diagnostics.Stopwatch.StartNew();
        Diagnostics.Mark("start-requested");
        _starting = true; Peeking = false; Notify();
        var previous = Controller.Presentation?.SessionId;
        var outcome = Controller.LastOutcome;
        try
        {
            string Name(string id) => Decks.FirstOrDefault(d => d.Id == id)?.DisplayName ?? id;
            var decks = new MatchDecks(playerDeckId, opponentDeckId, rulesetId ?? DefaultRulesetId) { PlayerName = Name(playerDeckId), OpponentName = Name(opponentDeckId), Level = level };
            await _catalog.StartAsync(Controller, playerDeckId, opponentDeckId, rulesetId, level, Saved);
            if (Controller.Presentation is { } model && model.SessionId != previous)
            { Started = true; LastDecks = decks; }
            else RequireStarted(outcome);
        }
        finally { _starting = false; Notify(); Diagnostics.Stage("session.start", startup.Elapsed.TotalMilliseconds); }
    }
    /// <summary>
    /// Sits down at one seat of a match whose other player has a table of their own. The other player's moves arrive as they are made; until then the table
    /// waits (<see cref="AwaitingOpponent"/>). Ignored while busy.
    /// </summary>
    public Task JoinAsync(ISharedSeat seat) => Controller.ExecutionContext.InvokeAsync(async () =>
    {
        if (Busy || Controller.Closing) return;
        _starting = true; Peeking = false; Notify();
        var previous = Controller.Presentation?.SessionId;
        var outcome = Controller.LastOutcome;
        try
        {
            await Controller.JoinAsync(seat);
            if (Controller.Presentation is { } model && model.SessionId != previous) { Started = true; LastDecks = null; }
            else RequireStarted(outcome);
        }
        finally { _starting = false; Notify(); }
    });
    /// <summary>Whether the table has nothing to ask because the player at the other table is deciding. Not <see cref="Busy"/>: it can last for minutes, and the menu stays open to the player.</summary>
    public bool AwaitingOpponent => Started && !_starting && Controller.AwaitingOpponent;
    /// <summary>A match that could not be prepared leaves the table as it was, so the start fails out loud: the table shows its error notice and why.</summary>
    private void RequireStarted(OperationOutcome? before)
    {
        if (!Controller.Closing && Controller.LastOutcome is { Succeeded: false } failed && !ReferenceEquals(failed, before))
            throw new InvalidOperationException("The match could not be started (" + failed.Code + ", " + failed.CorrelationId + ").");
    }
    /// <summary>The decks and ruleset of the match on screen when it was started from decks; null for a prepared match.</summary>
    public MatchDecks? LastDecks { get; private set; }
    /// <summary>
    /// Whether the Concede menu item is live: a started match is on screen, it shows no result yet, and the engine would admit a concede (either turn,
    /// even while the AI moves). Once a result is on screen the match is over, so Concede is off however far the controller has caught up.
    /// </summary>
    public bool CanConcede => Started && _active && !_starting && !Controller.Closing && Controller.Presentation is { Result: null } && Controller.CanConcede;
    /// <summary>Gives up the match on screen. Not gated by <see cref="Busy"/>: during the opponent's turn the engine applies it after the move in progress.</summary>
    public Task ConcedeAsync() => Controller.ExecutionContext.InvokeAsync(async () =>
    {
        if (!CanConcede) return;
        Peeking = false;
        await Controller.ConcedeAsync();
        Notify();
    });
    public Task<bool> SubmitAsync(DisplayStamp stamp, ActionId id) => Controller.ExecutionContext.InvokeAsync(() => SubmitCoreAsync(stamp, id));
    private async Task<bool> SubmitCoreAsync(DisplayStamp stamp, ActionId id)
    {
        if (!CanAdmit(stamp) || Controller.Presentation?.Decision is not { } decision || decision.Actions.Count(a => a.Id == id) != 1) return false;
        _sending = true; Notify();
        try { await Controller.SubmitIntentAsync(decision, new SelectActionIntent(id)); return true; }
        finally { _sending = false; Notify(); }
    }
    public Task EditChoiceAsync(DisplayStamp stamp, ChoiceAnswer answer) => Controller.ExecutionContext.InvokeAsync(() => EditChoiceCoreAsync(stamp, answer));
    private async Task EditChoiceCoreAsync(DisplayStamp stamp, ChoiceAnswer answer)
    {
        if (!CanAdmit(stamp) || Controller.Presentation?.Decision is not { Choice: { } choice } decision || choice.ContextId != answer.ContextId) return;
        _validating = true;
        try { await Controller.UpdateDraftAsync(decision.Token, new AnswerChoiceIntent(answer)); }
        finally { _validating = false; Notify(); }
    }
    /// <summary>The opening placement being built (Active and Bench), when the pending decision is the player's setup.</summary>
    public PlaceOpeningIntent? OpeningDraft => Controller.Presentation?.Decision is { Opening: not null } decision && Controller.Interaction.Token == decision.Token
        ? Controller.Interaction.Draft as PlaceOpeningIntent : null;
    /// <summary>
    /// The opening placement to show: the one being built, or the one that was sent, until the next publication has it. The draft is over as soon as the engine
    /// has taken it, and the board that shows it comes after.
    /// </summary>
    public PlaceOpeningIntent? OpeningPlacement => OpeningDraft ?? (_sentOpening is { } sent && Controller.Presentation?.Decision is { Opening: not null } decision && decision.Token == sent.Token ? sent.Placement : null);
    private (DecisionToken Token, PlaceOpeningIntent Placement)? _sentOpening;
    /// <summary>Changes the opening placement through the engine, which validates it (an Active is required, the Bench has a limit).</summary>
    public Task EditOpeningAsync(DisplayStamp stamp, PlaceOpeningIntent draft) => Controller.ExecutionContext.InvokeAsync(async () =>
    {
        if (!CanAdmit(stamp) || Controller.Presentation?.Decision is not { Opening: not null } decision) return;
        _validating = true;
        try { await Controller.UpdateDraftAsync(decision.Token, draft); }
        finally { _validating = false; Notify(); }
    });
    public Task<bool> SubmitOpeningAsync(DisplayStamp stamp) => Controller.ExecutionContext.InvokeAsync(async () =>
    {
        if (!CanAdmit(stamp) || Controller.Presentation?.Decision is not { Opening: not null } decision
            || !Controller.Interaction.CanSubmit || Controller.Interaction.Draft is not PlaceOpeningIntent draft) return false;
        _sentOpening = (decision.Token, draft);
        _sending = true; Notify();
        try { await Controller.SubmitIntentAsync(decision, draft); return true; }
        finally { _sending = false; Notify(); }
    });
    public Task<bool> SubmitChoiceAsync(DisplayStamp stamp) => Controller.ExecutionContext.InvokeAsync(() => SubmitChoiceCoreAsync(stamp));
    private async Task<bool> SubmitChoiceCoreAsync(DisplayStamp stamp)
    {
        if (!CanAdmit(stamp) || Controller.Presentation?.Decision is not { Choice: not null } decision
            || !Controller.Interaction.CanSubmit || Controller.Interaction.Draft is not AnswerChoiceIntent draft) return false;
        _sending = true; Notify();
        try { await Controller.SubmitIntentAsync(decision, draft); return true; }
        finally { _sending = false; Notify(); }
    }
    public void Suspend(long surface)
    {
        if (surface != _surface) return;
        _active = false; _displayed = null; Peeking = false; Seen();
    }
    public Task ResumeAsync(long surface) => Controller.ExecutionContext.InvokeAsync(() => ResumeCoreAsync(surface));
    private async Task ResumeCoreAsync(long surface)
    {
        if (surface != _surface) return;
        _active = true; Notify();
        if (Started && !Busy) await Controller.SynchronizeAsync();
        Notify();
    }
    public bool CheckWatchdog()
    {
        if (!_active || !Started || Busy || _displayed != null || _clock.GetElapsedTime(_pendingSince) < Watchdog + _underway) return false;
        WatchdogActivations++; _pendingSince = _clock.GetTimestamp();
        Console.WriteLine("PocketEngine display watchdog activated; gameplay remains gated until publication acknowledgement.");
        Changed?.Invoke(); return true;
    }
    public Task CloseAsync() => Controller.CloseAsync();
}

/// <summary>The decks and ruleset a match was started from, so "Play again" can deal the same match-up.</summary>
public sealed record MatchDecks(string PlayerDeck, string OpponentDeck, string RulesetId)
{
    /// <summary>The decks' names as the match started: a saved deck can be renamed or deleted since.</summary>
    public string PlayerName { get; init; } = PlayerDeck;
    public string OpponentName { get; init; } = OpponentDeck;
    /// <summary>The level the computer plays at; null when none was named.</summary>
    public string? Level { get; init; }
}

/// <summary>Why the match on screen takes no input: nothing is wrong, it can be taken up again, or it is over without a result.</summary>
public enum MatchTrouble { None, Paused, Stopped }
