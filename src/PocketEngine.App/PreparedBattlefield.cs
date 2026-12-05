using System.Globalization;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.App.Presentation;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>App-owned, verified read-only projection for the scene milestone. No live session is retained.</summary>
public static class PreparedBattlefield
{
    public static async Task<ImmutableArray<BattlefieldPresentation>> ReadLocalizedAsync(IEnumerable<string> cardSets, string rulesJson,
        string matchJson, IReadOnlyList<CultureInfo> cultures)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        var cards = new CardDatabase();
        foreach (string json in cardSets)
            cards.LoadSet(JsonSerializer.Deserialize<CardSetFile>(json, options) ?? throw new InvalidDataException("Empty card set."));
        cards.ValidateEvolutionLinks();
        var rules = JsonSerializer.Deserialize<Ruleset>(rulesJson, options) ?? throw new InvalidDataException("Empty ruleset.");
        if (rules.Validate() is { Count: > 0 } problems) throw new InvalidDataException(string.Join("; ", problems));
        var file = LocalMatchFile.FromJson(matchJson);
        await using var session = LocalGameSession.Restore(rules, cards, file);
        var progress = await session.AdvanceResultAsync().ConfigureAwait(false);
        if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId is not { } viewer)
            throw new InvalidDataException("Prepared fixture has no human decision.");
        var update = await session.ReadResultAsync(viewer).ConfigureAwait(false);
        if (!update.Outcome.Succeeded || update.Value == null) throw new InvalidDataException("Prepared fixture could not be read.");
        // Restore once; locale changes project the same authorized snapshot and never replay or resample.
        return cultures.Select(culture => new BattlefieldProjector(cards, rules.Board.BenchSize, culture, rules.Win.PointsToWin)
            .Project(update.Value) with { IsReadOnly = true }).ToImmutableArray();
    }
}
