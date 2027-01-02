using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Model;

namespace PocketEngine.Simulation;

public enum AgentKind { Heuristic, Uniform, Mcts, Tactical, Effects }

/// <summary>The rollout policy of a search agent, as a spec writes it (`heuristic`, `uniform` or `tactical`).</summary>
public enum RolloutKind { Heuristic, Uniform, Tactical, Effects }

/// <summary>
/// The settings of a search agent. Only what decides how it plays and can be repeated exactly: threads (1) and a wall-clock budget (not reproducible) are deliberately not here.
/// Every field has the arena's default, so a spec that says nothing plays like `arena --challenger mcts`.
/// </summary>
public sealed record MctsSpec
{
    public int Iterations { get; init; } = 200;
    public int Determinizations { get; init; } = 8;
    /// <summary>How many trees share the samples; 0 gives each sample its own.</summary>
    public int SharedTrees { get; init; }
    /// <summary>How many tries a shared tree plays between two updates, which its threads share.</summary>
    public int RoundSize { get; init; } = 1;
    public int Depth { get; init; } = 40;
    public RolloutKind Rollout { get; init; } = RolloutKind.Heuristic;
    public double Exploration { get; init; } = 1.0;
    /// <summary>`none` (UCB1, untried actions in random order) or `heuristic` (the heuristic's preferences as priors, PUCT). With a prior, `exploration` is not used and `priorWeight`, `firstPlayUrgency` and `priorTemperature` apply.</summary>
    public PriorKind Prior { get; init; } = PriorKind.None;
    public double PriorWeight { get; init; } = 1.5;
    public double FirstPlayUrgency { get; init; } = 0.1;
    public double PriorTemperature { get; init; } = 20;
    /// <summary>How heuristic rollouts answer pending choices: `random` or `heuristic`.</summary>
    public ChoicePolicy RolloutChoices { get; init; } = ChoicePolicy.Random;
    /// <summary>How a playout cut short by `depth` is judged: `basic` or `board`.</summary>
    public EvaluationKind Evaluation { get; init; } = EvaluationKind.Basic;
    /// <summary>Weigh more of the answers to a choice of several things.</summary>
    public bool WideChoices { get; init; }
    /// <summary>Playouts spent on the opening placement; 0 places the first Basic in the hand.</summary>
    public int OpeningPlayouts { get; init; }
}

