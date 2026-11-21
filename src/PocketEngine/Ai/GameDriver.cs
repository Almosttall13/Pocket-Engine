using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai;

/// <summary>
/// Plays a game to its end with one <see cref="IAgent"/> per player (<see cref="HeuristicAgent"/>s unless the caller brings its own): the loop every host (the CLI, the simulations, the tests) used to copy. Each step
/// is exactly one decision - answer the pending choice, or take the active player's next action (an agent's, or an end of turn when it has none).
///
/// STRICT: an action the agent picked that the engine refuses is NOT swallowed. The agents only pick from <c>GenerateLegalActions</c>, so a refusal here is
/// a disagreement between the generator and admission - a bug - and it surfaces as the <see cref="RuleViolation"/> it is, instead of being papered over
/// with an end of turn. (An action a caller deliberately makes illegal belongs in the caller's own code, not in the loop.)
///
/// The agents' random numbers should come from their OWN generator, not the engine's (<see cref="AgentRng"/>): sharing one means a change in how an agent
/// chooses shifts the dice the game rolls. Replays pinned to a shared generator (the event-log goldens) pass it explicitly.
/// </summary>
public sealed class GameDriver
{
    /// <summary>The salt that derives the agents' generator from a game's seed (<see cref="AgentRng"/>).</summary>
    public const long AgentSalt = 0x5DEECE66DL;

    public RulesEngine Engine { get; }
    public OperationMetrics? Metrics { get; set; }

    // D18 host seam: intercept the exact live submission, including driver-created EndTurn fallbacks.
    // The session supplies this only for its opt-in spike; ordinary drivers apply directly as before.
    internal Action<PlayerAction>? Submission { get; set; }

    private readonly Dictionary<string, IAsyncAgent> _agents;
    /// <summary>True when an agent can really wait (it was brought as an <see cref="IAsyncAgent"/>): the synchronous <see cref="Step"/> cannot serve it.</summary>
    private readonly bool _hasAsyncAgents;

    /// <summary>The players this driver has an agent for.</summary>
    public IReadOnlyCollection<string> PlayerIds => _agents.Keys;

    /// <summary>Before the agent decides the active player's action, a caller may take it over: return the action to play instead, or null to let the agent decide. Not consulted while a choice is pending.</summary>
    public Func<int, string, PlayerAction?>? Interject { get; set; }

    /// <summary>The generator for a game's agents, derived from its seed and independent of the engine's.</summary>
    public static Rng AgentRng(long seed) => new(seed ^ AgentSalt);

    /// <param name="agentRng">The agents' generator - normally <see cref="AgentRng"/>(seed).</param>
    /// <param name="playerIds">Who plays; default every player of the game, in the engine's order.</param>
    public GameDriver(RulesEngine engine, CardDatabase cardDB, IRandomProvider agentRng, IEnumerable<string>? playerIds = null)
        : this(engine, (playerIds ?? engine.State.Players.Keys).ToList().Select(id => (IAgent)new HeuristicAgent(id, cardDB, agentRng)))
    {
    }

    /// <summary>A game played by the agents the caller brings - a stronger AI, a networked player, a mix with <see cref="HeuristicAgent"/>s. One agent per player; each plays the player its <see cref="IAgent.PlayerId"/> names.</summary>
    public GameDriver(RulesEngine engine, IEnumerable<IAgent> agents) : this(engine, agents.Select(a => a.AsAsync()), hasAsync: false)
    {
    }

    /// <summary>
    /// A game in which some players are <see cref="IAsyncAgent"/>s (a person at a UI, a remote player). Drive it with <see cref="StepAsync"/> / <see cref="RunAsync"/>;
    /// the synchronous <see cref="Step"/> and <see cref="Run"/> refuse, because they could not wait for it. A synchronous agent is welcome here too: `.AsAsync()` or just pass it.
    /// </summary>
    public static GameDriver WithAsyncAgents(RulesEngine engine, IEnumerable<IAsyncAgent> agents) => new(engine, agents, hasAsync: true);

    private GameDriver(RulesEngine engine, IEnumerable<IAsyncAgent> agents, bool hasAsync)
    {
        Engine = engine;
        var list = agents.ToList();
        var dupe = list.GroupBy(a => a.PlayerId).FirstOrDefault(g => g.Count() > 1);
        if (dupe != null) throw new ArgumentException($"Two agents for player '{dupe.Key}'", nameof(agents));
        _agents = list.ToDictionary(a => a.PlayerId);
        _hasAsyncAgents = hasAsync;
    }

