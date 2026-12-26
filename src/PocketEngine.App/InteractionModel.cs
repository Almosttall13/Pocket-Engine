using System.Collections.Immutable;
using System.Text.Json;

namespace PocketEngine.App;

public enum InteractionState { Idle, Selecting, EditingResponse, Validating, Submitting, Refused }
public enum DraftLifecycle { Uninitialized, Edited, Cancelled }
public enum InteractionEvent { Select, Edit, Validated, Submit, Accepted, Refused, Cancel, Publication, Fault }
public readonly record struct DraftValidationRequest(DecisionToken Token, long Generation, MatchIntent? Draft);

/// <summary>Decision-scoped player intent. The owning host serializes calls; views own focus/pointer state only.</summary>
public sealed class InteractionModel
{
    public DecisionToken? Token { get; private set; }
    public InteractionState State { get; private set; }
    public MatchIntent? Draft { get; private set; }
    /// <summary>Lifecycle is independent of payload: Edited may contain an explicitly empty (null) draft.</summary>
    public DraftLifecycle DraftState { get; private set; }
    public bool HasInitializedDraft => DraftState != DraftLifecycle.Uninitialized;
    public bool IsDraftCancelled => DraftState == DraftLifecycle.Cancelled;
    public ResponseValidation? Validation { get; private set; }
    public MessageRef Feedback { get; private set; } = MessageRef.Empty;
    public string? SelectedSourceId { get; private set; }
    public string? SelectedHandId { get; private set; }
    public string? BenchSourceId { get; private set; }
    public bool EnergyTargeting { get; private set; }
    /// <summary>The Active is to retreat and waits for its Benched Pokémon.</summary>
    public bool RetreatTargeting { get; private set; }
    /// <summary>The Benched Pokémon chosen for the retreat while it is still open which Energy pays for it.</summary>
    public string? RetreatDestinationId { get; private set; }
    public long Generation { get; private set; }
    public bool CanSubmit => Token != null && State != InteractionState.Submitting && Validation?.CanSubmit == true;
    private DecisionPresentation? _decision;
    private string? _draftJson;
    public event Action? Changed;

    // This table describes admissible events. Guards (token, generation, validation) are enforced below.
    public static bool Allows(InteractionState state, InteractionEvent action) => action switch
    {
        InteractionEvent.Publication or InteractionEvent.Fault => true,
        InteractionEvent.Cancel => state != InteractionState.Submitting,
        InteractionEvent.Select or InteractionEvent.Edit => state != InteractionState.Submitting,
        InteractionEvent.Validated => state == InteractionState.Validating,
        InteractionEvent.Submit => state is InteractionState.Selecting or InteractionState.EditingResponse or InteractionState.Refused,
        InteractionEvent.Accepted or InteractionEvent.Refused => state == InteractionState.Submitting,
        _ => false,
    };

    public void Publish(DecisionPresentation? decision)
    {
        _decision = decision;
        if (decision != null && Token == decision.Token) return;
        Reset();
        Token = decision?.Token;
        Changed?.Invoke();
    }

    public DraftValidationRequest? Edit(DecisionToken token, MatchIntent? draft)
    {
        if (Token != token) { Explain("interaction.stale"); return null; }
        if (!Allows(State, InteractionEvent.Edit)) { Explain("interaction.busy"); return null; }
        string? json = draft == null ? null : JsonSerializer.Serialize(draft, draft.GetType());
        if (DraftState == DraftLifecycle.Edited && json == _draftJson && State != InteractionState.Idle) return null;
        DraftState = DraftLifecycle.Edited;
        Draft = draft;
        _draftJson = json;
        Validation = null;
        Feedback = MessageRef.Empty;
        State = InteractionState.Validating;
        Generation = checked(Generation + 1);
        var request = new DraftValidationRequest(token, Generation, draft);
        Changed?.Invoke();
        return request;
    }

    public bool Apply(DraftValidationRequest request, ResponseValidation validation)
    {
        if (Token != request.Token || Generation != request.Generation || !Allows(State, InteractionEvent.Validated)) return false;
        Validation = validation;
        Feedback = validation.Message;
        State = Draft is SelectActionIntent ? InteractionState.Selecting : InteractionState.EditingResponse;
        Changed?.Invoke();
        return true;
    }

    public bool BeginSubmit(DecisionToken token)
    {
        if (Token != token) { Explain("interaction.stale"); return false; }
        if (!CanSubmit || !Allows(State, InteractionEvent.Submit))
        { Explain(State == InteractionState.Submitting ? "interaction.busy" : "interaction.validate"); return false; }
        State = InteractionState.Submitting;
        Changed?.Invoke();
        return true;
    }

    public void Complete(DecisionToken token, OperationOutcome outcome)
    {
        if (Token != token || State != InteractionState.Submitting) return;
        if (outcome.Succeeded || outcome.Kind == OutcomeKind.StaleToken || outcome.TokenValidity == TokenValidity.Invalid)
        {
            Reset();
            Token = null;
            _decision = null;
            if (!outcome.Succeeded) Feedback = outcome.Message ?? MessageRef.Create("interaction.stale");
        }
        else
        {
            State = InteractionState.Refused;
            Validation = outcome.StateChange == StateChange.Unchanged && outcome.TokenValidity == TokenValidity.Valid
                ? outcome.Validation ?? Validation : null;
            Feedback = outcome.Message ?? MessageRef.Create("interaction.refused");
        }
        Changed?.Invoke();
    }

