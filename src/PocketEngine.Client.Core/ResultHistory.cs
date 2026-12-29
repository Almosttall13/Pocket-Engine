using System.Collections.Immutable;
using System.Text.Json;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>One finished match in the history: when it ended, and what its results view showed.</summary>
public sealed record PastResult(DateTimeOffset Ended, MatchSummary Summary);

/// <summary>
/// The results of the last <see cref="Limit"/> matches (Milestone 6 G4), kept in a small JSON file beside the settings (<see cref="ClientStorage"/>). The file holds
/// names and numbers only, no cards or recordings, so a card or rules update cannot make it unreadable. A damaged file reads as no results and an entry that makes
/// no sense is left out; a failed write is ignored, as for <see cref="SettingsStore"/>. (The Battle Log is the App's <c>MatchHistory</c>.)
/// </summary>
public sealed class ResultHistory
{
    public const int Limit = 100;
    private readonly Func<string?> _path;
    /// <summary>The results of a history without a file.</summary>
    private ImmutableArray<PastResult> _unsaved = [];
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private ResultHistory(Func<string?> path) => _path = path;

    /// <summary>The history kept on this device. Where the platform has no folder for it, it lasts as long as the app runs.</summary>
    public static ResultHistory OnDevice() => new(() => ClientStorage.PathOf("match-history.json"));
    /// <summary>A history that is never written to the device, for checks and verification builds.</summary>
    public static ResultHistory InMemory() => new(() => null);

    /// <summary>The results kept, the newest first.</summary>
    public ImmutableArray<PastResult> Load()
    {
        try { return Read(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Adds the match that has just ended; past <see cref="Limit"/> the oldest goes.</summary>
    public void Add(PastResult result)
    {
        try
        {
            // A file that is there but cannot be opened now is left alone: writing would lose what it holds.
            ImmutableArray<PastResult> results = [result, .. Read().Take(Limit - 1)];
            if (_path() is not { } path) { _unsaved = results; return; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Written beside the file and moved over it, so an app that is killed meanwhile leaves the old file whole.
            string next = path + ".new";
            File.WriteAllText(next, JsonSerializer.Serialize(new Document { Results = [.. results.Select(Entry.Of)] }, Options));
            File.Move(next, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("The match result was not saved: " + error.GetType().Name); }
    }

    /// <summary>Forgets every result.</summary>
    public void Clear()
    {
        _unsaved = [];
        try { if (_path() is { } path && File.Exists(path)) File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("The match history was not cleared: " + error.GetType().Name); }
    }

    private ImmutableArray<PastResult> Read()
    {
        if (_path() is not { } path) return _unsaved;
        if (!File.Exists(path)) return [];
        string text = File.ReadAllText(path);
        try { return [.. (JsonSerializer.Deserialize<Document>(text, Options)?.Results ?? []).Select(e => e?.Result()).OfType<PastResult>().Take(Limit)]; }
        catch (JsonException) { return []; }
    }

    // The file's own shape, apart from the records the views use, so renaming one of those does not change the file.
    private sealed class Document { public List<Entry?>? Results { get; set; } }

    private sealed class Side
    {
        public string? Deck { get; set; }
        public int Points { get; set; }
        public int KnockOuts { get; set; }
        public int Damage { get; set; }
        public static Side Of(MatchSide side) => new() { Deck = side.Deck, Points = side.Points, KnockOuts = side.KnockOuts, Damage = side.DamageDealt };
        public MatchSide Facts() => new(Deck, Points, KnockOuts, Damage);
    }

    private sealed class Entry
    {
        public DateTimeOffset Ended { get; set; }
        public string? Outcome { get; set; }
        public string? Reason { get; set; }
        public int Turns { get; set; }
        public Side? You { get; set; }
        public Side? Opponent { get; set; }
        public string? Level { get; set; }

        public static Entry Of(PastResult result) => new()
        {
            Ended = result.Ended, Turns = result.Summary.Turns, You = Side.Of(result.Summary.You), Opponent = Side.Of(result.Summary.Opponent),
            Outcome = Outcomes[result.Summary.Outcome], Reason = result.Summary.Reason is { } reason ? Reasons[reason] : null, Level = result.Summary.Level,
        };

        /// <summary>The result, or null when the entry does not say who won or against whom. A reason from a later version is left out.</summary>
        public PastResult? Result()
        {
            if (You == null || Opponent == null || Key(Outcomes, Outcome) is not { } outcome) return null;
            return new(Ended, new(outcome, Key(Reasons, Reason), Turns, You.Facts(), Opponent.Facts()) { Level = Level });
        }

        private static T? Key<T>(ImmutableDictionary<T, string> names, string? name) where T : struct =>
            names.Where(n => n.Value == name).Select(n => (T?)n.Key).FirstOrDefault();
    }

    private static readonly ImmutableDictionary<MatchOutcome, string> Outcomes = new Dictionary<MatchOutcome, string>
        { [MatchOutcome.Win] = "win", [MatchOutcome.Loss] = "loss", [MatchOutcome.Draw] = "draw" }.ToImmutableDictionary();
    private static readonly ImmutableDictionary<WinReason, string> Reasons = new Dictionary<WinReason, string>
    {
        [WinReason.Points] = "points", [WinReason.NoPokemonToPromote] = "no_pokemon_to_promote", [WinReason.DeckEmpty] = "deck_empty",
        [WinReason.TurnLimit] = "turn_limit", [WinReason.Concede] = "concede",
    }.ToImmutableDictionary();
}
