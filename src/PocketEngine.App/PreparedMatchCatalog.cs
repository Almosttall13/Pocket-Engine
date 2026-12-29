using PocketEngine.Ai;
using PocketEngine.Actions;
using System.Collections.Immutable;
using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>App-owned packaged content. Views receive projections and controller commands, never definitions.</summary>
public sealed partial class PreparedMatchCatalog
{
    private static readonly Lazy<Task<PreparedReader>> Reader = new(() => Task.Run(PreparedReader.Create));
    /// <summary>Prepares only the content JSON contracts; no files, assets, match or UI is accessed.</summary>
    public static Task PrepareReaderAsync() => Reader.Value;
    private readonly CardDatabase _cards;
    private readonly Lazy<Ruleset> _standard;
    private readonly ImmutableDictionary<string, Ruleset> _rulesets;
    private readonly ImmutableDictionary<string, LocalMatchFile> _matches;
    private readonly ImmutableDictionary<string, DeckList> _decks;
    private PreparedMatchCatalog(CardDatabase cards, Ruleset? standard, ImmutableDictionary<string, Ruleset> rulesets, ImmutableDictionary<string, LocalMatchFile> matches,
        ImmutableArray<DeckOption> deckOptions, ImmutableDictionary<string, DeckList> decks)
    {
        _cards = cards; _rulesets = rulesets; _matches = matches; Decks = deckOptions; _decks = decks;
        // Without a named default, new matches use the ruleset of the first prepared match (read on first use, not at startup). The start screen
        // draws that ruleset's empty table, so only the id the recording names is read here, not the whole recording.
        _standard = standard != null ? new(standard) : new(() => matches.IsEmpty ? rulesets.Values.OrderBy(r => r.RulesetId, StringComparer.Ordinal).First()
            : DefaultRulesFor(matches[matches.Keys.Order(StringComparer.Ordinal).First()]));
    }

    /// <summary>The ids of the rulesets this catalog can play, the default first.</summary>
    public ImmutableArray<string> RulesetIds => [_standard.Value.RulesetId, .. _rulesets.Keys.Where(id => id != _standard.Value.RulesetId).Order(StringComparer.Ordinal)];
    /// <summary>The prepared matches, by name, in name order.</summary>
    public ImmutableArray<string> Scenarios => [.. _matches.Keys.Order(StringComparer.Ordinal)];
    /// <summary>
    /// The decks a new match can be played with, packaged and local, by display name. Every deck is listed, even one that cannot be played: its
    /// <see cref="DeckOption.Problems"/> say why, per ruleset, so a picker can show the reason instead of the deck silently missing.
    /// </summary>
    public ImmutableArray<DeckOption> Decks { get; }
    /// <summary>How well the computer can play in a new match.</summary>
    public OpponentLevels Levels { get; private init; } = OpponentLevels.Simple;
    /// <summary>The definition behind a deck option that could be read and resolved; null for an unknown or unreadable one.</summary>
    internal DeckList? DeckDefinition(string id) => _decks.GetValueOrDefault(id);
    /// <summary>What a match is made from by hand; for checks.</summary>
    internal (CardDatabase Cards, Ruleset Rules) Content => (_cards, _standard.Value);
    /// <summary>The table a prepared match is drawn on: the shape of the ruleset its recording names.</summary>
    public TableShape TableFor(string scenario) => PresentationAdapter.ToTable(RulesFor(_matches[scenario]));

    public static PreparedMatchCatalog Load(IEnumerable<string> cardSets, string rulesJson, IReadOnlyDictionary<string, string> matches,
        Action<string, double>? timing = null, IReadOnlyDictionary<string, string>? decks = null)
    {
        // One ruleset is the default for new matches too, as it always was.
        using var document = JsonDocument.Parse(rulesJson);
        string? id = document.RootElement.TryGetProperty("rulesetId", out var value) ? value.GetString() : null;
        return Load(cardSets, [rulesJson], id, matches, timing, decks);
    }

