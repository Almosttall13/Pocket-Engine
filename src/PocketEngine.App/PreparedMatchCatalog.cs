using System.Collections.Immutable;
using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PocketEngine.App.Presentation;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>App-owned packaged content. Views receive projections and controller commands, never definitions.</summary>
public sealed class PreparedMatchCatalog
{
    private static readonly Lazy<Task<PreparedReader>> Reader = new(() => Task.Run(PreparedReader.Create));
    /// <summary>Prepares only reflection JSON contracts; no files, assets, match or UI is accessed.</summary>
    public static Task PrepareReaderAsync() => Reader.Value;
    private readonly CardDatabase _cards;
    private readonly Lazy<Ruleset> _standard;
    private readonly ImmutableDictionary<string, Ruleset> _rulesets;
    private readonly ImmutableDictionary<string, LocalMatchFile> _matches;
    private PreparedMatchCatalog(CardDatabase cards, Ruleset? standard, ImmutableDictionary<string, Ruleset> rulesets, ImmutableDictionary<string, LocalMatchFile> matches)
    {
        _cards = cards; _rulesets = rulesets; _matches = matches;
        // Without a named default, new matches use the ruleset of the first prepared match (read on first use, not at startup).
        _standard = standard != null ? new(standard) : new(() => matches.IsEmpty ? rulesets.Values.OrderBy(r => r.RulesetId, StringComparer.Ordinal).First()
            : RulesFor(matches[matches.Keys.Order(StringComparer.Ordinal).First()]));
    }

    /// <summary>The ids of the rulesets this catalog can play, the default first.</summary>
    public ImmutableArray<string> RulesetIds => [_standard.Value.RulesetId, .. _rulesets.Keys.Where(id => id != _standard.Value.RulesetId).Order(StringComparer.Ordinal)];
    /// <summary>The prepared matches, by name, in name order.</summary>
    public ImmutableArray<string> Scenarios => [.. _matches.Keys.Order(StringComparer.Ordinal)];
    /// <summary>The table a prepared match is drawn on: the shape of the ruleset its recording names.</summary>
    public TableShape TableFor(string scenario) => PresentationAdapter.ToTable(RulesFor(_matches[scenario]));

    public static PreparedMatchCatalog Load(IEnumerable<string> cardSets, string rulesJson, IReadOnlyDictionary<string, string> matches,
        Action<string, double>? timing = null)
    {
        // One ruleset is the default for new matches too, as it always was.
        using var document = JsonDocument.Parse(rulesJson);
        string? id = document.RootElement.TryGetProperty("rulesetId", out var value) ? value.GetString() : null;
        return Load(cardSets, [rulesJson], id, matches, timing);
    }

