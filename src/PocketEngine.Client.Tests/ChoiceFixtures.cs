using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client.Tests;

internal static class ChoiceFixtures
{
    public static (PendingChoiceView View, PendingChoice Pending) Create(ChoiceKind kind, CardDefinition[] definitions, bool optional = false)
    {
        string[] options = kind switch
        {
            ChoiceKind.Select or ChoiceKind.Instance or ChoiceKind.Order => ["c1", "c2", "c3"],
            ChoiceKind.Distribute => ["c1", "c2"],
            ChoiceKind.Confirm => ["yes", "no"],
            ChoiceKind.EnergyType => ["fire", "water"],
            ChoiceKind.Attack => [definitions[0].Pokemon!.Attacks[0].Id],
            ChoiceKind.Mode => ["draw", "heal"],
            _ => throw new InvalidOperationException($"Missing editor fixture for {kind}."),
        };
        Candidate[]? candidates = kind switch
        {
            ChoiceKind.Select => options.Select(id => new Candidate(CandidateIds.Card(id))).ToArray(),
            ChoiceKind.Distribute => options.Select(id => new Candidate(CandidateIds.Pokemon(id))).ToArray(),
            _ => null,
        };
        int count = kind switch
        {
            ChoiceKind.Select or ChoiceKind.Instance => 2,
            ChoiceKind.Order or ChoiceKind.Distribute => 0,
            _ => 1,
        };
        Cardinality? cardinality = kind switch
        {
            ChoiceKind.Select => new PlayerChoiceCardinality(2, 2),
            ChoiceKind.Distribute => new DistributeCardinality(3, 2),
            _ => null,
        };
        var view = new PendingChoiceView("A", $"desktop-{kind}", kind, null, options, optional ? 0 : count, optional ? 1 : count, candidates, cardinality,
            definitions.Select((card, index) => (Id: $"c{index + 1}", card.Key)).ToDictionary(entry => entry.Id, entry => entry.Key),
            OptionLabels: kind == ChoiceKind.Mode ? ["Draw a card", "Heal the Active Pokémon"] : null);
        return (view, new PendingChoice
        {
            ContextId = view.ContextId,
            PlayerId = view.PlayerId,
            Kind = kind.Wire(),
            Options = options,
            OptionLabels = view.OptionLabels,
            MinCount = view.MinCount,
            MaxCount = view.MaxCount,
            Candidates = candidates ?? [],
            Cardinality = cardinality,
        });
    }
}
