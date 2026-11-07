using System.Text.Json;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// A DIAGNOSTIC, not a mechanism: it detects, it does not make anything atomic. It snapshots everything admission must not change - the whole game state (boards,
/// pending choice, continuation frames, per-game counters), the position of the random-number stream, the length of the event log, and the process-wide
/// hand-built-card counter - before an action, and compares it after the action is turned down (see RulesEngine.PerformAction, only with VerifyInvariants on).
/// A difference means admission changed something before refusing, i.e. a bug. What actually guarantees refusals are clean is the contract enforced by the engine
/// itself (docs/refusal-contract.md): RuleViolation can only come from admission, and a failure after resolution begins is an EngineFault, never a refusal.
/// </summary>
public sealed class RefusalAudit
{
    private readonly string _state, _rng;
    private readonly int _events, _instanceSequence, _choiceSequence, _handBuilt;

    private RefusalAudit(string state, string rng, int events, int instanceSequence, int choiceSequence, int handBuilt)
        => (_state, _rng, _events, _instanceSequence, _choiceSequence, _handBuilt) = (state, rng, events, instanceSequence, choiceSequence, handBuilt);

    public static RefusalAudit Capture(GameState state, IRandomProvider rng, EventBus events) => new(
        JsonSerializer.Serialize(state, SaveGameJson.Options), rng.Snapshot(), events.Count,
        (int)state.InstanceSequence, (int)state.ChoiceSequence, CardInstance.HandBuiltCount);

    /// <summary>What differs between this capture and `after`, one sentence each; empty when nothing does.</summary>
    public List<string> Differences(RefusalAudit after)
    {
        var d = new List<string>();
        if (_events != after._events) d.Add($"{after._events - _events} event(s) were emitted");
        if (_rng != after._rng) d.Add($"the random-number stream moved ({_rng} -> {after._rng})");
        if (_instanceSequence != after._instanceSequence) d.Add($"the card-id counter moved ({_instanceSequence} -> {after._instanceSequence})");
        if (_choiceSequence != after._choiceSequence) d.Add($"the choice counter moved ({_choiceSequence} -> {after._choiceSequence})");
        if (_handBuilt != after._handBuilt) d.Add($"{after._handBuilt - _handBuilt} card(s) were built outside the game's own numbering");
        if (_state != after._state) d.Add("the game state changed, near: " + Near(_state, after._state));
        return d;
    }

    /// <summary>A short excerpt of both versions where they first differ.</summary>
    private static string Near(string a, string b)
    {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        string Cut(string s) => s.Substring(Math.Max(0, i - 40), Math.Min(s.Length - Math.Max(0, i - 40), 90));
        return $"before ...{Cut(a)}... / after ...{Cut(b)}...";
    }
}