    /// <summary>
    /// Load packaged content with every ruleset it carries. A prepared match is played under the ruleset its recording names
    /// (`compatibility.rulesetId`), not a fixed one. <paramref name="defaultRulesetId"/> is the one new matches use; when null, the ruleset
    /// of the first prepared match by name (or the first ruleset by id, with no matches).
    /// </summary>
    public static PreparedMatchCatalog Load(IEnumerable<string> cardSets, IEnumerable<string> rulesetsJson, string? defaultRulesetId,
        IReadOnlyDictionary<string, string> matches, Action<string, double>? timing = null)
    {
        var clock = Stopwatch.StartNew();
        var reader = Reader.Value.GetAwaiter().GetResult();
        timing?.Invoke("content.reader-wait", clock.Elapsed.TotalMilliseconds);
        timing?.Invoke("content.reader-prepare", reader.PrepareMilliseconds);
        timing?.Invoke("content.reader-metadata", reader.Resolver.Milliseconds);
        clock.Restart();
        var options = reader.Options;
        double metadataBefore = reader.Resolver.Milliseconds;
        var cards = new CardDatabase();
        double jsonTime = 0, firstJsonTime = 0, validationTime = 0;
        bool first = true;
        foreach (string json in cardSets)
        {
            long start = Stopwatch.GetTimestamp();
            var set = JsonSerializer.Deserialize<CardSetFile>(json, options) ?? throw new InvalidDataException("Empty card set.");
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            jsonTime += elapsed;
            if (first) { firstJsonTime = elapsed; first = false; }
            start = Stopwatch.GetTimestamp(); cards.LoadSet(set);
            validationTime += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        timing?.Invoke("content.cards-json", jsonTime);
        timing?.Invoke("content.cards-json-first", firstJsonTime);
        timing?.Invoke("content.cards-json-rest", jsonTime - firstJsonTime);
        timing?.Invoke("content.cards-json-metadata", reader.Resolver.Milliseconds - metadataBefore);
        timing?.Invoke("content.cards-validation", validationTime);
        timing?.Invoke("content.cards", clock.Elapsed.TotalMilliseconds); clock.Restart();
        cards.ValidateEvolutionLinks();
        var rulesets = ImmutableDictionary.CreateBuilder<string, Ruleset>(StringComparer.Ordinal);
        foreach (string rulesJson in rulesetsJson)
        {
            var rules = JsonSerializer.Deserialize<Ruleset>(rulesJson, options) ?? throw new InvalidDataException("Empty ruleset.");
            if (rules.Validate() is { Count: > 0 } problems) throw new InvalidDataException(rules.RulesetId + ": " + string.Join("; ", problems));
            if (!rulesets.TryAdd(rules.RulesetId, rules)) throw new InvalidDataException("Ruleset '" + rules.RulesetId + "' is packaged twice.");
        }
        if (rulesets.Count == 0) throw new InvalidDataException("No ruleset is packaged.");
        var standard = defaultRulesetId == null ? null
            : rulesets.TryGetValue(defaultRulesetId, out var named) ? named : throw new InvalidDataException("Default ruleset '" + defaultRulesetId + "' is not packaged.");
        timing?.Invoke("content.rules-validation", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var files = matches.ToImmutableDictionary(p => p.Key, p => LocalMatchFile.FromJson(p.Value), StringComparer.Ordinal);
        timing?.Invoke("content.fixture-json", clock.Elapsed.TotalMilliseconds);
        return new(cards, standard, rulesets.ToImmutable(), files);
    }
    // Attribution only: delegates to the unchanged reflection contract resolver.
    // Prepare time can overlap platform startup. Resolver time during parsing
    // is included in cards-json; neither is an additive process-total stage.
    private sealed class TimedResolver : IJsonTypeInfoResolver
    {
        private readonly DefaultJsonTypeInfoResolver _inner = new();
        private readonly object _gate = new();
        [ThreadStatic] private static int _depth;
        private double _milliseconds;
        public double Milliseconds { get { lock (_gate) return _milliseconds; } }
        public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
        {
            bool outermost = _depth++ == 0;
            long start = Stopwatch.GetTimestamp();
            try { return _inner.GetTypeInfo(type, options); }
            finally
            {
                _depth--;
                // Resolver calls can nest. Count only the outer span so the
                // attribution never counts the same thread's time twice.
                if (outermost) lock (_gate) _milliseconds += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
        }
    }
    private sealed record PreparedReader(JsonSerializerOptions Options, TimedResolver Resolver, double PrepareMilliseconds)
    {
        public static PreparedReader Create()
        {
            long start = Stopwatch.GetTimestamp();
            var resolver = new TimedResolver();
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                TypeInfoResolver = resolver };
            options.MakeReadOnly();
            var seen = new HashSet<Type>();
            void Prepare(Type type)
            {
                if (!seen.Add(type)) return;
                var info = options.GetTypeInfo(type);
                foreach (var property in info.Properties)
                    if (property.Get != null || property.Set != null) Prepare(property.PropertyType);
                // Opaque converters and ignored members remain opaque. Their
                // private contracts can still resolve on demand when actually used.
                if (info.Kind == JsonTypeInfoKind.Enumerable && type.IsArray) Prepare(type.GetElementType()!);
                if (info.Kind is JsonTypeInfoKind.Enumerable or JsonTypeInfoKind.Dictionary && type.IsGenericType)
                    foreach (var argument in type.GetGenericArguments()) Prepare(argument);
            }
            Prepare(typeof(CardSetFile));
            Prepare(typeof(Ruleset));
            // LocalizedText reads this from inside its converter. Other converter
            // contracts can still resolve normally on demand through reflection.
            Prepare(typeof(Dictionary<string, string>));
            return new(options, resolver, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
    public MatchController CreateController() => new(_cards, _standard.Value, () => 1) { Rulesets = _rulesets };
    private Ruleset RulesFor(LocalMatchFile file)
    {
        string id = file.ReadRecording().Compatibility.RulesetId;
        return _rulesets.TryGetValue(id, out var rules) ? rules : throw new InvalidDataException("Prepared match needs ruleset '" + id + "', which is not packaged.");
    }
    public Task RestoreAsync(MatchController controller, string scenario)
    {
        if (!_matches.TryGetValue(scenario, out var file)) throw new ArgumentException("Unknown prepared match.", nameof(scenario));
        return controller.RunAsync(() => controller.RestorePreparedAsync(file));
    }
    public async Task<ImmutableArray<BattlefieldPresentation>> PreviewAsync(string scenario, IReadOnlyList<CultureInfo> cultures,
        Action<string, double>? timing = null)
    {
        var clock = Stopwatch.StartNew();
        var file = _matches[scenario];
        var rules = RulesFor(file);
        await using var session = LocalGameSession.Restore(rules, _cards, file, out _, timing);
        timing?.Invoke("preview.restore", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var progress = await session.AdvanceResultAsync().ConfigureAwait(false);
        if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId is not { } viewer) throw new InvalidDataException("Prepared match has no human decision.");
        timing?.Invoke("preview.advance", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var update = await session.ReadResultAsync(viewer).ConfigureAwait(false);
        if (!update.Outcome.Succeeded || update.Value == null) throw new InvalidDataException("Prepared match could not be read.");
        timing?.Invoke("preview.read", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var result = cultures.Select(culture => new BattlefieldProjector(_cards, rules, culture)
            .Project(update.Value) with { IsReadOnly = true }).ToImmutableArray();
        timing?.Invoke("preview.project", clock.Elapsed.TotalMilliseconds);
        return result;
    }
}
