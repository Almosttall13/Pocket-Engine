using System.Diagnostics;
using PocketEngine.Actions;

namespace PocketEngine.Ai.Mcts;

internal readonly record struct SearchControl(CancellationToken Cancellation, long Started = 0, TimeSpan? Budget = null)
{
    internal void Check()
    {
        Cancellation.ThrowIfCancellationRequested();
        if (Budget is { } budget && Stopwatch.GetElapsedTime(Started) >= budget)
            throw new TimeoutException("The prepared MCTS decision exceeded its end-to-end time budget.");
    }
}

public sealed partial class MctsAgent : ITwoPhaseAgent
{
    IPreparedAgentDecision ITwoPhaseAgent.Prepare(DecisionRequest request, CancellationToken cancellation) => Prepare(request, cancellation);
    Task<PlayerAction?> ITwoPhaseAgent.DecideAsync(IPreparedAgentDecision prepared, CancellationToken cancellation) =>
        DecideAsync(prepared as PreparedMctsDecision ?? throw new ArgumentException("Expected an MCTS prepared decision.", nameof(prepared)), cancellation);

    private readonly Guid _ownerId = Guid.NewGuid();
    private long _epoch;
    private int _deciding;

    private void EnsureNoWorker()
    {
        if (Volatile.Read(ref _deciding) != 0) throw new InvalidOperationException("This agent already has a decision worker.");
    }

    /// <summary>
    /// Called while the host serializes access to the live engine. Copies offers and samples forks here only.
    /// Calls to Prepare and synchronous decisions on one agent must be serialized by the host. The caller owns the returned handle.
    /// </summary>
    public PreparedMctsDecision Prepare(DecisionRequest request, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureNoWorker();
        var control = new SearchControl(cancellation, Stopwatch.GetTimestamp(), _options.TimeBudget);
        control.Check();
        if (request.View.ViewerId != PlayerId) throw new ArgumentException("The request must be scoped to this agent's viewer.", nameof(request));
        if (!Enum.IsDefined(request.Kind)) throw new ArgumentException("Unknown decision kind.", nameof(request));
        var copies = new PlayerAction[request.Legal.Count];
        for (int i = 0; i < copies.Length; i++)
        {
            control.Check();
            copies[i] = ActionJson.Deserialize(ActionJson.Serialize(request.Legal[i]));
        }
        var legal = request.Kind == DecisionKind.Action ? MctsSearch.FirstBenchSlotOnly(copies) : copies; // one Bench slot per placement, as the search itself sees them
        var where = new DecisionContext(request.Kind == DecisionKind.PendingChoice ? "choice" : "action",
            request.View.PendingChoice?.Kind.ToString(), request.View.TurnNumber);
        if (request.Kind == DecisionKind.PendingChoice && legal.Count == 0) throw new InvalidOperationException("There is no legal answer to the pending choice");
        if (request.Kind != DecisionKind.Setup && (legal.Count > 1 || (legal.Count == 1 && CouldWiden(request.View))))
        {
            var prepared = PrepareSearch(legal, where, control, request.Kind);
            prepared.Control = control;
            prepared.Preparation = Stopwatch.GetElapsedTime(control.Started);
            return prepared;
        }
        var clock = Stopwatch.StartNew();
        if (request.Kind == DecisionKind.Setup && _options.OpeningPlayouts > 0)
        {
            var opening = OpeningSearch.Prepare(request.View, _determinizer, _options, _db, control);
            return new(_ownerId, _epoch, request.Kind, legal, [], where, _options, clock, clock.Elapsed.TotalMilliseconds, null)
                { Opening = opening, Control = control, Preparation = Stopwatch.GetElapsedTime(control.Started) };
        }
        PlayerAction? immediate = request.Kind == DecisionKind.Setup ? _opening.DecideSetup(request.View) : legal.FirstOrDefault();
        control.Check();
        return new(_ownerId, _epoch, request.Kind, legal, [], where, _options, clock, clock.Elapsed.TotalMilliseconds, immediate)
            { Control = control, Preparation = Stopwatch.GetElapsedTime(control.Started) };
    }

