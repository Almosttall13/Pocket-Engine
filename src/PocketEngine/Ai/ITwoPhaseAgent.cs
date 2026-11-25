using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Actions;
using PocketEngine.Model;

namespace PocketEngine.Ai;

/// <summary>Owned, single-use decision input. Cancel and join its worker before disposal.</summary>
public interface IPreparedAgentDecision : IDisposable { }

/// <summary>Prepare under the live-engine gate; decide on owned input outside that gate; the host alone admits the proposal.</summary>
public interface ITwoPhaseAgent
{
    string PlayerId { get; }
    IPreparedAgentDecision Prepare(DecisionRequest request, CancellationToken cancellation = default);
    Task<PlayerAction?> DecideAsync(IPreparedAgentDecision prepared, CancellationToken cancellation = default);
}

public static class TwoPhaseAgents
{
    /// <summary>Adapts an agent built without a live action generator. Search agents use their native detached-fork implementation.</summary>
    public static ITwoPhaseAgent AsTwoPhase(this IAgent agent) => agent as ITwoPhaseAgent ?? new SnapshotAgent(agent);

    private sealed class SnapshotAgent(IAgent agent) : ITwoPhaseAgent
    {
        private static readonly JsonSerializerOptions ViewOptions = new(ActionJson.Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };
        private int _running;
        private long _epoch;
        public string PlayerId => agent.PlayerId;
        public IPreparedAgentDecision Prepare(DecisionRequest request, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _running) != 0) throw new InvalidOperationException("This agent already has a decision worker.");
            if (request.View.ViewerId != PlayerId || !Enum.IsDefined(request.Kind)) throw new ArgumentException("Invalid decision scope.", nameof(request));
            var view = JsonSerializer.Deserialize<GameView>(JsonSerializer.Serialize(request.View, ViewOptions), ViewOptions)!;
            var legal = request.Legal.Select(action => ActionJson.Deserialize(ActionJson.Serialize(action))).ToArray();
            cancellation.ThrowIfCancellationRequested();
            return new Snapshot(this, _epoch, request with { View = view, Legal = legal }, cancellation);
        }
        public async Task<PlayerAction?> DecideAsync(IPreparedAgentDecision prepared, CancellationToken cancellation = default)
        {
            if (prepared is not Snapshot input || !ReferenceEquals(input.Owner, this)) throw new ArgumentException("Foreign prepared decision.", nameof(prepared));
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) throw new InvalidOperationException("This agent already has a decision worker.");
            bool claimed = false;
            try
            {
                if (input.Epoch != _epoch) throw new InvalidOperationException("This prepared decision is stale.");
                input.Claim(); claimed = true;
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(input.Cancellation, cancellation);
                var result = await Task.Run(() =>
                {
                    linked.Token.ThrowIfCancellationRequested();
                    var request = input.Request!;
                    PlayerAction? proposal = request.Kind switch
                    {
                        DecisionKind.Setup => agent.DecideSetup(request.View),
                        DecisionKind.PendingChoice => agent.DecidePendingChoice(request.View, request.Legal.Cast<SubmitChoiceAction>().ToArray()),
                        DecisionKind.Action => agent.DecideAction(request.View, request.Legal),
                        _ => throw new ArgumentOutOfRangeException(nameof(prepared)),
                    };
                    linked.Token.ThrowIfCancellationRequested();
                    return proposal == null ? null : ActionJson.Deserialize(ActionJson.Serialize(proposal));
                }, linked.Token).ConfigureAwait(false);
                _epoch++;
                return result;
            }
            finally { if (claimed) input.Complete(); Volatile.Write(ref _running, 0); }
        }
        private sealed class Snapshot(SnapshotAgent owner, long epoch, DecisionRequest request, CancellationToken cancellation) : IPreparedAgentDecision
        {
            internal SnapshotAgent Owner => owner;
            internal long Epoch => epoch;
            internal CancellationToken Cancellation => cancellation;
            internal DecisionRequest? Request { get; private set; } = request;
            private int _state;
            internal void Claim() { if (Interlocked.CompareExchange(ref _state, 1, 0) != 0) throw new InvalidOperationException("Prepared decisions are single-use."); }
            internal void Complete() { Request = null; Volatile.Write(ref _state, 2); }
            public void Dispose()
            {
                int state = Interlocked.CompareExchange(ref _state, 2, 0);
                if (state == 1) throw new InvalidOperationException("Cancel and join the worker before disposal.");
                if (state == 0) Request = null;
            }
        }
    }
}
