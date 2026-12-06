using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// A game as data: where it started and every action the engine ACCEPTED, in order. Played again by <see cref="GameReplay"/> against the same rules and cards it comes out
/// move for move, event for event and draw for draw - the engine's randomness is deterministic, so (start + actions) is the whole game. It is what a replay viewer shows, what a bug
/// report attaches, and what a server can keep instead of a log of states. Make one with <see cref="RulesEngine.RecordActions"/> and <see cref="RulesEngine.ExportRecording"/>.
/// <para>
/// A recording starts either from nothing (<see cref="GameId"/>, <see cref="Players"/>, <see cref="RngState"/>: StartGame as it was called) or from a saved game
/// (<see cref="InitialSave"/>: the game was loaded, and only what happened after is recorded). Exactly one of the two is set.
/// </para>
/// </summary>
/// <param name="Version">The recording format (<see cref="CurrentVersion"/>). Only the current one is read.</param>
/// <param name="Compatibility">The ruleset, cards and random-number algorithm the game was played with: a replay under others is refused, as a load is.</param>
/// <param name="SaveVersion">The save format the final-state hash was computed in.</param>
public sealed record RecordedGame(
    int Version, SaveCompatibility Compatibility, [property: JsonRequired] int SaveVersion,
    string? GameId, List<PlayerSetup>? Players, [property: JsonRequired] long Seed, [property: JsonRequired] DeckRules Rules, string? RngState,
    string? InitialSave,
    IReadOnlyList<PlayerAction> Actions, RecordedOutcome Outcome)
{
    public const int CurrentVersion = 1;

    /// <summary>The recording as JSON text (the format of <see cref="ActionJson"/>).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, ActionJson.Options);

    /// <summary>Reads a recording. Throws <see cref="InvalidDataException"/> for text that is not one, or for a format version this engine does not read.</summary>
    public static RecordedGame FromJson(string json)
    {
        try
        {
            using (var doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("version", out var v)
                    || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int version))
                    throw new InvalidDataException("Not a recorded game: it has no valid version");
                if (version != CurrentVersion)
                    throw new InvalidDataException($"recording format: version {version} is not the version this engine reads ({CurrentVersion})");
            }
            var rec = JsonSerializer.Deserialize<RecordedGame>(json, ActionJson.Options) ?? throw new InvalidDataException("Empty recording");
            ActionJson.RequireNonNull(rec, "recording");
            bool anyOpeningField = rec.Players != null || rec.GameId != null || rec.RngState != null;
            bool hasOpening = rec.Players != null && rec.GameId != null && !string.IsNullOrWhiteSpace(rec.RngState);
            if (rec.InitialSave == null ? !hasOpening : anyOpeningField || string.IsNullOrWhiteSpace(rec.InitialSave))
                throw new InvalidDataException("A recording starts either from a new game (gameId, players, rngState) or from a save (initialSave), not both and not neither");
            if (!Enum.IsDefined(rec.Rules) || !Enum.IsDefined(rec.Outcome.Status)
                || (rec.Outcome.WinReason is { } reason && !Enum.IsDefined(reason)))
                throw new InvalidDataException("The recording contains an unknown rule, status, or win reason.");
            if (rec.Outcome.FinalStateSha256.Length != 64 || !rec.Outcome.FinalStateSha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("The recording needs a SHA-256 final-state hash.");
            return rec;
        }
        catch (JsonException ex) { throw new InvalidDataException("Not a recorded game: " + ex.Message, ex); }
        catch (NotSupportedException ex) { throw new InvalidDataException("The recording contains an action without a supported type.", ex); }
    }
}

/// <summary>How the recorded game ended up, so a replay can prove it is the same game: the status, the winner and a hash of the final saved state (which includes the random-number position).</summary>
/// <param name="FinalStateSha256">SHA-256 (lower-case hex) of <see cref="RulesEngine.Save"/> after the last action.</param>
public sealed record RecordedOutcome([property: JsonRequired] GameStatus Status, string? WinnerId, WinReason? WinReason,
    [property: JsonRequired] int TurnNumber, string FinalStateSha256)
{
    internal static string Hash(string save) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(save))).ToLowerInvariant();
}

/// <summary>A replay stopped being the recorded game: the engine refused an action the recording says it accepted, or the game ended somewhere else. Something differs from when it was recorded.</summary>
public sealed class ReplayDivergedException : Exception
{
    /// <summary>The 0-based index of the action in the recording at which it diverged, or the number of actions when the final state is what differed.</summary>
    public int ActionIndex { get; }
    public ReplayDivergedException(int actionIndex, string message) : base(message) { ActionIndex = actionIndex; }
}

/// <summary>A replay in progress: the engine at some action of the recording, advanced one action at a time (a viewer that steps and scrubs) or all at once (<see cref="GameReplay.Run"/>).</summary>
public sealed class ReplaySession
{
    public RulesEngine Engine { get; }
    public RecordedGame Recording { get; }
    /// <summary>How many actions have been played.</summary>
    public int Position { get; private set; }
    public int Count => Recording.Actions.Count;
    public bool AtEnd => Position >= Count;

    internal ReplaySession(RulesEngine engine, RecordedGame recording) { Engine = engine; Recording = recording; }

    /// <summary>Plays the next recorded action and returns what it did. Throws <see cref="ReplayDivergedException"/> if the engine refuses it.</summary>
    public StateTransition Next()
    {
        if (AtEnd) throw new InvalidOperationException("The replay is at its end");
        var action = Recording.Actions[Position];
        if (!Engine.TryPerformAction(action, out var transition, out var refusal))
            throw new ReplayDivergedException(Position, $"action {Position} ({action.GetType().Name} by {action.PlayerId}) was accepted when the game was recorded but is refused now: {refusal}");
        Position++;
        return transition!;
    }