    /// <summary>
    /// Searches prepared forks on a worker without reading the live engine or determinizer. Never applies its proposal.
    /// The host must revalidate its decision token and offer before admission. Cancellation/timeout discard partial trees and publish no report.
    /// </summary>
    public async Task<PlayerAction?> DecideAsync(PreparedMctsDecision prepared, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        if (prepared.Owner != _ownerId) throw new ArgumentException("The prepared decision belongs to another agent.", nameof(prepared));
        if (Interlocked.CompareExchange(ref _deciding, 1, 0) != 0) throw new InvalidOperationException("This agent already has a decision worker.");
        bool claimed = false;
        try
        {
            if (prepared.Epoch != _epoch) throw new InvalidOperationException("This prepared agent decision is stale.");
            prepared.Claim();
            claimed = true;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(prepared.Control.Cancellation, cancellation);
            var control = prepared.Control with { Cancellation = linked.Token };
            control.Check();
            return await Task.Run(() =>
            {
                control.Check();
                if (prepared.Opening is { } opening)
                {
                    var placement = opening.Run(control);
                    _epoch++;
                    return placement;
                }
                if (prepared.Searches.Length > 0) return FinishSearch(prepared, control, legacyBudget: false);
                if (prepared.Kind != DecisionKind.Setup && prepared.Legal.Count == 1)
                    return Only(prepared.Immediate!, prepared.Where);
                _epoch++;
                return prepared.Immediate;
            }, linked.Token).ConfigureAwait(false);
        }
        catch (AggregateException error) when (error.Flatten().InnerExceptions.All(e => e is TimeoutException))
        { throw new TimeoutException("The prepared MCTS decision exceeded its end-to-end time budget.", error); }
        finally
        {
            if (claimed) prepared.Complete();
            Volatile.Write(ref _deciding, 0);
        }
    }

    /// <summary>Single-use detached search payload: forked engines/trees and copied offers. Contains no live engine, sampler, or view.</summary>
    public sealed class PreparedMctsDecision : IPreparedAgentDecision
    {
        internal Guid Owner { get; }
        internal long Epoch { get; }
        public DecisionKind Kind { get; }
        public TimeSpan Preparation { get; internal set; }
        internal double SamplingMs { get; }
        internal IReadOnlyList<PlayerAction> Legal { get; private set; }
        internal MctsSearch[] Searches { get; private set; }
        internal DecisionContext Where { get; }
        internal MctsOptions Options { get; }
        internal Stopwatch Clock { get; }
        internal PlayerAction? Immediate { get; private set; }
        /// <summary>The opening placement to try out, for a setup decision that is searched.</summary>
        internal OpeningSearch? Opening { get; set; }
        internal SearchControl Control { get; set; }
        private int _state;

        internal PreparedMctsDecision(Guid owner, long epoch, DecisionKind kind, IReadOnlyList<PlayerAction> legal,
            MctsSearch[] searches, DecisionContext where, MctsOptions options, Stopwatch clock, double preparationMs, PlayerAction? immediate)
        {
            Owner = owner; Epoch = epoch; Kind = kind; Legal = legal; Searches = searches; Where = where;
            Options = options; Clock = clock; SamplingMs = preparationMs; Preparation = TimeSpan.FromMilliseconds(preparationMs); Immediate = immediate;
        }
        internal void Claim()
        {
            if (Interlocked.CompareExchange(ref _state, 1, 0) != 0) throw new InvalidOperationException("Prepared decisions are single-use and must be alive.");
        }
        internal void Complete() { Searches = []; Legal = []; Immediate = null; Opening = null; Volatile.Write(ref _state, 2); }
        public void Dispose()
        {
            int state = Interlocked.CompareExchange(ref _state, 2, 0);
            if (state == 1) throw new InvalidOperationException("Cancel and await the worker before disposing its prepared data.");
            if (state == 0) { Searches = []; Legal = []; Immediate = null; Opening = null; }
        }
    }
}