    public void SelectSource(string? id, bool fromHand, bool fromBoard = false)
    {
        if (Token == null || State == InteractionState.Submitting) { Explain("interaction.busy"); return; }
        SelectedSourceId = id;
        SelectedHandId = fromHand ? id : null;
        RetreatTargeting = false; RetreatDestinationId = null;
        if (!fromBoard)
        {
            EnergyTargeting = false;
            BenchSourceId = fromHand && _decision?.Actions.Any(action => action.HandCardId == id && action.TargetsEmptyBench) == true ? id : null;
        }
        if (State == InteractionState.Idle) State = InteractionState.Selecting;
        Changed?.Invoke();
    }

    public void SetEnergyTargeting(bool enabled)
    {
        if (State == InteractionState.Submitting) { Explain("interaction.busy"); return; }
        EnergyTargeting = enabled && Token != null && _decision?.Actions.Any(action => action.Role == ActionRole.AttachEnergy) == true;
        if (EnergyTargeting) { BenchSourceId = null; RetreatTargeting = false; RetreatDestinationId = null; }
        Changed?.Invoke();
    }

    /// <summary>
    /// The Active is to retreat: to <paramref name="destination"/>, or to a Benched Pokémon still to be chosen. Nothing is selected when the engine offers no such
    /// retreat, and nothing is submitted here.
    /// </summary>
    public void SelectRetreat(string? destination = null)
    {
        if (Token == null || State == InteractionState.Submitting) { Explain("interaction.busy"); return; }
        if (_decision?.Actions.Any(action => action.Role == ActionRole.Retreat && (destination == null || action.TargetCardId == destination)) != true) return;
        SelectedSourceId = SelectedHandId = BenchSourceId = null; EnergyTargeting = false;
        RetreatTargeting = true; RetreatDestinationId = destination;
        if (State == InteractionState.Idle) State = InteractionState.Selecting;
        Changed?.Invoke();
    }

    public void ClearBenchSource()
    {
        if (State == InteractionState.Submitting) { Explain("interaction.busy"); return; }
        BenchSourceId = null;
        Changed?.Invoke();
    }
    // Structural gesture guidance only. Engine validation decides whether the composed placement can submit.
    public bool CanPlaceOpening(DecisionToken token, string id, bool active) => Token == token && State != InteractionState.Submitting
        && _decision?.Opening?.Candidates.Any(card => card.InstanceId == id) == true
        && (active || Draft is PlaceOpeningIntent draft && draft.ActiveId != id && !draft.BenchIds.Contains(id));
    public void SuspendValidation()
    {
        Generation = checked(Generation + 1);
        _draftJson = null;
        Validation = null;
        State = InteractionState.Idle;
        Changed?.Invoke();
    }
    public void Explain(string key) { Feedback = MessageRef.Create(key); Changed?.Invoke(); }
    public void Cancel()
    {
        if (State == InteractionState.Submitting) { Explain("interaction.busy"); return; }
        Reset();
        DraftState = DraftLifecycle.Cancelled;
        Changed?.Invoke();
    }

    /// <summary>
    /// The offers a drop of `cardId` (or of the Energy, `energy`) on one place would make: on a Pokemon (`targetId`) or on an empty Bench slot (`emptyBench`, its
    /// number from 1). Each empty slot is bound to its own offer, the play that names that slot; an offer that names none (a ruleset or engine without slots) fits any empty slot.
    /// </summary>
    public ImmutableArray<ActionPresentation> DropOffers(DecisionToken token, string? cardId, bool energy, string? targetId, int? emptyBench) =>
        Token != token || State == InteractionState.Submitting || _decision == null ? []
        : [.. _decision.Actions.Where(action => energy ? action.Role == ActionRole.AttachEnergy && action.TargetCardId == targetId
            : action.HandCardId == cardId && (targetId != null ? action.TargetCardId == targetId
                : emptyBench is int slot && action.TargetsEmptyBench && (action.BenchNumber == null || action.BenchNumber == slot)))];

    /// <summary>
    /// The offers that play hand card `cardId` without naming a Pokemon or a Bench slot (a Supporter, an Item or a Stadium whose effect picks
    /// nothing on the board): what a drop on the table's play zone makes. Which cards qualify is the engine's decision, read from its offers.
    /// </summary>
    public ImmutableArray<ActionPresentation> PlayOffers(DecisionToken token, string? cardId) =>
        Token != token || State == InteractionState.Submitting || _decision == null || cardId == null ? []
        : [.. _decision.Actions.Where(action => action.HandCardId == cardId && action.TargetCardId == null && !action.TargetsEmptyBench)];

    /// <summary>The offers that retreat to the Benched Pokémon `targetId`: one for each way to pay.</summary>
    public ImmutableArray<ActionPresentation> RetreatOffers(DecisionToken token, string? targetId) =>
        Token != token || State == InteractionState.Submitting || _decision == null || targetId == null ? []
        : [.. _decision.Actions.Where(action => action.Role == ActionRole.Retreat && action.TargetCardId == targetId)];

    private void Reset()
    {
        Generation = checked(Generation + 1);
        Draft = null;
        DraftState = DraftLifecycle.Uninitialized;
        _draftJson = null;
        Validation = null;
        SelectedSourceId = SelectedHandId = BenchSourceId = null;
        EnergyTargeting = RetreatTargeting = false; RetreatDestinationId = null;
        Feedback = MessageRef.Empty;
        State = InteractionState.Idle;
    }
}
