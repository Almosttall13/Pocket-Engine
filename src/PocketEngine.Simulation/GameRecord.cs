using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Model;

namespace PocketEngine.Simulation;

public enum RecordStatus
{
    /// <summary>The game ended by the rules (a win or a draw).</summary>
    Finished,
    /// <summary>The game was still going after the step limit; it counts as a draw.</summary>
    StepLimit,
    /// <summary>Playing the game threw. The record says what; the run goes on without it, and a resume does not replay it (the same game would fail the same way).</summary>
    Error,
}

/// <summary>
/// One finished game, as one line of `games.jsonl`: which game it was (the planned game's fields, so a record can be checked against the schedule), how it ended and how long it took.
/// Everything except `ElapsedMs` is a function of the schedule and the build, so two runs of the same schedule have equal records apart from timing.
/// </summary>
public sealed record GameRecord
{
    public string Id { get; init; } = "";
    public string Matchup { get; init; } = "";
    public int Pair { get; init; }
    public int Game { get; init; }
    public long Seed { get; init; }
    public string SeatA { get; init; } = "";
    public string SeatB { get; init; } = "";
    public string DeckA { get; init; } = "";
    public string DeckB { get; init; } = "";
    public RecordStatus Status { get; init; }
    /// <summary>"A" or "B"; absent for a draw, a step limit or an error.</summary>
    public string? WinnerSeat { get; init; }
    /// <summary>The winning agent's id; absent when there is no winner.</summary>
    public string? Winner { get; init; }
    public int Turns { get; init; }
    /// <summary>The seat that moved first ("A" or "B"), from the game's own start. Absent in records written before it was kept.</summary>
    public string? FirstSeat { get; init; }
    /// <summary>The points each seat had at the end. Absent in records written before they were kept.</summary>
    public int? PointsA { get; init; }
    public int? PointsB { get; init; }
    /// <summary>The engine's win reason as its enum name (`Points`, `NoPokemonToPromote`, `TurnLimit`, ...); absent unless the game finished.</summary>
    public string? Reason { get; init; }
    /// <summary>The exception type and message, for an error.</summary>
    public string? Error { get; init; }
    public long ElapsedMs { get; init; }
    /// <summary>What the search agent in each seat did over the game (counts and sums, see <see cref="SearchSummary"/>); absent for a seat that is not a search agent, and in records written before this was kept.</summary>
    public SearchSummary? SearchA { get; init; }
    public SearchSummary? SearchB { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static GameRecord From(GameResult result, TimeSpan elapsed) => new()
    {
        Id = result.Game.Id, Matchup = result.Game.MatchupId, Pair = result.Game.Pair, Game = result.Game.Game, Seed = result.Game.Seed,
        SeatA = result.Game.SeatAAgent, SeatB = result.Game.SeatBAgent, DeckA = result.Game.DeckA, DeckB = result.Game.DeckB,
        Status = result.Outcome.Status == GameStatus.Finished ? RecordStatus.Finished : RecordStatus.StepLimit,
        WinnerSeat = result.Outcome.WinnerSeat, Winner = result.WinnerAgent, Turns = result.Outcome.Turns, Reason = result.Outcome.Reason,
        FirstSeat = result.Outcome.FirstSeat, PointsA = result.Outcome.PointsA, PointsB = result.Outcome.PointsB,
        ElapsedMs = (long)elapsed.TotalMilliseconds, SearchA = result.SearchA, SearchB = result.SearchB,
    };

    public static GameRecord Failed(PlannedGame game, Exception error, TimeSpan elapsed)
    {
        string text = $"{error.GetType().Name}: {error.Message}";
        return new()
        {
            Id = game.Id, Matchup = game.MatchupId, Pair = game.Pair, Game = game.Game, Seed = game.Seed,
            SeatA = game.SeatAAgent, SeatB = game.SeatBAgent, DeckA = game.DeckA, DeckB = game.DeckB,
            Status = RecordStatus.Error, Error = text.Length > 500 ? text[..500] : text, ElapsedMs = (long)elapsed.TotalMilliseconds,
        };
    }

    /// <summary>True when this record is the result of that planned game (every field that identifies it agrees).</summary>
    public bool Matches(PlannedGame g) =>
        Id == g.Id && Matchup == g.MatchupId && Pair == g.Pair && Game == g.Game && Seed == g.Seed && SeatA == g.SeatAAgent && SeatB == g.SeatBAgent && DeckA == g.DeckA && DeckB == g.DeckB;

    /// <summary>The same record with every measured time zeroed (the game's, and the search's): what two runs of one schedule must agree on.</summary>
    public GameRecord WithoutTiming() => this with { ElapsedMs = 0, SearchA = SearchA?.WithoutTiming(), SearchB = SearchB?.WithoutTiming() };

    public string ToJsonLine() => JsonSerializer.Serialize(this, Options);

    public static GameRecord Parse(string line)
    {
        var r = JsonSerializer.Deserialize<GameRecord>(line, Options) ?? throw new JsonException("empty record");
        if (r.Id.Length == 0) throw new JsonException("a game record needs an id");
        return r;
    }
}
