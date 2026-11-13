using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Model;

namespace PocketEngine.Simulation;

public sealed record ManifestIdentity(string Id, string Hash);
public sealed record ManifestAgent(string Id, string BehaviorHash, string Behavior);
public sealed record ManifestDeck(string Id, string Hash);
public sealed record ManifestSchedule(long MasterSeed, int PairsPerMatchup, List<Matchup> Matchups);

/// <summary>A run was started under other agents, decks, rules or cards than the ones it is being continued under; every difference is named.</summary>
public sealed class RunIncompatibleException : Exception
{
    public IReadOnlyList<string> Differences { get; }
    public RunIncompatibleException(IReadOnlyList<string> differences) : base("This run cannot be continued here:\n  " + string.Join("\n  ", differences)) => Differences = differences;
}

/// <summary>
/// What a run is, written once as `manifest.json` when it starts: the matchups, pairs and master seed, and the identity of everything the games depend on - each agent's behaviour hash, each deck's content hash,
/// the ruleset and card-database hashes, the random-number generator and the step limit. Resuming recomputes all of it from the current checkout and refuses on any difference, so a run is never a mixture
/// of games played by different agents or under different rules. The schedule is stored resolved (the matchup list itself), so resuming does not depend on re-running a builder.
/// </summary>
public sealed record RunManifest
{
    public const int CurrentFormat = 1;
    public const string CurrentSeedDerivation = "pocket-sim/1";

    public int Format { get; init; } = CurrentFormat;
    public string SeedDerivation { get; init; } = CurrentSeedDerivation;
    /// <summary>Free text for people ("round robin of mcts-200, heuristic"); not part of the identity.</summary>
    public string Description { get; init; } = "";
    public DateTimeOffset Created { get; init; }
    public ManifestIdentity Ruleset { get; init; } = new("", "");
    public ManifestIdentity CardDatabase { get; init; } = new("", "");
    public string RngAlgorithm { get; init; } = "";
    public int RngVersion { get; init; }
    public int MaxSteps { get; init; }
    public List<ManifestAgent> Agents { get; init; } = new();
    public List<ManifestDeck> Decks { get; init; } = new();
    public ManifestSchedule Schedule { get; init; } = new(0, 1, new());
    /// <summary>SHA-256 of everything above except `Created` and `Description`: two manifests with the same fingerprint describe the same run.</summary>
    public string Fingerprint { get; init; } = "";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>The manifest of this schedule played with this environment. Only the agents and decks the schedule uses are recorded.</summary>
    public static RunManifest Create(Schedule schedule, string description, SimulationEnvironment env, int maxSteps, DateTimeOffset? created = null)
    {
        var agentIds = schedule.Matchups.SelectMany(m => new[] { m.AgentA, m.AgentB }).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var deckIds = schedule.Matchups.SelectMany(m => new[] { m.DeckA, m.DeckB }).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        var agents = agentIds.Select(id => env.Specs.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException($"Unknown agent '{id}'"))
            .Select(s => new ManifestAgent(s.Id, s.BehaviorHash(), s.CanonicalBehavior())).ToList();
        var decks = deckIds.Select(id => env.Decks.FirstOrDefault(d => d.DeckId == id) ?? throw new ArgumentException($"Unknown deck '{id}'"))
            .Select(d => new ManifestDeck(d.DeckId, ContentHash.OfJson(d))).ToList();
        var rng = new Util.Rng(0);
        var m = new RunManifest
        {
            Description = description, Created = created ?? DateTimeOffset.UtcNow,
            Ruleset = new(env.Ruleset.Identity.Id, env.Ruleset.Identity.Hash), CardDatabase = new(env.Cards.Identity.Id, env.Cards.Identity.Hash),
            RngAlgorithm = rng.Algorithm, RngVersion = rng.AlgorithmVersion, MaxSteps = maxSteps, Agents = agents, Decks = decks,
            Schedule = new(schedule.MasterSeed, schedule.PairsPerMatchup, schedule.Matchups.ToList()),
        };
        return m with { Fingerprint = m.ComputeFingerprint() };
    }

    private string ComputeFingerprint() =>
        ContentHash.OfText(JsonSerializer.Serialize(this with { Created = default, Description = "", Fingerprint = "" }, Options));

    public Schedule ToSchedule() => new(Schedule.Matchups, Schedule.PairsPerMatchup, Schedule.MasterSeed);

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static RunManifest Parse(string json, string source)
    {
        RunManifest m;
        try { m = JsonSerializer.Deserialize<RunManifest>(json, Options) ?? throw new JsonException("empty"); }
        catch (JsonException e) { throw new InvalidDataException($"Run manifest {source}: {e.Message}", e); }
        if (m.Format != CurrentFormat) throw new InvalidDataException($"Run manifest {source}: format {m.Format} is not the one this build reads ({CurrentFormat})");
        if (m.Fingerprint != m.ComputeFingerprint()) throw new InvalidDataException($"Run manifest {source}: its fingerprint does not match its content (the file was edited)");
        return m;
    }

    /// <summary>
    /// One line per difference between what this run was started with and what `env` is now; empty when the run can be continued. The schedule itself is not compared (it is read from this manifest);
    /// what is compared is everything its games depend on.
    /// </summary>
    public IReadOnlyList<string> Differences(SimulationEnvironment env)
    {
        var d = new List<string>();
        RunManifest now;
        try { now = Create(ToSchedule(), Description, env, MaxSteps, Created); }
        catch (ArgumentException e) { return new[] { e.Message }; }
        if (SeedDerivation != CurrentSeedDerivation) d.Add($"game seeds: the run used '{SeedDerivation}', this build derives '{CurrentSeedDerivation}'");
        if (Ruleset.Id != now.Ruleset.Id) d.Add($"ruleset: the run used '{Ruleset.Id}', now '{now.Ruleset.Id}'");
        else if (Ruleset.Hash != now.Ruleset.Hash) d.Add($"ruleset '{Ruleset.Id}': its rules changed since the run started");
        if (CardDatabase.Id != now.CardDatabase.Id) d.Add($"card database: the run used [{CardDatabase.Id}], now [{now.CardDatabase.Id}]");
        else if (CardDatabase.Hash != now.CardDatabase.Hash) d.Add($"card database [{CardDatabase.Id}]: a card changed since the run started");
        if (RngAlgorithm != now.RngAlgorithm || RngVersion != now.RngVersion) d.Add($"random numbers: the run used {RngAlgorithm} v{RngVersion}, now {now.RngAlgorithm} v{now.RngVersion}");
        foreach (var a in Agents)
        {
            var cur = now.Agents.FirstOrDefault(x => x.Id == a.Id);
            if (cur != null && cur.BehaviorHash != a.BehaviorHash) d.Add($"agent '{a.Id}': it played as {a.Behavior}, now {cur.Behavior}");
        }
        foreach (var k in Decks)
        {
            var cur = now.Decks.FirstOrDefault(x => x.Id == k.Id);
            if (cur != null && cur.Hash != k.Hash) d.Add($"deck '{k.Id}': its list changed since the run started");
        }
        return d;
    }

    /// <summary>Throws <see cref="RunIncompatibleException"/> naming every difference, if there are any.</summary>
    public void RequireCompatible(SimulationEnvironment env)
    {
        var d = Differences(env);
        if (d.Count > 0) throw new RunIncompatibleException(d);
    }
}
