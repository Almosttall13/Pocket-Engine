using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai;

/// <summary>
/// A deliberately simple, deterministic (given its RNG) agent that plays by a fixed priority list: Basics, evolutions, once-a-turn abilities, Energy, a Supporter, a
/// Potion on a hurt Active, other Items, then the hardest-hitting attack it can pay for. It is NOT random about its turn (only its opening placement, its choice answers and
/// ties are), so it keeps reaching the same few kinds of action: use <see cref="UniformRandomAgent"/> when the point is to reach every kind (fuzzing, coverage). It exists to
/// exercise the RulesEngine end-to-end and as the baseline a stronger AI is measured against.
///
/// Notably, this class contains NO game-rule logic: it never checks energy
/// costs, turn restrictions, bench size, or status blocking itself - it asks
/// the legal list it is handed and picks among those options by
/// preference (priority order, "is this Pokemon hurt", "which attack hits
/// harder"). That preference logic is legitimately the agent's own; the
/// legality logic is the engine's, and only the engine's.
/// </summary>
public sealed class HeuristicAgent : IAgent
{
    private readonly string _playerId;
    public string PlayerId => _playerId;
    private readonly CardDatabase _cardDB;
    private readonly IRandomProvider _rng;
    private readonly IActionGenerator? _actionGenerator;
    private readonly ActionScorer _scorer;

    /// <param name="actionGenerator">Optional: only for calling <see cref="DecideAction(GameView)"/> and <see cref="DecidePendingChoice(GameView)"/> directly, which ask it for the legal actions. A <see cref="GameDriver"/> hands them in.</param>
    public HeuristicAgent(string playerId, CardDatabase cardDB, IRandomProvider rng, IActionGenerator? actionGenerator = null)
    {
        _playerId = playerId;
        _cardDB = cardDB;
        _rng = rng;
        _actionGenerator = actionGenerator;
        _scorer = new ActionScorer(cardDB);
    }

    private IReadOnlyList<PlayerAction> LegalFromGenerator() =>
        (_actionGenerator ?? throw new InvalidOperationException("This agent was built without an action generator, so it must be given the legal actions")).GenerateLegalActions(_playerId);

    /// <summary>
    /// Pre-game board placement isn't covered by IActionGenerator (see its
    /// doc comment - it's one combinatorial compound choice, not a small
    /// enumerable action set), so this is the one place the agent still
    /// looks directly at hand contents.
    /// </summary>
    public SetupPlacementAction DecideSetup(GameView view)
    {
        var player = view.Player(_playerId);
        var basics = player.Hand.Where(c => _cardDB.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic).ToList();
        var activeInstance = basics[0];
        var rest = basics.Skip(1).Take(3).Select(c => c.InstanceId).ToList();
        return new SetupPlacementAction(_playerId, activeInstance.InstanceId, rest);
    }

    /// <summary>
    /// Answers whatever PendingChoice is currently outstanding (promotion
    /// after a knockout, an effect needing a target, Search's card picks,
    /// ...) by picking randomly from the engine-supplied legal responses.
    /// One method now covers every kind of pending choice, since they all
    /// resolve through the same PendingChoice/SubmitChoiceAction contract.
    /// </summary>
    public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal) => _rng.Pick(legal);

    /// <summary>As above, asking the action generator this agent was built with for the answers.</summary>
    public SubmitChoiceAction DecidePendingChoice(GameView view) => DecidePendingChoice(view, LegalFromGenerator().OfType<SubmitChoiceAction>().ToList());

    /// <summary>As below, asking the action generator this agent was built with for the legal actions.</summary>
    public PlayerAction? DecideAction(GameView view) => DecideAction(view, LegalFromGenerator());

    /// <summary>
    /// Returns one action to perform, or null to end the turn. The priority list is <see cref="ActionTier"/> (Basics, evolutions, once-a-turn abilities, Energy, a Supporter, a Potion on a hurt Active,
    /// other Items, then the hardest-hitting attack), scored by <see cref="ActionScorer"/>; the first of equally ranked actions in the order the engine lists them wins.
    /// </summary>
    public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        var best = _scorer.Best(view, _playerId, legal, out var tier);
        // A Potion played because the Active is hurt is aimed at it.
        if (tier == ActionTier.PotionOnHurtActive && best is PlayTrainerAction potion && view.Player(_playerId).Active is { } active)
            return potion with { Choice = new ChoiceData { TargetInstanceId = active.InstanceId } };
        return best; // null: nothing else appealing -> EndTurn (always legal; the engine offers it too)
    }

    // The same decisions for code that holds the live GameState (tests in this assembly's friends): the agent only ever sees its own player's view of it.
    internal SetupPlacementAction DecideSetup(GameState state) => DecideSetup(GameView.Of(state, _playerId));
    internal SubmitChoiceAction DecidePendingChoice(GameState state) => DecidePendingChoice(GameView.Of(state, _playerId));
    internal PlayerAction? DecideAction(GameState state) => DecideAction(GameView.Of(state, _playerId));
}
