using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Targeting;

namespace PocketEngine.Client.Tests;

internal static class DecisionPanelFixture
{
    // Synthetic renderer fixtures have no live session. Validate their frozen spec with the real engine resolver.
    // Full MatchForm workflows exercise the production session's query and admission ports.
    internal static Action Bind(DecisionPanel panel, DecisionPresentation decision)
    {
        var choice = decision.Choice ?? throw new InvalidOperationException("A choice fixture is required.");
        var pending = new PendingChoice
        {
            PlayerId = decision.ViewerId, ContextId = choice.ContextId,
            Kind = choice.Kind == ChoiceKindView.EnergyType ? "energyType" : choice.Kind.ToString().ToLowerInvariant(),
            Options = choice.Options.Select(option => option.Id).ToArray(),
            Candidates = choice.Candidates.Select(candidate => new Candidate(candidate.Id, candidate.Limit)).ToArray(),
            MinCount = choice.MinCount, MaxCount = choice.MaxCount,
            Cardinality = choice.Allocation is { } allocation
                ? new DistributeCardinality(allocation.Total, allocation.PerTargetMax, allocation.Exact, allocation.DistinctTypes)
                : new PlayerChoiceCardinality(choice.MinCount, choice.MaxCount),
        };
        var model = new InteractionModel(); model.Publish(decision);
        panel.BindInteraction(model, new EnglishTextResolver(System.Globalization.CultureInfo.InvariantCulture).Resolve);
        void Validate()
        {
            var ticket = model.Edit(decision.Token, panel.CurrentDraft);
            if (ticket is not { } request) return;
            var draft = panel.CurrentDraft is AnswerChoiceIntent answer ? PresentationAdapter.ToEngine(answer.Response) : null;
            model.Apply(request, ResponseValidationAdapter.ToView(ChoiceResolver.DryRun(pending, draft)));
        }
        panel.DraftChanged += Validate;
        return Validate;
    }
}
