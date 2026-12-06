using System.Collections.Immutable;
using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.App.Presentation;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>App-owned packaged content. Views receive projections and controller commands, never definitions.</summary>
public sealed class PreparedMatchCatalog
{
    private readonly CardDatabase _cards;
    private readonly Ruleset _rules;
    private readonly ImmutableDictionary<string, LocalMatchFile> _matches;
    private PreparedMatchCatalog(CardDatabase cards, Ruleset rules, ImmutableDictionary<string, LocalMatchFile> matches)
    { _cards = cards; _rules = rules; _matches = matches; }

    public static PreparedMatchCatalog Load(IEnumerable<string> cardSets, string rulesJson, IReadOnlyDictionary<string, string> matches,
        Action<string, double>? timing = null)
    {
        var clock = Stopwatch.StartNew();
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        var cards = new CardDatabase();
        double jsonTime = 0, validationTime = 0;
        foreach (string json in cardSets)
        {
            long start = Stopwatch.GetTimestamp();
            var set = JsonSerializer.Deserialize<CardSetFile>(json, options) ?? throw new InvalidDataException("Empty card set.");
            jsonTime += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start = Stopwatch.GetTimestamp(); cards.LoadSet(set);
            validationTime += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        timing?.Invoke("content.cards-json", jsonTime);
        timing?.Invoke("content.cards-validation", validationTime);
        timing?.Invoke("content.cards", clock.Elapsed.TotalMilliseconds); clock.Restart();
        cards.ValidateEvolutionLinks();
        var rules = JsonSerializer.Deserialize<Ruleset>(rulesJson, options) ?? throw new InvalidDataException("Empty ruleset.");
        if (rules.Validate() is { Count: > 0 } problems) throw new InvalidDataException(string.Join("; ", problems));
        timing?.Invoke("content.rules-validation", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var files = matches.ToImmutableDictionary(p => p.Key, p => LocalMatchFile.FromJson(p.Value), StringComparer.Ordinal);
        timing?.Invoke("content.fixture-json", clock.Elapsed.TotalMilliseconds);
        return new(cards, rules, files);
    }
    public MatchController CreateController() => new(_cards, _rules, () => 1);
    public Task RestoreAsync(MatchController controller, string scenario)
    {
        if (!_matches.TryGetValue(scenario, out var file)) throw new ArgumentException("Unknown prepared match.", nameof(scenario));
        return controller.RunAsync(() => controller.RestorePreparedAsync(file));
    }
    public async Task<ImmutableArray<BattlefieldPresentation>> PreviewAsync(string scenario, IReadOnlyList<CultureInfo> cultures,
        Action<string, double>? timing = null)
    {
        var clock = Stopwatch.StartNew();
        await using var session = LocalGameSession.Restore(_rules, _cards, _matches[scenario], out _, timing);
        timing?.Invoke("preview.restore", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var progress = await session.AdvanceResultAsync().ConfigureAwait(false);
        if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId is not { } viewer) throw new InvalidDataException("Prepared match has no human decision.");
        timing?.Invoke("preview.advance", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var update = await session.ReadResultAsync(viewer).ConfigureAwait(false);
        if (!update.Outcome.Succeeded || update.Value == null) throw new InvalidDataException("Prepared match could not be read.");
        timing?.Invoke("preview.read", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var result = cultures.Select(culture => new BattlefieldProjector(_cards, _rules.Board.BenchSize, culture, _rules.Win.PointsToWin)
            .Project(update.Value) with { IsReadOnly = true }).ToImmutableArray();
        timing?.Invoke("preview.project", clock.Elapsed.TotalMilliseconds);
        return result;
    }
}