    private void RequireSynchronous(string what)
    {
        if (_hasAsyncAgents) throw new InvalidOperationException($"{what} cannot serve an agent that may have to wait: use {what}Async");
    }

    /// <summary>Every player who has not yet placed their opening Pokemon places them.</summary>
    public void Setup()
    {
        RequireSynchronous(nameof(Setup));
        Finished(SetupAsync(default));
    }

    /// <summary>As <see cref="Setup"/>, waiting for agents that need to.</summary>
    public async ValueTask SetupAsync(CancellationToken cancellation = default)
    {
        while (await SetupStepAsync(cancellation).ConfigureAwait(false)) { }
    }

    /// <summary>Asks the next player who still needs to place their opening Pokémon. Returns false when both are ready.</summary>
    public async ValueTask<bool> SetupStepAsync(CancellationToken cancellation = default)
    {
        foreach (var (id, agent) in _agents)
        {
            if (Engine.State.Player(id).SetupReady) continue;
            Apply(await agent.DecideSetupAsync(Engine.ViewFor(id), cancellation).ConfigureAwait(false));
            return true;
        }
        return false;
    }

    private IAsyncAgent AgentFor(string playerId) =>
        _agents.TryGetValue(playerId, out var agent) ? agent : throw new InvalidOperationException($"No agent was given for player '{playerId}'");

    /// <summary>One decision. False (and nothing done) once the game is not in progress.</summary>
    public bool Step(int stepNumber = 0)
    {
        RequireSynchronous(nameof(Step));
        return Finished(StepAsync(stepNumber, default));
    }

    /// <summary>
    /// One decision, waiting for the agent if it needs to. The engine is touched only after the agent has answered, so a wait (or a cancellation, an exception from the agent) leaves the
    /// game exactly as it was and the step can simply be asked again. False (and nothing done) once the game is not in progress.
    /// </summary>
    public async ValueTask<bool> StepAsync(int stepNumber = 0, CancellationToken cancellation = default)
    {
        var state = Engine.State;
        if (state.Status != GameStatus.InProgress) return false;
        if (state.PendingChoice != null)
        {
            var chooser = state.PendingChoice.PlayerId;
            var answers = Engine.GenerateLegalActions(chooser).OfType<SubmitChoiceAction>().ToList();
            var answer = await AgentFor(chooser).DecidePendingChoiceAsync(Engine.ViewFor(chooser), answers, cancellation).ConfigureAwait(false);
            Apply(answer);
            return true;
        }
        var me = state.ActivePlayerId!;
        var action = Interject?.Invoke(stepNumber, me);
        if (action == null)
        {
            var legal = Engine.GenerateLegalActions(me);
            action = await AgentFor(me).DecideActionAsync(Engine.ViewFor(me), legal, cancellation).ConfigureAwait(false) ?? new EndTurnAction(me);
        }
        Apply(action);
        return true;
    }

    private void Apply(PlayerAction action)
    {
        using var measurement = Metrics?.Measure("engine.apply") ?? default;
        if (Submission is { } submit) submit(action);
        else Engine.PerformAction(action);
    }

    /// <summary>Plays until the game ends or `maxSteps` decisions have been made; `beforeStep` sees the engine before each decision (it must only read). Returns the steps taken.</summary>
    public int Run(int maxSteps, Action<RulesEngine, int>? beforeStep = null)
    {
        RequireSynchronous(nameof(Run));
        return Finished(RunAsync(maxSteps, beforeStep, default));
    }

    /// <summary>As <see cref="Run"/>, waiting for agents that need to.</summary>
    public async ValueTask<int> RunAsync(int maxSteps, Action<RulesEngine, int>? beforeStep = null, CancellationToken cancellation = default)
    {
        int steps = 0;
        for (; Engine.State.Status == GameStatus.InProgress && steps < maxSteps; steps++)
        {
            beforeStep?.Invoke(Engine, steps);
            if (!await StepAsync(steps, cancellation).ConfigureAwait(false)) break;
        }
        return steps;
    }

    /// <summary>The result of an async call that cannot have waited (every agent answers at once, which <see cref="RequireSynchronous"/> has checked), so it is already complete.</summary>
    private static T Finished<T>(ValueTask<T> task) => task.IsCompleted ? task.GetAwaiter().GetResult() : throw new InvalidOperationException("An agent did not answer at once; use the Async methods");
    private static void Finished(ValueTask task) { if (!task.IsCompleted) throw new InvalidOperationException("An agent did not answer at once; use the Async methods"); task.GetAwaiter().GetResult(); }
}
