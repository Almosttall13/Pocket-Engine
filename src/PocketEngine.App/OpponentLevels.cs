using System.Collections.Immutable;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai.Mcts;

namespace PocketEngine.App;

/// <summary>How well the computer plays: the simple rule-based player when <paramref name="Search"/> is null, else the search player with these settings.</summary>
public sealed record OpponentLevel(string Id, MctsOptions? Search = null)
{
    internal SeatController Controller => Search == null ? SeatController.Heuristic : SeatController.Mcts;

    /// <summary>This level's search for one match on this device. The number of threads changes how long a decision takes, never the decision; two cores are left for the table.</summary>
    internal MctsOptions? SearchFor(long seed) => Search == null ? null
        : Search with { Seed = seed, Threads = Math.Clamp(Environment.ProcessorCount - 2, 1, Search.Determinizations) };
}

/// <summary>The levels a new match offers, weakest first (`data/ai/levels.json`): which there are and how each plays is data, their names are the client's strings.</summary>
public sealed record OpponentLevels(ImmutableArray<OpponentLevel> All, string DefaultId)
{
    /// <summary>What content without a levels file offers: the simple player alone.</summary>
    public static OpponentLevels Simple { get; } = new([new("easy")], "easy");

    public OpponentLevel? Find(string? id) => All.FirstOrDefault(level => level.Id == id);

    private sealed record Document(string Default, OpponentLevel[] Levels);

    /// <summary>Reads the file; one that names no level, one twice, an unknown default or a search that cannot run is refused (InvalidDataException).</summary>
    public static OpponentLevels Read(string json)
    {
        Document document;
        try { document = JsonSerializer.Deserialize<Document>(json, ActionJson.Options) ?? throw new InvalidDataException("The opponent levels are empty."); }
        catch (JsonException error) { throw new InvalidDataException("The opponent levels cannot be read: " + error.Message, error); }
        if (document.Levels is not { Length: > 0 } levels || levels.Any(level => string.IsNullOrWhiteSpace(level?.Id)) || levels.DistinctBy(level => level.Id).Count() != levels.Length)
            throw new InvalidDataException("The opponent levels need an id each, no two the same.");
        if (levels.All(level => level.Id != document.Default)) throw new InvalidDataException("The default opponent level '" + document.Default + "' is not one of the levels.");
        foreach (var level in levels)
            try { level.Search?.Validate(); }
            catch (ArgumentOutOfRangeException error) { throw new InvalidDataException("Opponent level '" + level.Id + "': " + error.Message, error); }
        return new([.. levels], document.Default);
    }
}
