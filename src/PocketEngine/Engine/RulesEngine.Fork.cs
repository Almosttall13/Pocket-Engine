using PocketEngine.Events;
using PocketEngine.Util;

namespace PocketEngine.Engine;

public sealed partial class RulesEngine
{
    /// <summary>
    /// A second engine holding an independent copy of this game, at exactly this point: the same state, the same position in the random-number stream, the same invariant history and
    /// settings. From here the two never touch: an action on one changes nothing on the other, and given the same actions they play out identically (same events, same draws).
    /// Costs one <see cref="GameState.Clone"/> (a few dozen small allocations), not a save and a load: this is the call for looking ahead, undo and fuzzing from a mid-game position.
    /// The copy's events go to `events`, or to a fresh <see cref="EventBus"/> (no listeners, an empty log); this engine's bus and listeners stay with this engine. The ruleset and card
    /// database are shared (read-only). Like <see cref="Save"/>, legal at any time but not from an event listener (and, unlike Save, any number of threads may fork the same idle engine at once), and not from a faulted engine (its game may be unsound).
    /// </summary>
    public RulesEngine Fork(EventBus? events = null) => ForkWith(events, null);

    /// <summary>The copy of <see cref="Fork"/> with its own random stream `rng` (null: a fork of this engine's, which replays the same dice). A determinization needs a stream that is NOT this game's, or the copy would roll the real game's future coin flips.</summary>
    internal RulesEngine ForkWith(EventBus? events, IRandomProvider? rng)
    {
        RequireGame();
        if (_fault != null) throw new EngineFault("The engine has faulted, so its game may be unsound and is not copied; load an earlier save or start a new game.", _fault);
        // A copy only READS this game, so any number may be made at once from different threads (the workers of a search each forking the root position). It is refused only while
        // something is CHANGING the game - a listener inside an action, or another thread's action - which is exactly when the game is half-done and not worth copying.
        Interlocked.Increment(ref _forkers);
        try
        {
            int changing = Interlocked.CompareExchange(ref _changingThread, 0, 0);
            if (changing == Environment.CurrentManagedThreadId) throw FromListener(nameof(Fork));
            if (changing != 0) throw OnAnotherThread(nameof(Fork));
            var copy = new RulesEngine(_ruleset, _cardDB, events ?? new EventBus(), rng ?? _rng.Fork()) { VerifyInvariants = VerifyInvariants, AllowScenarios = AllowScenarios };
            copy.State = State.Clone();
            copy._monitor = _monitor.Clone();
            return copy;
        }
        finally { Interlocked.Decrement(ref _forkers); }
    }
}
