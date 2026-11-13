using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Simulation;

/// <summary>Everything a run plays with, loaded once: the agent specs, the decks, the ruleset and the cards.</summary>
public sealed class SimulationEnvironment
{
    public IReadOnlyList<AgentSpec> Specs { get; }
    public IReadOnlyList<DeckList> Decks { get; }
    public Ruleset Ruleset { get; }
    public CardDatabase Cards { get; }

    public SimulationEnvironment(IReadOnlyList<AgentSpec> specs, IReadOnlyList<DeckList> decks, Ruleset ruleset, CardDatabase cards)
    {
        Specs = specs; Decks = decks; Ruleset = ruleset; Cards = cards;
    }

    /// <summary>Loads from a repository checkout: `data/ai/agents`, `data/decks`, `data/rulesets/&lt;id&gt;.json` and `data/cards`.</summary>
    public static SimulationEnvironment Load(string repoRoot, string rulesetId, string? agentsDirectory = null)
    {
        var ruleset = Ruleset.LoadFromFile(Path.Combine(repoRoot, "data", "rulesets", rulesetId + ".json"));
        var decks = Directory.GetFiles(Path.Combine(repoRoot, "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
        return new SimulationEnvironment(AgentSpecs.LoadDirectory(agentsDirectory ?? Path.Combine(repoRoot, "data", "ai", "agents")), decks, ruleset,
            CardDatabase.FromDirectory(Path.Combine(repoRoot, "data", "cards")));
    }

    public GamePlayer Player(int maxSteps = 1500, bool verifyInvariants = false) => new(Specs, Decks, Ruleset, Cards, maxSteps, verifyInvariants);
}
