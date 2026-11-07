using PocketEngine.Actions;
using PocketEngine.Model;

namespace PocketEngine.Engine;

public sealed partial class RulesEngine
{
    /// <summary>
    /// Whether a game started or loaded from now on is recorded: its start and every action the engine accepts (<see cref="ExportRecording"/>). Off by default, because a search-based
    /// AI plays thousands of games on forks and has no use for the list. Set it BEFORE <see cref="StartGame"/> or <see cref="Load"/>: a game already under way is not recorded
    /// retroactively. A fork never records, and neither does a scenario game (its table was arranged by hand, outside the actions).
    /// <para>
    /// A recording replays only if the engine's random stream is the engine's alone: an agent that draws from the SAME <see cref="PocketEngine.Util.IRandomProvider"/> moves the stream
    /// between actions in a way the actions do not show. Give agents their own generator (<see cref="PocketEngine.Ai.GameDriver.AgentRng"/>); the final-state check of
    /// <see cref="GameReplay"/> names it as a divergence if they did not.
    /// </para>
    /// </summary>
    public bool RecordActions { get; set; }

    /// <summary>Whether the current game is being recorded.</summary>
    public bool IsRecording => _recorder != null;

    private ActionRecorder? _recorder;

    /// <summary>
    /// The recording of the current game so far: legal at any time (between actions, including while a choice is pending), and recording goes on afterwards. Not from an event listener,
    /// like <see cref="Save"/>, which it uses to fingerprint the state. Throws InvalidOperationException when the game is not being recorded (see <see cref="RecordActions"/>).
    /// </summary>
    public RecordedGame ExportRecording()
    {
        RequireGame();
        if (_fault != null) throw new EngineFault("The engine has faulted, so its game may be unsound and is not exported; load an earlier save or start a new game.", _fault);
        var recorder = _recorder ?? throw new InvalidOperationException(State.Scenario
            ? "A scenario game is not recorded: its table was arranged by hand, which the actions do not capture."
            : "This game is not being recorded: set RecordActions before StartGame or Load.");
        var save = Save(); // refuses from an event listener, like any read of a half-changed game
        {
            return new RecordedGame(RecordedGame.CurrentVersion, CurrentCompatibility(), SaveGame.CurrentVersion,
                recorder.GameId, recorder.Players, recorder.Seed, recorder.Rules, recorder.RngState, recorder.InitialSave,
                recorder.Actions.ToList(), new RecordedOutcome(State.Status, State.WinnerId, State.WinReason, State.TurnNumber, RecordedOutcome.Hash(save)));
        }
    }

    /// <summary>What a recording is made of while it is being kept: where the game began and the accepted actions so far.</summary>
    private sealed class ActionRecorder
    {
        public string? GameId, RngState, InitialSave;
        public List<PlayerSetup>? Players;
        public long Seed;
        public DeckRules Rules;
        public List<PlayerAction> Actions { get; } = new();

        public static ActionRecorder ForNewGame(string gameId, List<PlayerSetup> players, long seed, DeckRules rules, string rngState) => new()
        {
            GameId = gameId, Seed = seed, Rules = rules, RngState = rngState,
            // A copy: the caller owns the lists it passed to StartGame and may reuse them.
            Players = players.Select(p => new PlayerSetup(p.PlayerId, p.EnergyTypes.ToList(), p.DeckList.Select(d => d with { }).ToList())).ToList(),
        };

        public static ActionRecorder ForSave(string json) => new() { InitialSave = json };
    }
}
