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

    /// <param name="actionGenerator">Optional: only for calling <see cref="DecideAction(GameView)"/> and <see cref="DecidePendingChoice(GameView)"/> directly, which ask it for the legal actions. A <see cref="GameDriver"/> hands them in.</param>
    public HeuristicAgent(string playerId, CardDatabase cardDB, IRandomProvider rng, IActionGenerator? actionGenerator = null)
    {
        _playerId = playerId;
        _cardDB = cardDB;
        _rng = rng;
        _actionGenerator = actionGenerator;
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

    /// <summary>Returns one action to perform, or null to end the turn.</summary>
    public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
    {
        var player = view.Player(_playerId);

        T? FirstOf<T>() where T : PlayerAction => legal.OfType<T>().FirstOrDefault();
        string TrainerName(PlayTrainerAction a) => _cardDB.Get(player.Hand.First(c => c.InstanceId == a.HandCardInstanceId).DefinitionKey).Name;
        string TrainerKind(PlayTrainerAction a) => _cardDB.Get(player.Hand.First(c => c.InstanceId == a.HandCardInstanceId).DefinitionKey).Trainer?.Kind.Wire() ?? "";

        // 1. Play any basic Pokemon we're holding (the engine already only offers this if there's bench room).
        if (FirstOf<PlayBasicPokemonAction>() is { } playBasic) return playBasic;

        // 2. Evolve if we can (the engine already excludes same-turn-played Pokemon).
        if (FirstOf<EvolvePokemonAction>() is { } evolve) return evolve;

        // 3. Use any once-per-turn ability not yet used this turn. (Only those: an ability with no usage limit may be a cost such as a
        //    Fossil's "discard this card from play", which is never worth doing just because it is legal.)
        var onceEachTurn = legal.OfType<UseAbilityAction>().FirstOrDefault(a =>
            player.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == a.SourceInstanceId) is { } holder
            && _cardDB.Get(holder.DefinitionKey).InPlayPokemon?.Abilities.FirstOrDefault(x => x.Id == a.AbilityId)?.Usage == AbilityUsage.OnceEachTurn);
        if (onceEachTurn != null) return onceEachTurn;

        // 4. Attach this turn's Energy to the Active Pokemon.
        if (FirstOf<AttachEnergyAction>() is { } attach) return attach;

        // 5. Play a Supporter if we're holding one.
        var trainerActions = legal.OfType<PlayTrainerAction>().ToList();
        if (trainerActions.FirstOrDefault(a => TrainerKind(a) == "supporter") is { } supporter) return supporter;

        // 6. Heal the Active Pokemon with a Potion if it's hurt.
        var potion = trainerActions.FirstOrDefault(a => TrainerName(a) == "Potion");
        if (potion != null && player.Active?.Damage > 0)
            return potion with { Choice = new ChoiceData { TargetInstanceId = player.Active.InstanceId } };

        // 7. Play any other item we're holding (Poke Ball, X-Speed, ...).
        if (trainerActions.FirstOrDefault(a => TrainerKind(a) == "item") is { } item) return item;

        // 8. Attack with the strongest attack we can currently pay for (the engine already filtered to affordable attacks).
        var attackOptions = legal.OfType<AttackAction>().ToList();
        if (attackOptions.Count > 0 && player.Active != null)
        {
            int DamageOf(AttackAction a) => _cardDB.Get(a.FromCardKey ?? player.Active.DefinitionKey).InPlayPokemon!.Attacks.First(def => def.Id == a.AttackId).Damage ?? 0;
            var best = attackOptions
                .OrderByDescending(DamageOf)
                .First();
            return best;
        }

        return null; // nothing else appealing -> EndTurn (always legal; the engine offers it too)
    }

    // The same decisions for code that holds the live GameState (tests in this assembly's friends): the agent only ever sees its own player's view of it.
    internal SetupPlacementAction DecideSetup(GameState state) => DecideSetup(GameView.Of(state, _playerId));
    internal SubmitChoiceAction DecidePendingChoice(GameState state) => DecidePendingChoice(GameView.Of(state, _playerId));
    internal PlayerAction? DecideAction(GameState state) => DecideAction(GameView.Of(state, _playerId));
}