/// <summary>
/// A named, reproducible description of who plays: `heuristic`, `uniform` or a search player with fixed settings. A result names the spec that produced it, and `BehaviorHash` says whether two specs
/// play the same (the id and the description are not part of it), so a run can refuse to continue under a changed agent. Specs live as JSON in `data/ai/agents/`, one per file, named after the id.
/// </summary>
public sealed record AgentSpec
{
    public string Id { get; init; } = "";
    public AgentKind Kind { get; init; }
    public string? Description { get; init; }
    public MctsSpec? Mcts { get; init; }

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static readonly JsonSerializerOptions CanonicalOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>Ids are used in file names and in matchup ids (`a|b|deck|deck`), so they are lower-case words, digits, dots, dashes and underscores.</summary>
    public static bool IsValidId(string id) =>
        id.Length is > 0 and <= 64 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '-' or '_') && id[0] is (>= 'a' and <= 'z') or (>= '0' and <= '9');

    /// <summary>Reads one spec. Strict: an unknown member, an unknown kind or rollout, a `mcts` block on a kind that does not search, a missing one on a search player, or an out-of-range setting is an error naming `source`.</summary>
    public static AgentSpec Parse(string json, string source)
    {
        AgentSpec spec;
        try { spec = JsonSerializer.Deserialize<AgentSpec>(json, ReadOptions) ?? throw new InvalidDataException("empty"); }
        catch (Exception e) when (e is JsonException or InvalidDataException) { throw new InvalidDataException($"Agent spec {source}: {e.Message}", e); }
        spec.Validate(source);
        return spec;
    }

    public static AgentSpec LoadFromFile(string path)
    {
        var spec = Parse(File.ReadAllText(path), path);
        string expected = Path.GetFileNameWithoutExtension(path);
        if (spec.Id != expected) throw new InvalidDataException($"Agent spec {path}: the id '{spec.Id}' must match the file name '{expected}'");
        return spec;
    }

    /// <summary>The same spec with a `mcts` block written out in full for a search player (so a spec that leaves it to the defaults and one that spells them out are equal).</summary>
    public AgentSpec Resolved() => Kind == AgentKind.Mcts ? this with { Mcts = Mcts ?? new MctsSpec() } : this;

    private void Validate(string source)
    {
        void Fail(string why) => throw new InvalidDataException($"Agent spec {source}: {why}");
        if (!IsValidId(Id)) Fail($"id '{Id}' must be 1-64 characters: lower-case letters, digits, '.', '-', '_', starting with a letter or digit");
        if (!Enum.IsDefined(Kind)) Fail("unknown kind");
        if (Kind != AgentKind.Mcts)
        {
            if (Mcts != null) Fail($"a '{Kind.ToString().ToLowerInvariant()}' agent takes no 'mcts' settings");
            return;
        }
        var m = Mcts ?? new MctsSpec();
        if (m.Iterations is < 1 or > 1_000_000) Fail("mcts.iterations must be 1 to 1000000");
        if (m.Determinizations < 1 || m.Determinizations > m.Iterations) Fail("mcts.determinizations must be at least 1 and at most mcts.iterations (each sample gets iterations / determinizations)");
        if (m.Depth is < 1 or > 1000) Fail("mcts.depth must be 1 to 1000");
        if (!(m.Exploration > 0 && m.Exploration <= 100)) Fail("mcts.exploration must be above 0 and at most 100");
        if (!Enum.IsDefined(m.Rollout)) Fail("unknown mcts.rollout");
        if (!Enum.IsDefined(m.Prior)) Fail("unknown mcts.prior");
        if (!Enum.IsDefined(m.RolloutChoices)) Fail("unknown mcts.rolloutChoices");
        if (!Enum.IsDefined(m.Evaluation)) Fail("unknown mcts.evaluation");
        if (m.SharedTrees < 0 || m.SharedTrees > m.Determinizations) Fail("mcts.sharedTrees must be 0 to mcts.determinizations");
        if (m.RoundSize is < 1 or > 1000 || (m.RoundSize > 1 && (m.SharedTrees == 0 || m.Prior == PriorKind.None))) Fail("mcts.roundSize must be 1 to 1000, and above 1 needs mcts.sharedTrees and a prior");
        if (m.OpeningPlayouts is < 0 or > 100_000) Fail("mcts.openingPlayouts must be 0 to 100000");
        var d = new MctsSpec();
        if (m.Prior == PriorKind.None)
        {
            if (m.PriorWeight != d.PriorWeight || m.FirstPlayUrgency != d.FirstPlayUrgency || m.PriorTemperature != d.PriorTemperature)
                Fail("mcts.priorWeight, firstPlayUrgency and priorTemperature only apply with \"prior\": \"heuristic\"");
        }
        else
        {
            if (m.Exploration != d.Exploration) Fail("mcts.exploration is not used with a prior (selection is PUCT: use priorWeight)");
            if (!(m.PriorWeight > 0 && m.PriorWeight <= 100)) Fail("mcts.priorWeight must be above 0 and at most 100");
            if (!(m.FirstPlayUrgency >= 0 && m.FirstPlayUrgency <= 1)) Fail("mcts.firstPlayUrgency must be 0 to 1");
            if (!(m.PriorTemperature > 0 && m.PriorTemperature <= 1000)) Fail("mcts.priorTemperature must be above 0 and at most 1000");
        }
        if (m.RolloutChoices == ChoicePolicy.Heuristic && m.Rollout == RolloutKind.Uniform) Fail("mcts.rolloutChoices \"heuristic\" needs \"rollout\": \"heuristic\" or \"tactical\" (uniform rollouts answer at random)");
    }

    /// <summary>
    /// What decides how this agent plays, in a fixed form: kind and, for a search player, every setting that is in use. Id and description are left out. A setting that does nothing in this configuration is left out too
    /// (`exploration` with a prior, the prior's knobs without one), and a feature that is off is not mentioned, so a spec written before the feature existed keeps its form and its hash.
    /// </summary>
    public string CanonicalBehavior()
    {
        var r = Resolved();
        var root = new JsonObject { ["kind"] = JsonValue.Create(r.Kind.ToString().ToLowerInvariant()) };
        if (r.Kind != AgentKind.Mcts) { root["mcts"] = null; return root.ToJsonString(); }
        var m = r.Mcts!;
        var mcts = new JsonObject
        {
            ["iterations"] = m.Iterations, ["determinizations"] = m.Determinizations, ["depth"] = m.Depth, ["rollout"] = m.Rollout.ToString().ToLowerInvariant(),
        };
        if (m.Prior == PriorKind.None) mcts["exploration"] = m.Exploration;
        else
        {
            mcts["prior"] = m.Prior.ToString().ToLowerInvariant(); mcts["priorWeight"] = m.PriorWeight; mcts["firstPlayUrgency"] = m.FirstPlayUrgency; mcts["priorTemperature"] = m.PriorTemperature;
        }
        if (m.RolloutChoices != ChoicePolicy.Random) mcts["rolloutChoices"] = m.RolloutChoices.ToString().ToLowerInvariant();
        if (m.Evaluation != EvaluationKind.Basic) mcts["evaluation"] = m.Evaluation.ToString().ToLowerInvariant();
        if (m.SharedTrees > 0) mcts["sharedTrees"] = m.SharedTrees;
        if (m.RoundSize > 1) mcts["roundSize"] = m.RoundSize;
        if (m.WideChoices) mcts["wideChoices"] = true;
        if (m.OpeningPlayouts > 0) mcts["openingPlayouts"] = m.OpeningPlayouts;
        root["mcts"] = mcts;
        return root.ToJsonString();
    }

    /// <summary>SHA-256 (lower-case hex) of <see cref="CanonicalBehavior"/>.</summary>
    public string BehaviorHash() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalBehavior()))).ToLowerInvariant();

    /// <summary>Builds the agent factory the arena and the simulation play with. `observer`, for a search player, is told about each of its decisions (see <see cref="MctsObserver"/>).</summary>
    public AgentFactory ToFactory(CardDatabase db, MctsObserver? observer = null)
    {
        var r = Resolved();
        return r.Kind switch
        {
            AgentKind.Heuristic => MctsArena.Heuristic(db),
            AgentKind.Uniform => MctsArena.UniformRandom(db),
            AgentKind.Mcts => MctsArena.Mcts(db, new MctsOptions
            {
                Iterations = r.Mcts!.Iterations,
                Determinizations = r.Mcts.Determinizations,
                SharedTrees = r.Mcts.SharedTrees,
                RoundSize = r.Mcts.RoundSize,
                RolloutDepth = r.Mcts.Depth,
                Exploration = r.Mcts.Exploration,
                Rollout = r.Mcts.Rollout switch { RolloutKind.Uniform => RolloutPolicy.UniformRandom, RolloutKind.Tactical => RolloutPolicy.Tactical, RolloutKind.Effects => RolloutPolicy.Effects, _ => RolloutPolicy.Heuristic },
                Prior = r.Mcts.Prior, PriorWeight = r.Mcts.PriorWeight, FirstPlayUrgency = r.Mcts.FirstPlayUrgency, PriorTemperature = r.Mcts.PriorTemperature, RolloutChoices = r.Mcts.RolloutChoices, Evaluation = r.Mcts.Evaluation, WideChoices = r.Mcts.WideChoices, OpeningPlayouts = r.Mcts.OpeningPlayouts,
            }, observer),
            AgentKind.Tactical => (_, id, seed) => new TacticalAgent(id, db, GameDriver.AgentRng(seed + id[0])),
            AgentKind.Effects => (_, id, seed) => new TacticalAgent(id, db, GameDriver.AgentRng(seed + id[0]), readEffects: true),
            _ => throw new InvalidOperationException($"Unknown agent kind {r.Kind}"),
        };
    }
}

/// <summary>A directory of agent specs, by id.</summary>
public static class AgentSpecs
{
    /// <summary>Loads every `*.json` in the directory, ordered by id. A duplicate id, an id that does not match its file name, or an invalid spec is an error.</summary>
    public static IReadOnlyList<AgentSpec> LoadDirectory(string directory)
    {
        var specs = Directory.GetFiles(directory, "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(AgentSpec.LoadFromFile).ToList();
        var dup = specs.GroupBy(s => s.Id).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new InvalidDataException($"Agent specs in {directory}: id '{dup.Key}' appears {dup.Count()} times");
        return specs.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
    }
}