    /// <summary>
    /// Load packaged content with every ruleset it carries. A prepared match is played under the ruleset its recording names
    /// (`compatibility.rulesetId`), not a fixed one. <paramref name="defaultRulesetId"/> is the one new matches use; when null, the ruleset
    /// of the first prepared match by name (or the first ruleset by id, with no matches). <paramref name="decks"/> maps a deck's name
    /// (its file name without extension, which is its <see cref="DeckOption.Id"/>) to its JSON; a deck that cannot be read or played is listed with its problems, never thrown.
    /// <paramref name="levelsJson"/> is the opponent levels; without it there is the simple player alone.
    /// </summary>
    public static PreparedMatchCatalog Load(IEnumerable<string> cardSets, IEnumerable<string> rulesetsJson, string? defaultRulesetId,
        IReadOnlyDictionary<string, string> matches, Action<string, double>? timing = null, IReadOnlyDictionary<string, string>? decks = null, string? levelsJson = null)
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
        // The prepared matches' files need nothing else here, so they are read alongside the cards.
        var fileReads = Task.Run(() => matches.ToImmutableDictionary(p => p.Key, p => LocalMatchFile.FromJson(p.Value), StringComparer.Ordinal));
        // Each set file is parsed on its own, so the files are parsed in parallel (the first alone, as it builds the shared contracts); the sets
        // are then added in file order, and a file that cannot be read fails the load as before, the first such file by order.
        string[] sources = [.. cardSets];
        var sets = new CardSetFile?[sources.Length];
        var errors = new Exception?[sources.Length];
        long prepareTicks = 0;
        void Parse(int index)
        {
            try
            {
                var set = JsonSerializer.Deserialize<CardSetFile>(sources[index], options) ?? throw new InvalidDataException("Empty card set.");
                // The per-card checks run here too, on the same worker, so they share the parallel parse; LoadSet below then only adds the cards.
                long check = Stopwatch.GetTimestamp(); cards.PrepareSet(set); Interlocked.Add(ref prepareTicks, Stopwatch.GetTimestamp() - check);
                sets[index] = set;
            }
            catch (Exception error) { errors[index] = error; }
        }
        long start = Stopwatch.GetTimestamp();
        double firstJsonTime = 0, validationTime = 0;
        if (sources.Length > 0) { Parse(0); firstJsonTime = Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
        if (sources.Length > 1 && errors[0] == null) Parallel.For(1, sources.Length, Parse);
        double jsonTime = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        for (int i = 0; i < sources.Length; i++)
        {
            if (errors[i] is { } error) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
            long validation = Stopwatch.GetTimestamp(); cards.LoadSet(sets[i]!);
            validationTime += Stopwatch.GetElapsedTime(validation).TotalMilliseconds;
        }
        timing?.Invoke("content.cards-json", jsonTime);
        timing?.Invoke("content.cards-json-first", firstJsonTime);
        timing?.Invoke("content.cards-json-rest", jsonTime - firstJsonTime);
        timing?.Invoke("content.cards-json-metadata", reader.Resolver.Milliseconds - metadataBefore);
        timing?.Invoke("content.cards-validation", validationTime);
        // Summed over the workers (so it can exceed its share of cards-json, which it is part of).
        timing?.Invoke("content.cards-prepare-cpu", Stopwatch.GetElapsedTime(0, prepareTicks).TotalMilliseconds);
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
        var files = fileReads.GetAwaiter().GetResult();
        timing?.Invoke("content.fixture-json", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var builtRulesets = rulesets.ToImmutable();
        var (deckOptions, playable) = ReadDecks(decks ?? new Dictionary<string, string>(), cards, builtRulesets);
        timing?.Invoke("content.decks", clock.Elapsed.TotalMilliseconds); clock.Restart();
        var levels = levelsJson == null ? OpponentLevels.Simple : OpponentLevels.Read(levelsJson);
        timing?.Invoke("content.levels", clock.Elapsed.TotalMilliseconds);
        return new(cards, standard, builtRulesets, files, deckOptions, playable) { Levels = levels };
    }

    /// <summary>Every deck as an option with its problems under each ruleset, and the definitions of the decks that could be read and resolved.</summary>
    private static (ImmutableArray<DeckOption>, ImmutableDictionary<string, DeckList>) ReadDecks(IReadOnlyDictionary<string, string> decks, CardDatabase cards,
        ImmutableDictionary<string, Ruleset> rulesets)
    {
        // Each deck is read and checked on its own (the card database is only read), so the decks are checked in parallel and gathered in their given order.
        var entries = decks.ToArray();
        var read = new (DeckOption Option, DeckList? Definition)[entries.Length];
        Parallel.For(0, entries.Length, i => read[i] = ReadDeck(entries[i].Key, entries[i].Value, cards, rulesets));
        var options = ImmutableArray.CreateBuilder<DeckOption>(entries.Length);
        var definitions = ImmutableDictionary.CreateBuilder<string, DeckList>(StringComparer.Ordinal);
        foreach (var (option, definition) in read)
        {
            options.Add(option);
            if (definition != null) definitions[option.Id] = definition;
        }
        return ([.. options.OrderBy(o => o.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.Id, StringComparer.Ordinal)], definitions.ToImmutable());
    }

    /// <summary>One deck as an option with its problems under each ruleset, and its definition when it could be read and resolved.</summary>
    private static (DeckOption, DeckList?) ReadDeck(string id, string json, CardDatabase cards, ImmutableDictionary<string, Ruleset> rulesets)
    {
        DeckList deck;
        try { deck = DeckList.FromJson(json, id); }
        catch (InvalidDataException error)
        {
            return (Unplayable(id, id, [], 0, new DeckProblem("DECK_UNREADABLE", error.Message), rulesets.Keys), null);
        }
        return CheckDeck(id, deck, cards, rulesets);
    }

    private static (DeckOption, DeckList?) CheckDeck(string id, DeckList deck, CardDatabase cards, ImmutableDictionary<string, Ruleset> rulesets)
    {
        string name = string.IsNullOrWhiteSpace(deck.DisplayName) ? id : deck.DisplayName;
        ImmutableArray<string> energy = [.. deck.EnergyTypes ?? []];
        // A damaged file can hold any number: it must not overflow the sums here and in the engine's checks.
        long total = deck.Cards?.Where(c => c != null).Sum(c => (long)Math.Max(0, c.Count)) ?? 0;
        int count = (int)Math.Min(total, int.MaxValue);
        if (total > int.MaxValue) return (Unplayable(id, name, energy, count, new DeckProblem("DECK_UNREADABLE", $"Deck '{id}' has an impossible number of cards"), rulesets.Keys), null);
        if (deck.Cards == null || deck.Cards.Any(c => c == null) || deck.EnergyTypes == null)
            return (Unplayable(id, name, energy, count, new DeckProblem("DECK_UNREADABLE", $"Deck '{id}' has a missing card or Energy type list"), rulesets.Keys), null);
        List<DeckListEntry> resolved;
        try { resolved = deck.Resolve(cards); }
        catch (InvalidOperationException error)
        {
            string missing = string.Join(", ", deck.Cards.Where(e => !cards.All().Any(d => d.SetId == e.Set && d.Name == e.Name && (e.Id == null || d.Id == e.Id)))
                .Select(e => string.IsNullOrWhiteSpace(e.Name) ? e.Id ?? "?" : e.Name).Distinct());
            return (Unplayable(id, name, energy, count, new DeckProblem("DECK_UNRESOLVED", error.Message) { Cards = missing }, rulesets.Keys), null);
        }
        var setup = new PlayerSetup(name, [.. energy], resolved);
        var problems = rulesets.ToImmutableDictionary(p => p.Key, p => SetupValidator.ValidateDeck(p.Value, cards, setup)
            .Select(Problem).ToImmutableArray(), StringComparer.Ordinal);
        return (new DeckOption(id, name, energy, count, problems) { Warnings = [.. SetupValidator.DeckWarnings(cards, resolved).Select(Problem)] }, deck);

        DeckProblem Problem(SetupProblem problem) => new(problem.Code, problem.Message)
            { CardKey = problem.CardKey, Cards = problem.CardKey is { } key ? cards.Get(key).Name : "" };
    }

    private static DeckOption Unplayable(string id, string name, ImmutableArray<string> energy, int count, DeckProblem problem, IEnumerable<string> rulesetIds) =>
        new(id, name, energy, count, rulesetIds.ToImmutableDictionary(r => r, _ => ImmutableArray.Create(problem), StringComparer.Ordinal));
    // Attribution only: delegates to the engine's content contracts (generated, with reflection for anything else).
    // Prepare time can overlap platform startup. Resolver time during parsing
    // is included in cards-json; neither is an additive process-total stage.
    private sealed class TimedResolver : IJsonTypeInfoResolver
    {
        private readonly IJsonTypeInfoResolver _inner = PocketEngine.Model.ContentJson.Strict.TypeInfoResolver!;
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
            // The engine's strict content options, whose compile-time contracts (ContentReadContext) replace reflection-built ones.
            var options = new JsonSerializerOptions(PocketEngine.Model.ContentJson.Strict) { TypeInfoResolver = resolver };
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
    /// <summary>
    /// A controller for this content. A new match takes its seed from <paramref name="nextSeed"/>; by default each one is drawn at random, so no two
    /// new matches deal the same (the seed is recorded with the match, so a saved match still replays exactly). Tests pass a fixed sequence.
    /// </summary>
    public MatchController CreateController(Func<long>? nextSeed = null) =>
        new(_cards, _standard.Value, nextSeed ?? (() => Random.Shared.NextInt64(1, long.MaxValue))) { Rulesets = _rulesets };

    private Task? _startPrepared;
    /// <summary>
    /// Does ahead of time the work every new match's start needs that depends only on this content, so that Start reaches the opening
    /// placement sooner: the card database's identity (a hash over every definition, which each match records, then cached), and a
    /// rehearsal deal. The rehearsal deals one match between the first two playable decks under the default ruleset, lets the AI place,
    /// reads and projects the human's opening decision, and drops it. It changes nothing a real match uses; what it leaves behind is what
    /// the runtime builds on first use (JSON contracts for saves, recordings, actions and views, and code compiled on first call), which
    /// otherwise a phone builds after Start is pressed. Run it while the player is still on the start screen. Optional: a start that comes
    /// first simply does that work itself; a rehearsal that fails is ignored.
    /// </summary>
    public Task PrepareStartAsync() => _startPrepared ??= Task.Run(async () =>
    {
        _ = _cards.Identity;
        try { await RehearseStartAsync().ConfigureAwait(false); }
        catch (Exception error) { Trace.TraceWarning("Start rehearsal skipped: {0}", error.GetType().Name); }
    });

    private async Task RehearseStartAsync()
    {
        var rules = _standard.Value;
        var decks = Decks.Where(d => d.IsPlayableUnder(rules.RulesetId)).Select(d => _decks[d.Id]).Take(2).ToArray();
        if (decks.Length == 0) return;
        LocalSeat Seat(DeckList deck, string id, SeatController controller) => new(new PlayerSetup(id, deck.EnergyTypes, deck.Resolve(_cards)), controller);
        await using var session = LocalGameSession.Start(rules, _cards, "start-rehearsal", 1, Seat(decks[0], "Player 1", SeatController.Human),
            Seat(decks[^1], "Player 2", SeatController.Heuristic), aiPlacesFirst: true);
        var progress = await session.AdvanceResultAsync().ConfigureAwait(false);
        if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId is not { } viewer) return;
        var update = await session.ReadResultAsync(viewer).ConfigureAwait(false);
        if (update.Outcome.Succeeded && update.Value != null) _ = new BattlefieldProjector(_cards, rules, CultureInfo.GetCultureInfo("en")).Project(update.Value);
    }

    /// <summary>
    /// How long the computer takes for each of its decisions at `level` on this device, in milliseconds: one whole match between two built-in decks, picked by `seed`, against the simple player.
    /// For measuring a phone; nothing in the game calls it. Runs on the thread pool.
    /// </summary>
    public Task<IReadOnlyList<double>> MeasureThinkingAsync(string level, long seed, CancellationToken cancellation = default) => Task.Run<IReadOnlyList<double>>(async () =>
    {
        const string you = "Player 1", them = "Player 2";
        var rules = _standard.Value;
        var opponent = Levels.Find(level) ?? throw new ArgumentException("Unknown opponent level '" + level + "'.", nameof(level));
        var decks = Decks.Where(d => d.IsPlayableUnder(rules.RulesetId)).Select(d => _decks[d.Id]).ToArray();
        LocalSeat Seat(DeckList deck, string id, SeatController controller) => new(new PlayerSetup(id, deck.EnergyTypes, deck.Resolve(_cards)), controller);
        await using var session = LocalGameSession.Start(rules, _cards, "thinking-" + seed, seed, Seat(decks[(int)(seed % decks.Length)], you, SeatController.Human),
            Seat(decks[(int)((seed * 7 + 3) % decks.Length)], them, opponent.Controller), aiPlacesFirst: true, search: opponent.SearchFor(seed));
        var script = new HeuristicAgent(you, _cards, GameDriver.AgentRng(seed));
        var times = new List<double>();
        for (int step = 0; step < 1500; step++)
        {
            cancellation.ThrowIfCancellationRequested();
            long started = Stopwatch.GetTimestamp();
            var progress = await session.AdvanceAsync().ConfigureAwait(false);
            if (progress.WaitingPlayerId == null) times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            if (progress.Status == GameStatus.Finished) return times;
            if (progress.WaitingPlayerId != you) continue;
            var update = await session.ReadSeatAsync(you).ConfigureAwait(false);
            var decision = update.Decision!; var legal = decision.Request.Legal;
            PlayerAction action = decision.Request.Kind switch
            {
                DecisionKind.Setup => script.DecideSetup(update.View),
                DecisionKind.PendingChoice => script.DecidePendingChoice(update.View, legal.OfType<SubmitChoiceAction>().ToArray()),
                _ => script.DecideAction(update.View, legal) ?? new EndTurnAction(you),
            };
            if (await session.SubmitDecisionAsync(decision.Token, action).ConfigureAwait(false) != null) throw new InvalidOperationException("The measured match refused a listed action.");
        }
        return times;
    }, cancellation);

    /// <summary>The ruleset new matches use unless one is named: the first of <see cref="RulesetIds"/>.</summary>
    public string DefaultRulesetId => _standard.Value.RulesetId;

    /// <summary>
    /// Starts a new match on <paramref name="controller"/>: you play <paramref name="playerDeckId"/> in the first seat, the computer plays
    /// <paramref name="opponentDeckId"/> at <paramref name="level"/> (the simple player when null), under <paramref name="rulesetId"/> (the default when null). The engine then deals, flips the coin and asks each
    /// player for their opening board: the controller's first decision is the human's opening placement. Refused (ArgumentException, nothing started) for an
    /// unknown ruleset, level or deck, or a deck that cannot be played under the ruleset: a picker offers only decks whose <see cref="DeckOption.IsPlayableUnder"/> holds.
    /// A deck in <paramref name="saved"/> (the player's own, by id) comes before a packaged one of the same id.
    /// </summary>
    public Task StartAsync(MatchController controller, string playerDeckId, string opponentDeckId, string? rulesetId = null,
        string? level = null, IReadOnlyDictionary<string, SavedDeck>? saved = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        var rules = RulesNamed(rulesetId);
        var opponent = level == null ? new OpponentLevel("easy") : Levels.Find(level) ?? throw new ArgumentException("Unknown opponent level '" + level + "'.", nameof(level));
        var player = Playable(playerDeckId, rules.RulesetId, saved, nameof(playerDeckId));
        var other = Playable(opponentDeckId, rules.RulesetId, saved, nameof(opponentDeckId));
        return controller.RunAsync(() => controller.StartAsync(player, other, opponent, rules));
    }

    /// <summary>
    /// Deals a match for two people at two tables, each of which joins one of its seats (<see cref="MatchController.JoinAsync"/>). Decks and ruleset are refused as
    /// for a match against the computer. The caller disposes the match.
    /// </summary>
    /// <param name="players">The two players' names, which must differ. They are their ids in the match, so both players see them.</param>
    public Task<SharedMatch> ShareAsync(string firstDeckId, string secondDeckId, string? rulesetId = null, long? seed = null,
        IReadOnlyDictionary<string, SavedDeck>? saved = null, (string First, string Second)? players = null)
    {
        var rules = RulesNamed(rulesetId);
        var (one, two) = players ?? ("Player 1", "Player 2");
        if (string.IsNullOrWhiteSpace(one) || string.IsNullOrWhiteSpace(two) || one == two) throw new ArgumentException("Two players need two names.", nameof(players));
        PlayerSetup Setup(string player, string deckId, string parameter)
        {
            var deck = Playable(deckId, rules.RulesetId, saved, parameter);
            return new(player, deck.EnergyTypes, deck.Resolve(_cards));
        }
        return SharedMatch.StartAsync(rules, _cards, seed ?? Random.Shared.NextInt64(1, long.MaxValue),
            Setup(one, firstDeckId, nameof(firstDeckId)), Setup(two, secondDeckId, nameof(secondDeckId)));
    }

    /// <summary>
    /// Which cards and rules this content has, by ruleset: two devices can play a match under a ruleset when they have the same identity for it. The first call hashes every
    /// card, unless a match was started before.
    /// </summary>
    public ImmutableDictionary<string, string> ContentIdentities() => _identities ??= _rulesets.ToImmutableDictionary(p => p.Key, p => p.Value.Identity.Hash + "/" + _cards.Identity.Hash, StringComparer.Ordinal);
    private ImmutableDictionary<string, string>? _identities;

    private Ruleset RulesNamed(string? rulesetId) => _rulesets.TryGetValue(rulesetId ?? DefaultRulesetId, out var rules) ? rules
        : throw new ArgumentException("Unknown ruleset '" + rulesetId + "'.", nameof(rulesetId));

    private DeckList Playable(string deckId, string rulesetId, IReadOnlyDictionary<string, SavedDeck>? saved, string parameter)
    {
        var own = saved?.GetValueOrDefault(deckId);
        var option = own?.Option ?? Decks.FirstOrDefault(d => d.Id == deckId) ?? throw new ArgumentException("Unknown deck '" + deckId + "'.", parameter);
        if (!option.IsPlayableUnder(rulesetId) || (own != null ? own.Definition : DeckDefinition(deckId)) is not { } deck)
            throw new ArgumentException("Deck '" + deckId + "' cannot be played under " + rulesetId + ": "
                + string.Join("; ", option.Problems.GetValueOrDefault(rulesetId, []).Select(p => p.Message)), parameter);
        return deck;
    }
    /// <summary>
    /// The table before any match is dealt, under <paramref name="rulesetId"/> (the default when null), one per culture: both boards empty, with
    /// the ruleset's Bench, points target and other <see cref="Presentation.TableShape"/> parts, read-only, with no decision. A start screen
    /// draws it instead of replaying a prepared match, so nothing is restored before the player picks decks.
    /// </summary>
    public ImmutableArray<PocketEngine.Presentation.BattlefieldPresentation> EmptyTable(IReadOnlyList<CultureInfo> cultures, string? rulesetId = null)
    {
        string id = rulesetId ?? DefaultRulesetId;
        if (!_rulesets.TryGetValue(id, out var rules)) throw new ArgumentException("Unknown ruleset '" + id + "'.", nameof(rulesetId));
        const string you = "Player 1", them = "Player 2";
        static PlayerView Empty(string player) => new(player, [], 0, null, [], [], 0, 0, [], [], null, false, []);
        var view = new GameView("empty-table", you, GameStatus.Setup, null, 0, null, null, null, [you, them], null,
            new Dictionary<string, PlayerView>(StringComparer.Ordinal) { [you] = Empty(you), [them] = Empty(them) }, null);
        return cultures.Select(culture => new BattlefieldProjector(_cards, rules, culture).Project(new SeatUpdate(view, [], 0, null)) with { IsReadOnly = true })
            .ToImmutableArray();
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<ImmutableArray<PocketEngine.Presentation.LibraryCard>>>> _library = new(StringComparer.Ordinal);
    /// <summary>
    /// Every released card as printed, in <paramref name="culture"/>'s language, for a card browser: over a thousand, so it is made off the caller's thread, once for each language.
    /// </summary>
    public Task<ImmutableArray<PocketEngine.Presentation.LibraryCard>> LibraryAsync(CultureInfo culture) =>
        _library.GetOrAdd(culture.Name, _ => new(() => Task.Run(() => new BattlefieldProjector(_cards, _standard.Value, culture).Library()))).Value;
    private Ruleset DefaultRulesFor(LocalMatchFile file) =>
        file.PeekRulesetId() is { } id && _rulesets.TryGetValue(id, out var rules) ? rules : RulesFor(file);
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
