using PocketEngine.App;

namespace PocketEngine.Tests;

public static class InteractionModelTests
{
    private static readonly DecisionToken Token = new(new(7), 1, "A");
    private static readonly ActionId Offer = new("offered");
    private static DecisionPresentation Decision(DecisionToken? token = null) => new(token ?? Token, "Choose",
        [new(Offer, "Attach", "hand", "hand", "target", false, null, ActionRole.AttachEnergy)], null, null);
    private static ResponseValidation Valid => new(ResponseStatus.Ok, "response.ok", [], MessageRef.Empty);
    private static OperationOutcome Refused(ResponseStatus status) => new(OutcomeKind.Refused, "response.illegal", FailureDomain.Request,
        StateChange.Unchanged, TokenValidity.Valid, false, MessageRef.Create("interaction.refused"))
        { Validation = new(status, "response.selection", [], MessageRef.Create("response.selection")) };

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("INT-7 INT-8 cancellation is token scoped, survives publications and suspended validation, and only explicit edits or new decisions restart drafts", Cancellation);
        yield return ("INT-4 INT-6 late validation cannot overwrite a newer draft, cancel, handoff or replacement", Generations);
        yield return ("INT-6 every refusal category retains the current draft and a stale session discards it", Refusals);
        yield return ("INT-9 INT-10 INT-11 duplicate submit/edit/cancel inputs are rejected visibly while one submission is in flight", Submission);
        yield return ("INT-1 INT-8 source and targeting state survive a same-token publication and all modality routes correlate issued offer IDs", Selection);
        yield return ("Retreat: the Active asks where to, then which Energy pays; only the engine's offers are targets, and nothing is submitted", Retreat);
        yield return ("PRS-4 submission availability follows engine validation rather than local selection or allocation completeness", () =>
        {
            var model = new InteractionModel(); model.Publish(Decision());
            model.SelectSource("hand", true);
            Check.True(!model.CanSubmit);
            var request = model.Edit(Token, new SelectActionIntent(Offer))!.Value;
            Check.True(!model.CanSubmit);
            model.Apply(request, new(ResponseStatus.Illegal, "engine.denied", [], MessageRef.Create("response.selection")));
            Check.True(!model.CanSubmit);
        });
    }

    private static void Cancellation()
    {
        var model = new InteractionModel(); model.Publish(Decision());
        Check.True(!model.HasInitializedDraft && model.DraftState == DraftLifecycle.Uninitialized);
        var pending = model.Edit(Token, new SelectActionIntent(Offer))!.Value;
        model.Cancel();
        Check.True(model.IsDraftCancelled && model.Draft == null && !model.CanSubmit);
        model.Publish(Decision() with { Prompt = "Refreshed" });
        model.SuspendValidation();
        Check.True(model.IsDraftCancelled && !model.Apply(pending, Valid) && model.Draft == null && !model.CanSubmit);
        model.SelectSource("hand", true);
        Check.True(model.IsDraftCancelled);
        var edited = model.Edit(Token, null);
        Check.True(edited != null && !model.IsDraftCancelled, "even an explicitly empty edit starts a new draft after cancellation");
        Check.True(model.HasInitializedDraft && model.DraftState == DraftLifecycle.Edited && model.Draft == null);
        model.Publish(Decision()); model.SuspendValidation();
        Check.True(model.HasInitializedDraft && model.DraftState == DraftLifecycle.Edited && model.Draft == null);
        model.Cancel();
        model.Publish(Decision(Token with { DecisionId = 2 }));
        Check.True(!model.HasInitializedDraft && !model.IsDraftCancelled && model.Draft == null && model.State == InteractionState.Idle);
    }

    private static void Generations()
    {
        var model = new InteractionModel(); model.Publish(Decision());
        var first = model.Edit(Token, new PlaceOpeningIntent("first", []))!.Value;
        var second = model.Edit(Token, new PlaceOpeningIntent("second", []))!.Value;
        Check.True(!model.Apply(first, Valid));
        Check.True(model.Apply(second, Valid));
        Check.Eq("second", ((PlaceOpeningIntent)model.Draft!).ActiveId);
        model.Cancel();
        Check.True(!model.Apply(second, Valid) && model.Draft == null && !model.CanSubmit);
        var third = model.Edit(Token, new SelectActionIntent(Offer))!.Value;
        model.Publish(Decision(Token with { SessionId = new(8) }));
        Check.True(!model.Apply(third, Valid) && model.Draft == null && model.SelectedSourceId == null);
        model.Publish(null);
        Check.True(model.Token == null && !model.CanSubmit);
        Check.True(!InteractionModel.Allows(InteractionState.Idle, InteractionEvent.Accepted));
        Check.True(!InteractionModel.Allows(InteractionState.EditingResponse, InteractionEvent.Validated));
    }

    private static void Refusals()
    {
        foreach (var status in new[] { ResponseStatus.Incomplete, ResponseStatus.Illegal })
        {
            var model = new InteractionModel(); model.Publish(Decision());
            var draft = new PlaceOpeningIntent("active", ["bench"]);
            var ticket = model.Edit(Token, draft)!.Value;
            model.Apply(ticket, Valid); Check.True(model.BeginSubmit(Token));
            model.Complete(Token, Refused(status));
            Check.Eq(draft, model.Draft); Check.Eq(InteractionState.Refused, model.State);
            Check.Eq(status, model.Validation!.Status);
            model.Publish(Decision());
            Check.Eq(draft, model.Draft);
            var corrected = model.Edit(Token, draft with { BenchIds = [] })!.Value;
            Check.True(model.Apply(corrected, Valid) && model.BeginSubmit(Token));
            model.Complete(Token, new(OutcomeKind.StaleToken, "decision.stale", FailureDomain.Request, StateChange.Unchanged, TokenValidity.Invalid, false));
            Check.True(model.Draft == null && model.Token == null && !model.CanSubmit);
        }
    }

    private static void Submission()
    {
        var model = new InteractionModel(); model.Publish(Decision());
        var draft = new SelectActionIntent(Offer); var ticket = model.Edit(Token, draft)!.Value;
        Check.True(!model.BeginSubmit(Token));
        Check.Eq("interaction.validate", model.Feedback.Key);
        model.Apply(ticket, Valid); Check.True(model.BeginSubmit(Token));
        Check.True(!model.BeginSubmit(Token)); Check.Eq("interaction.busy", model.Feedback.Key);
        Check.True(model.Edit(Token, new SelectActionIntent(new("different"))) == null);
        model.Cancel(); Check.Eq(draft, model.Draft);
        Check.True(!model.Apply(ticket, Valid));
        model.Complete(Token, SessionResults.Success());
        Check.True(model.Draft == null && !model.CanSubmit);
        model.Publish(Decision());
        ticket = model.Edit(Token, draft)!.Value;
        model.Apply(ticket, Valid); Check.True(model.BeginSubmit(Token));
        model.Complete(Token, new(OutcomeKind.InfrastructureFailure, "operation.unknown", FailureDomain.Infrastructure,
            StateChange.MayHaveChanged, TokenValidity.Unknown, false));
        Check.Eq(draft, model.Draft); Check.True(!model.CanSubmit && model.Validation == null);
        model.Publish(null); Check.Eq("empty", model.Feedback.Key);
        Check.True(!InteractionModel.Allows(InteractionState.Submitting, InteractionEvent.Cancel));
    }

    private static void Retreat()
    {
        ActionPresentation To(string id, string target, params PocketEngine.Presentation.EnergyType[] pays) => new(new(id), "Retreat", "active", null, target, false, null, ActionRole.Retreat) { EnergyToDiscard = [.. pays] };
        var model = new InteractionModel(); model.Publish(Decision());
        model.SelectRetreat();
        Check.True(!model.RetreatTargeting, "the engine offers no retreat");
        model.Publish(Decision(Token with { DecisionId = 2 }) with { Actions = [.. Decision().Actions, To("r1", "b1", PocketEngine.Presentation.EnergyType.Fire), To("r2", "b1", PocketEngine.Presentation.EnergyType.Water), To("r3", "b2", PocketEngine.Presentation.EnergyType.Fire)] });
        var token = Token with { DecisionId = 2 };
        model.SelectSource("hand", true); model.SelectRetreat();
        Check.True(model.RetreatTargeting && model.RetreatDestinationId == null && model.SelectedHandId == null && model.State == InteractionState.Selecting);
        Check.Seq(["r1", "r2"], model.RetreatOffers(token, "b1").Select(a => a.Id.Value)); Check.Eq(1, model.RetreatOffers(token, "b2").Length);
        Check.True(model.RetreatOffers(token, "target").IsEmpty && model.RetreatOffers(token, null).IsEmpty && model.RetreatOffers(Token, "b1").IsEmpty, "another offer's target, no target or an old decision");
        model.SelectRetreat("target"); Check.True(model.RetreatDestinationId == null, "not a place to retreat to");
        model.SelectRetreat("b1"); Check.Eq("b1", model.RetreatDestinationId);
        model.SelectRetreat("b2"); Check.True(model.RetreatDestinationId == "b2" && model.Draft == null && !model.CanSubmit, "another can be chosen, and nothing is drafted");
        model.Cancel(); Check.True(!model.RetreatTargeting && model.RetreatDestinationId == null, "cancelled");
        model.SelectRetreat("b1"); model.SetEnergyTargeting(true); Check.True(!model.RetreatTargeting && model.EnergyTargeting, "the Energy instead");
        model.SelectRetreat("b1"); Check.True(!model.EnergyTargeting); model.SelectSource("hand", true); Check.True(!model.RetreatTargeting, "a card from the hand instead");
        model.SelectRetreat("b1"); model.Publish(Decision(Token with { DecisionId = 3 })); Check.True(!model.RetreatTargeting && model.RetreatDestinationId == null, "another decision");
    }

    private static void Selection()
    {
        var model = new InteractionModel(); model.Publish(Decision());
        model.SelectSource("hand", true); model.SetEnergyTargeting(true);
        var ticket = model.Edit(Token, new SelectActionIntent(Offer))!.Value;
        model.Apply(ticket, Valid); long generation = model.Generation;
        model.Publish(Decision() with { Prompt = "Rendered again" });
        Check.Eq("hand", model.SelectedSourceId); Check.True(model.EnergyTargeting);
        Check.Eq(generation, model.Generation); Check.True(model.CanSubmit);
        foreach (bool energy in new[] { false, true })
        {
            var offered = model.DropOffers(Token, "hand", energy, "target", null);
            Check.Eq(Offer, offered.Single().Id);
        }
        Check.True(model.DropOffers(Token with { ViewerId = "B" }, "hand", false, "target", null).IsEmpty);
        // The test offer names a target, so it is not a play-zone offer; an untargeted play of the same card is.
        Check.True(model.PlayOffers(Token, "hand").IsEmpty);
        var play = new ActionPresentation(new("play"), "Play", "research", "research", null, false, null, ActionRole.PlayTrainer);
        var bench = new ActionPresentation(new("bench"), "Bench", "basic", "basic", null, true, null, ActionRole.Bench);
        var zone = new InteractionModel(); zone.Publish(Decision() with { Actions = [.. Decision().Actions, play, bench] });
        Check.Eq(play.Id, zone.PlayOffers(Token, "research").Single().Id);
        Check.True(zone.PlayOffers(Token, "basic").IsEmpty && zone.PlayOffers(Token with { ViewerId = "B" }, "research").IsEmpty);
        model.SuspendValidation();
        Check.True(model.Draft != null && model.SelectedSourceId == "hand" && !model.CanSubmit);
        var fresh = model.Edit(Token, model.Draft)!.Value;
        Check.True(!model.Apply(ticket, Valid) && model.Apply(fresh, Valid));
    }
}
