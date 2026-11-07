namespace PocketEngine.Engine;

/// <summary>
/// The engine broke its own contract: something went wrong AFTER an action had been admitted and begun to change the game. It is never a refusal and never the
/// player's fault - a <see cref="RuleViolation"/> is only ever raised before anything has changed (see docs/refusal-contract.md), so anything that fails once
/// resolution has begun (a card whose effects the loader should have rejected, a bug in a primitive) arrives here, wrapped, with the original as InnerException.
/// The game may be half-changed, so the engine refuses to continue: every later PerformAction throws this too, until a game is started or a save is loaded.
/// An invariant failure (see <see cref="InvariantViolation"/>) faults the engine the same way, because an unsound game must not be played on; that case needs VerifyInvariants on.
/// While faulted, State and CheckInvariants stay readable, GenerateLegalActions is empty and Save is refused. Fault-on-resolution-failure is enforced always, whatever <see cref="RulesEngine.VerifyInvariants"/> says.
/// </summary>
public sealed class EngineFault : Exception
{
    public EngineFault(string message, Exception? inner = null) : base(message, inner) { }
}
