using System.Collections.Immutable;
using System.Text.Json;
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

    /// <summary>
    /// Reads the file; one that names no level, one twice, an unknown default, an unknown setting or a search that cannot run is refused (InvalidDataException).
    /// It is read by hand because every start of the client reads it: the serializer's preparation for these types alone is a noticeable part of a phone's startup.
    /// </summary>
    public static OpponentLevels Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            string? defaultId = null; var levels = ImmutableArray.CreateBuilder<OpponentLevel>();
            foreach (var part in document.RootElement.EnumerateObject())
                switch (part.Name)
                {
                    case "default": defaultId = part.Value.GetString(); break;
                    case "levels": foreach (var level in part.Value.EnumerateArray()) levels.Add(ReadLevel(level)); break;
                    default: throw Unknown(part.Name);
                }
            if (levels.Count == 0 || levels.DistinctBy(level => level.Id).Count() != levels.Count) throw new InvalidDataException("The opponent levels need an id each, no two the same.");
            if (levels.All(level => level.Id != defaultId)) throw new InvalidDataException("The default opponent level '" + defaultId + "' is not one of the levels.");
            return new(levels.ToImmutable(), defaultId!);
        }
        // Not JSON, or a value of another kind than the setting's (JsonDocument says that with an InvalidOperationException or a FormatException).
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { throw new InvalidDataException("The opponent levels cannot be read: " + error.Message, error); }
    }

    private static OpponentLevel ReadLevel(JsonElement json)
    {
        string? id = null; MctsOptions? search = null;
        foreach (var part in json.EnumerateObject())
            switch (part.Name)
            {
                case "id": id = part.Value.GetString(); break;
                case "search": search = ReadSearch(part.Value); break;
                default: throw Unknown(part.Name);
            }
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("An opponent level needs an id.");
        try { search?.Validate(); }
        catch (ArgumentOutOfRangeException error) { throw new InvalidDataException("Opponent level '" + id + "': " + error.Message, error); }
        return new(id, search);
    }

    /// <summary>How the search thinks. The seed and the threads are each match's and each device's own, so a level cannot set them.</summary>
    private static MctsOptions ReadSearch(JsonElement json)
    {
        var search = new MctsOptions();
        foreach (var part in json.EnumerateObject())
        {
            var value = part.Value;
            search = part.Name switch
            {
                "iterations" => search with { Iterations = value.GetInt32() },
                "determinizations" => search with { Determinizations = value.GetInt32() },
                "sharedTrees" => search with { SharedTrees = value.GetInt32() },
                "roundSize" => search with { RoundSize = value.GetInt32() },
                "exploration" => search with { Exploration = value.GetDouble() },
                "rolloutDepth" => search with { RolloutDepth = value.GetInt32() },
                "rollout" => search with { Rollout = Named<RolloutPolicy>(value) },
                "prior" => search with { Prior = Named<PriorKind>(value) },
                "priorWeight" => search with { PriorWeight = value.GetDouble() },
                "firstPlayUrgency" => search with { FirstPlayUrgency = value.GetDouble() },
                "priorTemperature" => search with { PriorTemperature = value.GetDouble() },
                "rolloutChoices" => search with { RolloutChoices = Named<ChoicePolicy>(value) },
                "evaluation" => search with { Evaluation = Named<EvaluationKind>(value) },
                "wideChoices" => search with { WideChoices = value.GetBoolean() },
                "openingPlayouts" => search with { OpeningPlayouts = value.GetInt32() },
                _ => throw Unknown(part.Name),
            };
        }
        return search;
    }

    private static T Named<T>(JsonElement value) where T : struct, Enum =>
        Enum.TryParse<T>(value.GetString(), ignoreCase: true, out var named) && Enum.IsDefined(named) ? named : throw new InvalidDataException("'" + value.GetString() + "' is not a " + typeof(T).Name + ".");

    private static InvalidDataException Unknown(string name) => new("The opponent levels have an unknown setting '" + name + "'.");
}