    /// <summary>Plays what is left, then checks the game ended as recorded. Returns the engine.</summary>
    public RulesEngine Finish() => Finish(null);

    /// <summary>Finishes the same verified replay, reporting durations only when requested.</summary>
    public RulesEngine Finish(Action<string, double>? timing)
    {
        var clock = timing == null ? null : Stopwatch.StartNew();
        while (!AtEnd) Next();
        timing?.Invoke("replay.actions", clock!.Elapsed.TotalMilliseconds);
        VerifyOutcome(timing);
        return Engine;
    }

    /// <summary>At the end of the recording: the game's status, winner and final state are the recorded ones. Throws <see cref="ReplayDivergedException"/> otherwise.</summary>
    public void VerifyOutcome() => VerifyOutcome(null);

    private void VerifyOutcome(Action<string, double>? timing)
    {
        var clock = timing == null ? null : Stopwatch.StartNew();
        if (!AtEnd) throw new InvalidOperationException("The replay has not reached its end");
        var view = Engine.ViewFor(null); var want = Recording.Outcome;
        if (view.Status != want.Status || view.WinnerId != want.WinnerId || view.WinReason != want.WinReason || view.TurnNumber != want.TurnNumber)
            throw new ReplayDivergedException(Count, $"the replay ended as {view.Status} (winner {view.WinnerId ?? "none"}, {view.WinReason?.ToString() ?? "no reason"}, turn {view.TurnNumber}) but was recorded as {want.Status} (winner {want.WinnerId ?? "none"}, {want.WinReason?.ToString() ?? "no reason"}, turn {want.TurnNumber})");
        timing?.Invoke("verification.status", clock!.Elapsed.TotalMilliseconds); clock?.Restart();
        string save = Engine.Save();
        timing?.Invoke("verification.save", clock!.Elapsed.TotalMilliseconds); clock?.Restart();
        string hash = RecordedOutcome.Hash(save);
        timing?.Invoke("verification.sha256", clock!.Elapsed.TotalMilliseconds);
        if (hash != want.FinalStateSha256)
            throw new ReplayDivergedException(Count, "the replay reached the recorded status, but its final state is not the recorded one (a different draw, damage or card somewhere along the way)");
    }
}

/// <summary>Plays a <see cref="RecordedGame"/> again.</summary>
public static class GameReplay
{
    /// <summary>
    /// Sets up a replay at its first action: checks the recording against the ruleset, cards and random-number algorithm given (a mismatch is a <see cref="SaveIncompatibleException"/>
    /// naming every difference, exactly as for a load), then starts the recorded game (or loads its save) in a fresh engine. `rng` is the random-number provider to replay with
    /// (default: the engine's own, <see cref="Rng"/>); its position is set from the recording. Events go to `events` (default: a new bus).
    /// </summary>
    public static ReplaySession Begin(RecordedGame recording, Ruleset ruleset, CardDatabase cards, IRandomProvider? rng = null, EventBus? events = null, bool verifyInvariants = false, bool recordActions = false)
        => Begin(recording, ruleset, cards, rng, events, verifyInvariants, recordActions, null);

    /// <summary>Begins the same compatibility-checked replay with optional duration-only diagnostics.</summary>
    public static ReplaySession Begin(RecordedGame recording, Ruleset ruleset, CardDatabase cards, IRandomProvider? rng,
        EventBus? events, bool verifyInvariants, bool recordActions, Action<string, double>? timing)
    {
        rng ??= new Rng();
        var current = SaveCompatibility.Of(ruleset, cards, rng, timing);
        var clock = timing == null ? null : Stopwatch.StartNew();
        var differences = recording.Compatibility.Differences(current);
        if (recording.SaveVersion != SaveGame.CurrentVersion) differences.Add($"save format: recorded with version {recording.SaveVersion}, this engine writes version {SaveGame.CurrentVersion}");
        if (differences.Count > 0) throw new SaveIncompatibleException(differences);
        timing?.Invoke("compatibility.compare", clock!.Elapsed.TotalMilliseconds); clock?.Restart();

        var engine = new RulesEngine(ruleset, cards, events ?? new EventBus(), rng)
        {
            VerifyInvariants = verifyInvariants,
            RecordActions = recordActions,
        };
        if (recording.InitialSave != null) engine.Load(recording.InitialSave);
        else
        {
            try { rng.Restore(recording.RngState!); }
            catch (FormatException ex) { throw new InvalidDataException("The recording has an invalid random-number state.", ex); }
            try { engine.StartGame(recording.GameId!, recording.Players!, recording.Seed, recording.Rules); }
            catch (RuleViolation ex) { throw new InvalidDataException("The recorded opening setup is invalid. " + ex.Message, ex); }
            catch (OverflowException ex) { throw new InvalidDataException("The recorded opening setup has a deck count that is too large.", ex); }
        }
        timing?.Invoke("replay.initialize", clock!.Elapsed.TotalMilliseconds);
        return new ReplaySession(engine, recording);
    }

    /// <summary>The whole game, verified: <see cref="Begin"/>, every action, then the check that it ended as recorded. Returns the finished engine.</summary>
    public static RulesEngine Run(RecordedGame recording, Ruleset ruleset, CardDatabase cards, IRandomProvider? rng = null, EventBus? events = null, bool verifyInvariants = false) =>
        Begin(recording, ruleset, cards, rng, events, verifyInvariants).Finish();
}
