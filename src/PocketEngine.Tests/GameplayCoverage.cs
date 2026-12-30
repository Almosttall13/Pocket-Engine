using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Client.Core;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>Something a player is asked, or that happens in a match, which the client does not show properly yet. The rule and what it is about name it; the detail is one case.</summary>
public sealed record GameplayGap(string Rule, string What, string Detail)
{
    public string Name => Rule + ": " + What;
}

/// <summary>One question as the client would show it: the same question from any number of cards and matches is one of these.</summary>
/// <param name="Asks">The engine's message key, or the text itself when a card's data wrote it.</param>
/// <param name="From">Where the things on offer are: the board, a hand, a deck, a discard pile.</param>
public sealed record AskedQuestion(ChoiceKindView Kind, string Asks, string From, ChoiceLayout? Drawn, bool AsText, bool ToldApart, string English, string Spanish);

/// <summary>What one released card did when it was played by the check.</summary>
public sealed class CardCoverage(string key)
{
    public string Key { get; } = key;
    /// <summary>The attacks, Abilities and Trainer effects that were really used ("attack:id", "ability:id", "play").</summary>
    public HashSet<string> Used { get; } = new(StringComparer.Ordinal);
    /// <summary>The questions raised while one of this card's own moves was being carried out.</summary>
    public HashSet<AskedQuestion> Asked { get; } = [];
    /// <summary>Every question raised in this card's matches and tables, whoever asked it.</summary>
    public HashSet<AskedQuestion> Seen { get; } = [];
    public Dictionary<string, GameplayGap> Gaps { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Events { get; } = new(StringComparer.Ordinal);
    /// <summary>What is wrong with a motion plan made while this card was played (Milestone 7 A1), one case for each rule.</summary>
    public Dictionary<string, string> Motion { get; } = new(StringComparer.Ordinal);
    public HashSet<MotionKind> Moved { get; } = [];
    public int Matches, Finished, Tables, Decisions, Plans;
    public void Add(GameplayGap gap) => Gaps.TryAdd(gap.Name, gap);
}

/// <summary>
/// The gameplay coverage check (Milestone 6 G0). Every released card gets full matches of its own, from the deal on, with a deck built round it and a player who
/// uses it whenever the rules allow, and prepared tables on which each of its moves is made directly. Each decision is read the way the client
/// reads it (<see cref="BattlefieldProjector"/>, <see cref="ChoiceDraft"/>), in both languages, and each event is offered to the Battle Log.
/// Seeds come from the card's own key, so adding or changing one card leaves every other card's matches as they were.
/// </summary>
internal static class GameplayCoverage
{
    public const string NotDrawn = "can't be drawn", CardsAsText = "cards as text", SameAnswers = "same answers", NoQuestion = "no question", NoSource = "no source", WrongCount = "wrong count",
        EnglishQuestion = "English question", EnglishAnswer = "English answer", RawAnswer = "raw answer", NoLine = "no Battle Log line", CardsNotShown = "cards not shown", NoSpanish = "no Spanish on the card", NotReached = "not reached";
    public static readonly string[] Rules = [NotDrawn, CardsAsText, SameAnswers, NoQuestion, NoSource, WrongCount, EnglishQuestion, EnglishAnswer, RawAnswer, NoLine, CardsNotShown, NoSpanish, NotReached];

    public const int MatchesPerCard = 1, TablesPerMove = 4;
    private const int MaxSteps = 400, PassiveSteps = 24;

    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en"), Es = CultureInfo.GetCultureInfo("es");
    internal static readonly Lazy<Ruleset> RulesV4 = new(() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json")));

    // Named, not "every deck in data/decks": a new deck must not change the matches of every card.
    private static readonly Lazy<IReadOnlyList<DeckList>> Opponents = new(TestData.LoadBaselineDecks);

    /// <summary>The words in the released card files: what a card names, and the questions and answers its data writes out itself.</summary>
    public static readonly Lazy<CardTexts> Texts = new(() => CardTexts.Load(Path.Combine(World.RepoRoot(), "data", "cards")));

    private const string StandInSet = "stand-in";
    /// <summary>
    /// The released cards, plus a plain Basic for each Pokémon a released card names that is not released itself (Whitney heals "your Miltank"): without one
    /// such a card could never be played here, and what it asks would go unread until its Pokémon came out.
    /// </summary>
    internal static CardDatabase Db => Database.Value;
    private static readonly Lazy<CardDatabase> Database = new(() =>
    {
        var db = CardDatabase.FromDirectory(Path.Combine(World.RepoRoot(), "data", "cards"));
        var released = db.All().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        return db.LoadSet(new CardSetFile { SetId = StandInSet, SetVersion = 1, Cards = [.. Texts.Value.Named.Where(n => !released.Contains(n)).Order(StringComparer.Ordinal).Select(n => World.Mon(n, "colorless", 100))] });
    });

    /// <summary>Every released card, in a fixed order.</summary>
    public static IReadOnlyList<CardDefinition> ReleasedCards => Cards.Value;
    private static readonly Lazy<IReadOnlyList<CardDefinition>> Cards = new(() => [.. Db.All().Where(c => c.SetId != StandInSet).OrderBy(c => c.Key, StringComparer.Ordinal)]);

    private static readonly Lazy<IReadOnlyList<CardCoverage>> Swept = new(() => Sweep(ReleasedCards));
    /// <summary>The check over every released card; played once per test run.</summary>
    public static IReadOnlyList<CardCoverage> Released => Swept.Value;

    public static IReadOnlyList<CardCoverage> Sweep(IReadOnlyList<CardDefinition> cards)
    {
        var results = new CardCoverage[cards.Count];
        Parallel.For(0, cards.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i => results[i] = Cover(cards[i]));
        return results;
    }

    /// <summary>
    /// Everything the check finds: what the matches and tables showed, the texts card data writes in English only, every event type without a line, and whatever was never reached
    /// (a move, a card's own question, a question the client has words for).
    /// </summary>
    public static IReadOnlyList<GameplayGap> Gaps(IReadOnlyList<CardCoverage> swept)
    {
        var gaps = swept.SelectMany(c => c.Gaps.Values).ToList();
        gaps.AddRange(Texts.Value.Prompts.Where(p => p.Spanish == null && !Translated(p.English)).Select(p => new GameplayGap(EnglishQuestion, p.English, p.Card)));
        gaps.AddRange(Texts.Value.Labels.Where(l => l.Spanish == null && !Translated(l.English)).Select(l => new GameplayGap(EnglishAnswer, l.English, l.Card)));
        gaps.AddRange(EventReader.ReadEveryType());
        gaps.AddRange(ReleasedCards.SelectMany(c => EnglishOnly(c).Select(what => new GameplayGap(NoSpanish, c.Key + " " + what, c.Name))));
        foreach (var card in swept)
        {
            var definition = Db.Get(card.Key);
            gaps.AddRange(MovesOf(definition).Where(m => !card.Used.Contains(m)).Select(m => new GameplayGap(NotReached, card.Key + " " + m, definition.Name + " was never seen to do it")));
            if (card.Asked.Count == 0 && CanAsk(definition)) gaps.Add(new(NotReached, card.Key + " question", definition.Name + " can ask something, and never did"));
        }
        var asked = swept.SelectMany(c => c.Seen).ToList();
        gaps.AddRange(EnglishTextResolver.Templates.Keys.Where(k => k.StartsWith("prompt.", StringComparison.Ordinal)).Except(asked.Select(q => q.Asks)).Select(k => new GameplayGap(NotReached, k, "no card asked it")));
        gaps.AddRange(Enum.GetValues<ChoiceKindView>().Except(asked.Select(q => q.Kind)).Select(k => new GameplayGap(NotReached, QuestionReader.Kind(k) + " choice", "no card asked for one")));
        return [.. gaps.DistinctBy(g => g.Name).OrderBy(g => Array.IndexOf(Rules, g.Rule)).ThenBy(g => g.What, StringComparer.Ordinal)];
    }

    /// <summary>Whether the message catalog has the Spanish for a text a card's data writes in English only.</summary>
    private static bool Translated(string english) => !string.IsNullOrWhiteSpace(MessageCatalog.For("es")?.Texts.GetValueOrDefault(english));

    /// <summary>
    /// The printed words of a card that have no Spanish. The client falls back to English for them, so an English name would stand inside a Spanish question or
    /// Battle Log line, which reading the questions cannot find: many names are the same in both languages.
    /// </summary>
    public static IEnumerable<string> EnglishOnly(CardDefinition card)
    {
        static bool Missing(LocalizedText? text) => text is { English.Length: > 0 } && string.IsNullOrWhiteSpace(text.Values.GetValueOrDefault("es"));
        if (Missing(card.LocalizedName)) yield return "name";
        var pokemon = card.Pokemon;
        foreach (var attack in pokemon?.Attacks ?? [])
        {
            if (Missing(attack.Name)) yield return "attack " + attack.Id + " name";
            if (Missing(attack.Text)) yield return "attack " + attack.Id + " text";
        }
        foreach (var ability in (pokemon?.Abilities ?? []).Concat(card.Trainer?.Ability is { } activated ? [activated] : []))
        {
            if (Missing(ability.Name)) yield return "Ability " + ability.Id + " name";
            if (Missing(ability.Text)) yield return "Ability " + ability.Id + " text";
        }
        if (Missing(card.Trainer?.Text)) yield return "text";
    }

    public static CardCoverage Cover(CardDefinition card)
    {
        var coverage = new CardCoverage(card.Key);
        for (int i = 0; i < MatchesPerCard; i++) PlayMatch(card, i, coverage);
        foreach (string move in MovesOf(card))
            for (int i = 0; i < TablesPerMove; i++) PlayTable(card, move, i, coverage);
        return coverage;
    }

    // ------------------------------------------------------------------ what a card can do

    /// <summary>The moves printed on a card: each attack, each Ability and, for a Trainer, playing it.</summary>
    public static IReadOnlyList<string> MovesOf(CardDefinition card)
    {
        var moves = new List<string>();
        if (card.Trainer is { } trainer)
        {
            moves.Add("play");
            if (trainer.Ability is { } stadium && !IsPassive(stadium)) moves.Add("ability:" + stadium.Id);
        }
        if (card.InPlayPokemon is { } pokemon)
        {
            moves.AddRange(pokemon.Attacks.Select(a => "attack:" + a.Id));
            moves.AddRange(pokemon.Abilities.Select(a => "ability:" + a.Id));
            if (moves.Count == 0) moves.Add("in play");
        }
        return moves;
    }

    /// <summary>
    /// Whether anything on the card can put a question to a player. A pick from the Active Spot alone cannot, and nor can a pick of the card itself
    /// (Solgaleo ex moves to the Active Spot): there is one Pokémon to pick, so the engine takes it without asking.
    /// </summary>
    public static bool CanAsk(CardDefinition card)
    {
        IEnumerable<EffectData> Walk(IEnumerable<EffectData>? list) => (list ?? []).SelectMany(e => new[] { e }.Concat(Walk(e.OnHeads)).Concat(Walk(e.OnTails)).Concat(Walk(e.PerHeads))
            .Concat(Walk(e.Then)).Concat(Walk(e.Options?.SelectMany(o => o.Effects))));
        var roots = (card.Trainer?.Effects ?? []).Concat(card.Trainer?.Ability?.Effects ?? []).Concat(card.Trainer?.EndOfTurn ?? [])
            .Concat((card.InPlayPokemon?.Attacks ?? []).SelectMany(a => a.Effects)).Concat((card.InPlayPokemon?.Abilities ?? []).SelectMany(a => a.Effects));
        static bool IsItself(EffectTarget? target) => target != null && EffectTargets.TryFor(target, "self") is QueryTarget q && q.Query.Filters.Any(f => f.Check == "isSource");
        bool Picks(EffectTarget? target) => target != null && PauseAnalysis.Chooses(target)
            && !(EffectTargets.TryFor(target, "self") is QueryTarget { Query.Zone.Locations: [Zones.Active] })
            && !IsItself(target);
        return Walk(roots).Any(e => Picks(e.Target) || Picks(e.Destination) || !IsItself(e.Destination) && Db.Registries.Effects.TryGet(e.Type, out var primitive) && primitive.AsksPlayer?.Invoke(e) == true);
    }

    /// <summary>An Ability nobody uses: it counts as reached once its Pokémon has been in play.</summary>
    private static bool IsPassive(AbilityDefinition ability) => ability.Usage == AbilityUsage.Passive;

    private static long Seed(string key, int attempt)
    {
        ulong hash = 14695981039346656037; // FNV-1a: string.GetHashCode differs from run to run
        foreach (char c in key) hash = (hash ^ c) * 1099511628211;
        return (long)((hash ^ (ulong)attempt * 1099511628211) % int.MaxValue) + 1;
    }

    /// <summary>The card, what it evolves from, and the cards its own text names (a Trainer that chooses "your Muk or Weezing" needs one), each with its line.</summary>
    private static List<CardDefinition> Family(CardDefinition card)
    {
        var family = Line(card);
        foreach (var named in NamedBy(card).Take(2)) family.AddRange(Line(named));
        return [.. family.DistinctBy(c => c.Name)];
    }

    private static List<CardDefinition> Line(CardDefinition card)
    {
        var line = new List<CardDefinition> { card };
        while (line[^1].Pokemon?.EvolvesFrom is { } from && line.Count < 4)
        {
            if (First(from) is not { } earlier) break;
            line.Add(earlier);
        }
        return line;
    }

    private static readonly Lazy<Dictionary<string, CardDefinition>> ByName = new(() => ReleasedCards.Concat(Db.All().Where(c => c.SetId == StandInSet)).GroupBy(c => c.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal));
    private static CardDefinition? First(string name) => ByName.Value.GetValueOrDefault(name);

    /// <summary>The cards whose name, or whose attack's name, a card's data mentions.</summary>
    private static IEnumerable<CardDefinition> NamedBy(CardDefinition card)
    {
        var found = new List<CardDefinition>();
        foreach (var (property, text) in Texts.Value.Strings.GetValueOrDefault(card.Key, []))
        {
            if (property is "name" or "en" or "es" or "fr" or "de" or "evolvesFrom") continue;
            foreach (string part in text.Split('|'))
            {
                // A name first; else an attack ("your Active Pokémon has the Psychic attack").
                var named = part == card.Name ? null : First(part);
                if (named == null && property == "value") named = ByAttack.Value.GetValueOrDefault(part);
                if (named != null && named != card && !found.Contains(named)) found.Add(named);
            }
        }
        return found;
    }

    private static readonly Lazy<Dictionary<string, CardDefinition>> ByAttack = new(() => ReleasedCards.SelectMany(c => (c.Pokemon?.Attacks ?? []).Select(a => (a.Name.English, Card: c)))
        .GroupBy(x => x.English, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Card, StringComparer.Ordinal));

    /// <summary>
    /// The Pokémon a card's data is about, for its prepared tables: the ones it names, then for each filter it uses ("a Water Pokémon with 50 HP or less") one that fits.
    /// Which one fits is drawn by hash, so a new card seldom changes the draw of the others.
    /// </summary>
    private static List<CardDefinition> Wanted(CardDefinition card, int attempt)
    {
        var wanted = NamedBy(card).Where(c => c.Pokemon != null).ToList();
        foreach (var filter in Texts.Value.Filters.GetValueOrDefault(card.Key, []))
        {
            var fits = ReleasedCards.Where(c => c.Pokemon != null && c.Name != card.Name && filter.Fits(c)).ToList();
            foreach (var c in fits.OrderBy(c => Seed(card.Key + "|" + c.Key, attempt)).Take(3)) if (!wanted.Contains(c)) wanted.Add(c);
        }
        // Each attempt begins with another one, so every one of them gets the Active Spot.
        return wanted.Count == 0 ? wanted : [.. wanted.Skip(attempt % wanted.Count), .. wanted.Take(attempt % wanted.Count)];
    }

    private static List<string> EnergyFor(CardDefinition card) => EnergyFor([card]);
    private static List<string> EnergyFor(IEnumerable<CardDefinition> cards)
    {
        var types = cards.Select(c => c.InPlayPokemon).OfType<PokemonDefinition>()
            .SelectMany(p => p.Attacks.SelectMany(a => a.Cost).Concat(p.Types)).Where(t => t is not ("colorless" or "dragon")).Distinct().Take(3).ToList();
        return types.Count > 0 ? types : ["fire"];
    }

    // ------------------------------------------------------------------ full matches

    /// <summary>A legal 20-card deck round one card: two copies of it and its family, and the same plain cards for everyone.</summary>
    public static PlayerSetup DeckFor(string playerId, CardDefinition card)
    {
        var family = Family(card);
        var entries = new List<DeckListEntry>();
        int left = 20;
        void Add(CardDefinition c)
        {
            if (left == 0 || entries.Any(e => e.Key == c.Key || Db.Get(e.Key).Name == c.Name)) return;
            int copies = Math.Min(2, left); entries.Add(new(c.Key, copies)); left -= copies;
        }
        foreach (var c in family.Take(6)) Add(c);
        foreach (string key in Fillers) Add(Db.Get(key));
        return new(playerId, EnergyFor(family), entries);
    }

    // Two evolution lines, two more Basics and Trainers that draw and search, so there are cards in every pile.
    private static readonly string[] Fillers = ["A1:A1-001", "P-A:P-A-007", "A1:A1-002", "A1:A1-003", "P-A:P-A-005", "A1:A1-033", "A1:A1-034", "P-A:P-A-001", "A1:A1-053", "A1:A1-094", "A1:A1-211"];

    private static void PlayMatch(CardDefinition card, int attempt, CardCoverage coverage)
    {
        long seed = Seed(card.Key, attempt);
        var events = new EventBus();
        var engine = new RulesEngine(RulesV4.Value, Db, events, new Rng(seed));
        var opponent = Opponents.Value[(int)(seed % Opponents.Value.Count)];
        engine.StartGameState("coverage", [DeckFor("A", card), new("B", opponent.EnergyTypes, opponent.Resolve(Db))], seed);
        var driver = new GameDriver(engine, Db, GameDriver.AgentRng(seed), ["A", "B"]);
        var watch = new Watch(engine, events, card, coverage);
        var random = new Rng(seed * 31 + 7);
        var family = Family(card).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        bool opening = true;
        driver.Submission = action => { watch.Acting(action); engine.PerformAction(action); if (opening) watch.Animate(); };
        watch.Animate(); // the deal
        driver.Setup();
        opening = false;
        driver.Interject = (step, player) =>
        {
            if (player != "A" && step % 3 != 2) return null;
            var legal = engine.GenerateLegalActions(player);
            if (legal.Count == 0) return null;
            if (player == "A" && watch.Prefer(legal, family) is { } preferred) return preferred;
            return step % 3 == 2 ? legal[random.IntRange(legal.Count)] : null; // the agent alone keeps to a few kinds of action
        };
        driver.Run(MaxSteps, (_, _) => watch.Look());
        watch.Finish();
        coverage.Matches++;
        if (engine.State.Status == GameStatus.Finished) coverage.Finished++;
    }

    // ------------------------------------------------------------------ prepared tables

    /// <summary>
    /// A table on which <paramref name="move"/> can be made at once: the card in play (or in hand) with its Energy, full Benches, damage, Tools and Special Conditions about,
    /// and cards in every pile. The attempt varies who is on the table and the coins.
    /// </summary>
    private static void PlayTable(CardDefinition card, string move, int attempt, CardCoverage coverage)
    {
        long seed = Seed(card.Key + "/" + move, attempt);
        var events = new EventBus();
        var engine = new RulesEngine(RulesV4.Value, Db, events, new Rng(seed)) { AllowScenarios = true };
        List<DeckListEntry> deck = [new("A1:A1-001", 20)];
        var family = Family(card);
        engine.StartGameState("coverage", [new("A", EnergyFor(family), deck), new("B", ["water", "fire"], deck)], seed, DeckRules.Scenario);
        var state = engine.State;
        var a = state.Player("A"); var b = state.Player("B");
        int made = 0;
        CardInstance New(string key, string owner) => CardInstance.Restore("t-" + (++made).ToString(CultureInfo.InvariantCulture), key, owner);
        CardInstance InPlay(CardDefinition c, string owner, int damage, params string[] energy)
        {
            var line = Line(c);
            var placed = New(line[^1].Key, owner);
            for (int i = line.Count - 2; i >= 0; i--) placed.Evolve(New(line[i].Key, owner));
            placed.Damage = Math.Min(damage, Math.Max(0, c.InPlayPokemon!.Hp - 10));
            placed.AttachedEnergy.AddRange(energy);
            placed.TurnPlayed = 1;
            return placed;
        }
        var wanted = Wanted(card, attempt);
        foreach (var p in state.Players.Values)
        {
            p.Hand.Clear(); p.Deck.Clear(); p.Discard.Clear(); p.Bench.Clear(); p.Active = null; p.SetupReady = true; p.TurnsTaken = 3;
            p.EnergyDiscard.AddRange(EnergyFor(family)); p.EnergyDiscard.AddRange(["water", "fire", "grass", "psychic"]);
            foreach (var c in family.Concat(wanted.Take(2)).Where(c => c != card).Concat(wanted.Take(2).SelectMany(EvolutionsOf)).DistinctBy(c => c.Key))
                { p.Deck.Add(New(c.Key, p.PlayerId)); p.Discard.Add(New(c.Key, p.PlayerId)); }
            foreach (string key in Piles) { p.Deck.Add(New(key, p.PlayerId)); p.Discard.Add(New(key, p.PlayerId)); }
            foreach (string key in Hands) p.Hand.Add(New(key, p.PlayerId));
            foreach (var c in wanted.Take(2).Select(LastStageOf).OfType<CardDefinition>()) p.Hand.Add(New(c.Key, p.PlayerId));
        }
        var types = EnergyFor(card);
        string[] energy = card.InPlayPokemon is { } self
            ? [.. self.Attacks.Select(x => x.Cost).OrderByDescending(c => c.Count).FirstOrDefault([]).Select(t => t == "colorless" ? types[0] : t), types[0], types[0]] : [];
        string[] Own(CardDefinition c) => EnergyFor(c)[0] is var type ? [type, type] : [];
        // The Bench: the Pokémon this card is about, then plain ones, with three types of Energy between them.
        var bench = wanted.Concat(Bench.Skip(attempt % 2 * 3).Concat(Bench).Select(Db.Get)).DistinctBy(c => c.Name).ToList();
        var ability = card.Pokemon?.Abilities.FirstOrDefault(x => "ability:" + x.Id == move);
        var evolvesFrom = ability?.Trigger != null && card.Pokemon!.EvolvesFrom is { } from ? First(from) : null;
        bool fromHand = card.Trainer != null || ability?.Trigger != null;
        if (fromHand) a.Hand.Insert(0, New(card.Key, "A"));
        CardInstance subject;
        if (evolvesFrom != null) subject = InPlay(evolvesFrom, "A", 30, energy);
        else if (fromHand) { subject = InPlay(bench[0], "A", 30, Own(bench[0])); bench.RemoveAt(0); }
        else subject = InPlay(card, "A", 30, energy);
        // Half of an Ability's tables have its Pokémon on the Bench. A card that comes from the hand leaves room for itself.
        int room = card.Pokemon != null && fromHand && evolvesFrom == null || card.Trainer?.PlayAsPokemon != null ? 1 : attempt % 2 == 0 ? 3 : 2;
        if (ability != null && attempt >= 2) { a.Active = InPlay(bench[0], "A", 30, Own(bench[0])); bench.RemoveAt(0); a.Bench.Add(subject); }
        else a.Active = subject;
        foreach (var c in bench.Take(room - a.Bench.Count).ToList()) a.Bench.Add(InPlay(c, "A", 40, [.. Own(c), "water"]));
        // An attack that devolves the opponent's Active Pokémon (Celebi) needs an evolved one there and room in the hand, and a Trainer about a Stage 2 one there (Max Repel) needs that:
        // otherwise they would be seen only when a random match happens to bring one.
        bool devolves = card.Pokemon?.Attacks.Any(x => x.Effects.Any(e => e.Type == "Devolve")) == true;
        bool stage2 = card.Trainer?.PlayCondition?.Any(c => c.Subject == "activeOpponent" && c.Check == "stage" && c.Value.ToString() == "stage2") == true;
        if (devolves) b.Hand.RemoveRange(0, 2);
        // A card whose player chooses what a search takes (Delcatty) needs room in the hand: with none there is nothing to choose, and nothing is asked.
        bool searches = (card.InPlayPokemon?.Attacks ?? []).SelectMany(x => x.Effects).Concat((card.InPlayPokemon?.Abilities ?? []).SelectMany(x => x.Effects)).Any(e => e.Type == "Search");
        if (searches) a.Hand.RemoveRange(1, 2);
        b.Active = InPlay(Db.Get(stage2 ? "A1:A1-003" : devolves ? "A1:A1-002" : attempt % 2 == 0 ? "A1:A1-047" : "A1:A1-084"), "B", 20, "fire", "fire", "water");
        foreach (var c in wanted.Take(1).Concat(Bench.Skip((attempt + 1) % 2 * 3).Select(Db.Get)).DistinctBy(c => c.Name).Take(attempt % 2 == 0 ? 2 : 3)) b.Bench.Add(InPlay(c, "B", 20, "water"));
        if (attempt % 2 == 0) b.Active.StatusConditions.Add(StatusCondition.Poisoned);
        if (card.Trainer?.Kind != TrainerKind.Tool) a.Bench.FirstOrDefault()?.AttachTool("A2:A2-147");
        b.Active.AttachTool("A2:A2-147"); b.Bench[0].AttachTool("A2:A2-148");
        b.Points = attempt == 1 ? 1 : 0;
        // An Ability that waits for its own Pokémon to be Knocked Out in the Active Spot (Passimian ex) needs the next hit to do it, as some Tools do.
        bool dies = a.Active == subject && ability?.Effects.Any(e => e is { Type: "Reaction", On: ReactionTrigger.KnockedOut }) == true;
        if (card.Trainer?.Kind == TrainerKind.Tool || dies) a.Active.Damage = Db.Get(a.Active.DefinitionKey).InPlayPokemon!.Hp - 10; // the next hit Knocks it Out: some Tools wait for that
        a.NextEnergy = types[0];
        state.Status = GameStatus.InProgress; state.Phase = TurnPhase.Action; state.TurnNumber = 7; state.ActivePlayerId = "A";
        engine.RebaselineInvariants();

        var watch = new Watch(engine, events, card, coverage);
        var random = new Rng(seed * 31 + 7);
        bool moved = false;
        // Nobody uses a passive Ability or a Tool: they show in what others do, so the match is played on at random and the other player attacks.
        bool tool = card.Trainer?.Kind == TrainerKind.Tool, passive = ability != null && IsPassive(ability);
        for (int step = 0; step < 60 && state.Status == GameStatus.InProgress; step++)
        {
            watch.Look();
            if (state.PendingChoice is { } pending)
            {
                var answers = engine.GenerateLegalActions(pending.PlayerId);
                Act(answers[random.IntRange(answers.Count)]);
                continue;
            }
            if ((tool && moved || dies) && attempt % 2 == 0 && state.ActivePlayerId == "A" && step < PassiveSteps) { Act(new EndTurnAction("A")); continue; }
            if (step < PassiveSteps && (passive && watch.InPlay || tool && moved))
            {
                var any = engine.GenerateLegalActions(state.ActivePlayerId!);
                // Trainers first: they are what most of these Abilities are about.
                var trainers = any.Where(x => x is PlayTrainerAction).ToList();
                var attacks = any.Where(x => x is AttackAction).ToList();
                var chosen = state.ActivePlayerId == "B" && attacks.Count > 0 ? attacks : trainers.Count > 0 && step % 2 == 0 ? trainers : any;
                Act(chosen[random.IntRange(chosen.Count)]);
                continue;
            }
            if (state.ActivePlayerId != "A" || moved) break;
            var legal = engine.GenerateLegalActions("A");
            var wantedMoves = legal.Where(x => watch.MoveOf(x) == move).ToList();
            // The card is still in the hand: play it first.
            if (wantedMoves.Count == 0) wantedMoves = [.. legal.Where(x => x is PlayTrainerAction or EvolvePokemonAction or PlayBasicPokemonAction && watch.SourceOf(x) == card.Key)];
            moved = wantedMoves.Count == 0 || watch.MoveOf(wantedMoves[0]) == move;
            // A Tool goes on the Active Pokémon, where it will be hit.
            if (tool && wantedMoves.FirstOrDefault(x => x is PlayTrainerAction { Choice.TargetInstanceId: { } on } && on == a.Active?.InstanceId) is { } onActive) wantedMoves = [onActive];
            Act(wantedMoves.Count == 0 ? new EndTurnAction("A") : wantedMoves[random.IntRange(wantedMoves.Count)]);
        }
        watch.Look();
        watch.Finish();
        coverage.Tables++;

        void Act(PlayerAction action) { watch.Acting(action); engine.PerformAction(action); }
    }

    private static IEnumerable<CardDefinition> EvolutionsOf(CardDefinition card) => ReleasedCards.Where(c => c.Pokemon?.EvolvesFrom == card.Name).Take(1);

    /// <summary>The Stage 2 a Basic ends as, or null: what Rare Candy looks for in the hand.</summary>
    internal static CardDefinition? LastStageOf(CardDefinition basic) => EvolutionsOf(basic).SelectMany(EvolutionsOf).FirstOrDefault();

    private static readonly string[] Bench = ["A1:A1-053", "A1:A1-002", "A1:A1-094", "A1:A1-033", "A1:A1-003", "A1:A1-001"];
    private static readonly string[] Piles = ["A1:A1-001", "C1:C1-001", "A1:A1-002", "A1:A1-053", "A1:A1-033", "P-A:P-A-001", "P-A:P-A-007", "A2:A2-147", "A1:A1-094", "A1:A1-053", "A1:A1-219"];
    private static readonly string[] Hands = ["A1:A1-001", "P-A:P-A-001", "A1:A1-053", "A1:A1-002", "A1:A1-003", "A1:A1-035", "C1:C1-001", "B2a:B2a-086", "P-A:P-A-007", "A1:A1-219"];

    // ------------------------------------------------------------------ reading a match the way the client does

    /// <summary>Watches one match: which moves of the card are made, every question as both languages show it, and what the Battle Log says about each event.</summary>
    private sealed class Watch(RulesEngine engine, EventBus events, CardDefinition card, CardCoverage coverage)
    {
        private readonly BattlefieldProjector _english = new(Db, RulesV4.Value, En), _spanish = new(Db, RulesV4.Value, Es);
        private readonly MotionWatch[] _tables = [new("A", Db, RulesV4.Value), new("B", Db, RulesV4.Value)];
        private string _lastContext = "", _source = "";
        private int _seen;
        private readonly HashSet<string> _passive = [.. (card.InPlayPokemon?.Abilities ?? []).Where(a => IsPassive(a) || a.Trigger != null || a.Usage == null).Select(a => "ability:" + a.Id)];

        public bool InPlay => engine.State.Players.Values.Any(p => p.AllBoardPokemon().Any(c => c.DefinitionKey == card.Key));

        public string? SourceOf(PlayerAction action)
        {
            var player = engine.State.Player(action.PlayerId);
            string? InHand(string id) => player.Hand.FirstOrDefault(c => c.InstanceId == id)?.DefinitionKey;
            return action switch
            {
                AttackAction attack => attack.FromCardKey ?? player.Active?.DefinitionKey,
                UseAbilityAction ability => player.AllBoardPokemon().FirstOrDefault(c => c.InstanceId == ability.SourceInstanceId)?.DefinitionKey
                    ?? (engine.State.StadiumInPlay is { } stadium && stadium.InstanceId == ability.SourceInstanceId ? stadium.DefinitionKey : null),
                PlayTrainerAction play => InHand(play.HandCardInstanceId),
                EvolvePokemonAction evolve => InHand(evolve.HandCardInstanceId),
                PlayBasicPokemonAction basic => InHand(basic.InstanceId),
                _ => null,
            };
        }

        /// <summary>The move of the watched card this action makes, or null.</summary>
        public string? MoveOf(PlayerAction action) => SourceOf(action) != card.Key ? null : action switch
        {
            AttackAction attack => "attack:" + attack.AttackId,
            UseAbilityAction ability => "ability:" + ability.AbilityId,
            PlayTrainerAction => "play",
            _ => null,
        };

        /// <summary>What brings the watched card into use soonest: a move not made yet, then playing it, its line and its Energy.</summary>
        public PlayerAction? Prefer(IReadOnlyList<PlayerAction> legal, HashSet<string> family)
        {
            var fresh = legal.Where(x => MoveOf(x) is { } move && !coverage.Used.Contains(move)).ToList();
            if (fresh.FirstOrDefault(x => x is not AttackAction) is { } use) return use;
            if (legal.FirstOrDefault(x => x is EvolvePokemonAction or PlayBasicPokemonAction && SourceOf(x) is { } key && family.Contains(key)) is { } play) return play;
            if (legal.OfType<PlayTrainerAction>().FirstOrDefault(x => SourceOf(x) == card.Key) is { } trainer) return trainer;
            string? Def(string id) => engine.State.Player(legal[0].PlayerId).AllBoardPokemon().FirstOrDefault(c => c.InstanceId == id)?.DefinitionKey;
            var attach = legal.OfType<AttachEnergyAction>().ToList();
            if ((attach.FirstOrDefault(x => Def(x.TargetInstanceId) == card.Key) ?? attach.FirstOrDefault(x => Def(x.TargetInstanceId) is { } key && family.Contains(key))) is { } energy) return energy;
            if (engine.State.Player(legal[0].PlayerId).Active?.DefinitionKey != card.Key && legal.OfType<RetreatAction>().FirstOrDefault(x => Def(x.BenchInstanceId) == card.Key) is { } retreat) return retreat;
            return fresh.FirstOrDefault();
        }

        public void Acting(PlayerAction action)
        {
            if (action is SubmitChoiceAction) return;
            _source = SourceOf(action) ?? "";
            if (MoveOf(action) is { } move) coverage.Used.Add(move);
        }

        /// <summary>Reads the table before a decision: a card in play has its passive Abilities working, and a new question is read once.</summary>
        public void Look()
        {
            Animate();
            foreach (var pokemon in engine.State.Players.Values.SelectMany(p => p.AllBoardPokemon()))
                if (pokemon.DefinitionKey == card.Key) { coverage.Used.UnionWith(_passive); coverage.Used.Add("in play"); }
            if (engine.State.PendingChoice is not { } pending || pending.ContextId == _lastContext) return;
            _lastContext = pending.ContextId;
            coverage.Decisions++;
            var question = Read(pending);
            coverage.Seen.Add(question);
            if ((_source == card.Key || Reacted()) && question.Asks != "prompt.new-active") coverage.Asked.Add(question);
        }

        /// <summary>Whether the watched card, or a Pokémon holding it as a Tool, has just reacted to something: then the question is its own.</summary>
        private bool Reacted()
        {
            var recent = events.GetLogSince(_seen); _seen = events.Count;
            return recent.Select(e => e.Data).OfType<ReactionTriggered>().Any(r => engine.State.Players.Values.SelectMany(p => p.AllBoardPokemon())
                .Any(c => c.InstanceId == r.InstanceId && (c.DefinitionKey == card.Key || c.AttachedTools.Any(t => t.DefinitionKey == card.Key))));
        }

        private AskedQuestion Read(PendingChoice pending)
        {
            var view = engine.ViewFor(pending.PlayerId);
            var choice = _english.ProjectChoice(view)!; var spanish = _spanish.ProjectChoice(view)!;
            var model = _english.Project(new SeatUpdate(view, [], 0, null) { SessionId = new(1), Revision = 1 });
            string asks = pending.PromptMessage is { } message && message.Key != ChoicePrompt.TextKey ? message.Key : pending.Prompt ?? "";
            var read = QuestionReader.Read(choice, spanish, model, asks, From(pending), pending.PromptMessage);
            foreach (var gap in read.Gaps) coverage.Add(gap with { Detail = gap.Detail + " (" + card.Key + ")" });
            return read.Question;
        }

        /// <summary>Which piles the things on offer are in.</summary>
        private SortedSet<string> From(PendingChoice pending)
        {
            var places = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string id in pending.Candidates.Count > 0 ? pending.Candidates.Select(c => c.Id) : pending.Options)
            {
                if (CandidateIds.TryEnergyAssign(id, out _, out _)) places.Add("Energy for Pokémon in play");
                else if (CandidateIds.TryDiscardEnergy(id, out _, out _)) places.Add("Energy discard pile");
                else if (CandidateIds.TryAttachedEnergy(id, out _, out _)) places.Add("attached Energy");
                else if (CandidateIds.TryTool(id, out _)) places.Add("attached Tools");
                else if (Place(CandidateIds.ToRaw(id)) is { } place) places.Add(place);
            }
            return places;
        }

        private string? Place(string id)
        {
            foreach (var player in engine.State.Players.Values)
            {
                if (player.AllBoardPokemon().Any(c => c.InstanceId == id)) return "Pokémon in play";
                if (player.Hand.Any(c => c.InstanceId == id)) return "hand";
                if (player.Deck.Any(c => c.InstanceId == id)) return "deck";
                if (player.Discard.Any(c => c.InstanceId == id)) return "discard pile";
            }
            return engine.State.StadiumInPlay?.InstanceId == id ? "Stadium" : null;
        }

        /// <summary>Publishes the board to both players and judges the motion that brings each table to it.</summary>
        public void Animate()
        {
            foreach (var table in _tables)
            {
                foreach (var (rule, detail) in table.Publish(engine, events)) coverage.Motion.TryAdd(rule, detail);
                if (table.Plan is not { } plan) continue;
                coverage.Plans++; coverage.Moved.UnionWith(plan.Steps.Select(s => s.Kind));
            }
        }

        /// <summary>Offers both players' events to the Battle Log and notes what it leaves out.</summary>
        public void Finish()
        {
            Animate(); // the board the match ended on
            foreach (string viewer in new[] { "A", "B" })
                foreach (var (type, gap) in EventReader.Read(engine.ViewFor(viewer), events.GetLogFor(viewer)).ToList())
                {
                    coverage.Events.Add(type);
                    if (gap != null) coverage.Add(gap with { Detail = card.Key });
                }
        }
    }
}

/// <summary>Reads one question the way the client draws it, and says what is wrong with it.</summary>
internal static class QuestionReader
{
    public static (AskedQuestion Question, ImmutableArray<GameplayGap> Gaps) Read(ChoicePresentation choice, ChoicePresentation spanish, BattlefieldPresentation model,
        string asks, IReadOnlyCollection<string> places, ChoicePrompt? prompt)
    {
        var gaps = ImmutableArray.CreateBuilder<GameplayGap>();
        string from = string.Join(" and ", places), kind = Kind(choice.Kind), english = choice.Prompt ?? "", spanishText = spanish.Prompt ?? "";
        void Gap(string rule, string what, string detail) => gaps.Add(new(rule, what, detail));
        // One gap for each pile the answers come from: which piles come together depends on the match.
        void Each(string rule, string detail) { foreach (string what in places.Count == 0 ? [kind] : places.Select(p => kind + " from " + p)) Gap(rule, what, detail); }
        if (string.IsNullOrWhiteSpace(english)) Each(GameplayCoverage.NoQuestion, asks);
        else if (Untranslated(english, spanishText)) Gap(GameplayCoverage.EnglishQuestion, asks, english);
        // The rules themselves ask for a new Active Pokémon; every other question comes from a card, and says which.
        if (asks != "prompt.new-active" && string.IsNullOrWhiteSpace(choice.Source)) Gap(GameplayCoverage.NoSource, asks, english);
        if (CountProblem(prompt, choice) is { } wrong) Gap(GameplayCoverage.WrongCount, asks, wrong);
        if (ShownCountProblem(choice) is { } shown) Gap(GameplayCoverage.WrongCount, "count shown with " + kind, shown);
        if (!ChoiceDraft.IsSupported(choice))
        {
            Each(GameplayCoverage.NotDrawn, english);
            return (new(choice.Kind, asks, from, null, false, false, english, spanishText), gaps.ToImmutable());
        }
        var draft = new ChoiceDraft(choice, null);
        var layout = ChoiceDraft.Classify(model, choice);
        // The list tray draws cards when ChoiceDraft.ListsCards says so; everything else in it is a row of text.
        bool list = layout == ChoiceLayout.List, cards = draft.Entries.Any(e => e.Card != null), asText = list && !draft.ListsCards;
        // An Energy on a Pokémon stands for that Pokémon too: it is picked by tapping the Pokémon, never from a row that names it.
        if (asText && (cards || places.Any(p => p is "attached Energy" || p.Contains("Pokémon in play", StringComparison.Ordinal)))) Each(GameplayCoverage.CardsAsText, Labels(draft));
        if (list && !asText && draft.Entries.Any(e => e.Card == null)) Each(GameplayCoverage.NotDrawn, "left out of the cards: " + Labels(draft));
        // Two copies of one card in a pile are the same answer; two different answers must not read the same.
        bool apart = !asText || !draft.Entries.GroupBy(e => e.Label, StringComparer.Ordinal)
            .Any(g => g.Select(e => e.Card is { } c ? c.DefinitionKey : e.Id).Distinct(StringComparer.Ordinal).Count() > 1);
        // Drawn as cards, two answers look the same when the card and its caption are the same; only copies in one pile may (a Tool on two Pokémon is two answers).
        if (list && !asText && draft.Entries.Where(e => e.Card != null).GroupBy(e => (e.Card!.DefinitionKey, e.Place)).Any(g => g.Select(e => Pile(e.Id)).Distinct(StringComparer.Ordinal).Count() > 1)) apart = false;
        if (!apart) Each(GameplayCoverage.SameAnswers, Labels(draft));
        if (asText && draft.Entries.Any(e => e.Label.Length == 0 || e.Label == e.Id || System.Text.RegularExpressions.Regex.IsMatch(e.Label, @"\b(ci|t)-\d+"))) Each(GameplayCoverage.RawAnswer, Labels(draft));
        if (choice.Kind == ChoiceKindView.Mode)
            foreach (var (option, translated) in choice.Options.Zip(spanish.Options))
                if (Untranslated(option.Label, translated.Label)) Gap(GameplayCoverage.EnglishAnswer, option.Label, option.Label);
        return (new(choice.Kind, asks, from, layout, asText, apart, english, spanishText), gaps.ToImmutable());
    }

    /// <summary>What an answer is given on, when that makes it another answer than its twin: the Pokémon a Tool is attached to.</summary>
    private static string Pile(string id) => CandidateIds.TryTool(id, out string host) ? host : "";
    /// <summary>The Spanish is the English again, or nothing at all.</summary>
    private static bool Untranslated(string english, string? spanish) => string.IsNullOrWhiteSpace(spanish) || english == spanish;
    private static string Labels(ChoiceDraft draft) => string.Join(" / ", draft.Entries.Take(8).Select(e => e.Label));
    public static string Kind(ChoiceKindView kind) => kind switch { ChoiceKindView.EnergyType => "Energy type", ChoiceKindView.Distribute => "divide", _ => kind.ToString().ToLowerInvariant() };

    /// <summary>The number a question states against how many the answer takes; null when they agree. Fewer on offer than the question asks for is not an error in the question.</summary>
    public static string? CountProblem(ChoicePrompt? prompt, ChoicePresentation choice)
    {
        int? Number(string name) => prompt?.Args?.FirstOrDefault(a => a.Name == name && a.Kind == PromptArg.NumberKind) is { } arg ? int.Parse(arg.Value, CultureInfo.InvariantCulture) : null;
        bool agrees = prompt?.Key switch
        {
            "prompt.choose.exactly" or "prompt.hand" or "prompt.top-cards" or "prompt.search" => Number("count") is not { } count || (count >= choice.MaxCount && count > 0),
            "prompt.choose.range" => Number("max") is not { } max || Number("min") is not { } min || (max >= choice.MaxCount && min >= choice.MinCount && max > 0),
            _ => true,
        };
        return agrees ? null : $"\"{choice.Prompt}\" takes {choice.MinCount} to {choice.MaxCount}";
    }

    /// <summary>
    /// The client writes "Choose 0 to 2" and draws its slots and its "Select none" from the choice's own bounds. An exact division takes its whole total and an ordering every card,
    /// so other bounds tell the player something the engine then refuses. Null when they agree.
    /// </summary>
    public static string? ShownCountProblem(ChoicePresentation choice)
    {
        int? takes = choice.Kind switch
        {
            ChoiceKindView.Distribute when choice.Allocation is { Exact: true } allocation => allocation.Total,
            ChoiceKindView.Order => choice.Options.Length,
            _ => null,
        };
        return takes is not { } all || (choice.MinCount == all && choice.MaxCount == all) ? null : $"\"{choice.Prompt}\" says {choice.MinCount} to {choice.MaxCount} and takes exactly {all}";
    }
}

/// <summary>Asks the Battle Log about events.</summary>
internal static class EventReader
{
    /// <summary>
    /// The type of each event the viewer was sent, with a gap when the log has no line for it and it is not on <see cref="MatchHistory.Silent"/>, and one when it
    /// told the viewer of cards that the client is not given to show.
    /// </summary>
    public static IEnumerable<(string Type, GameplayGap? Gap)> Read(GameView view, IReadOnlyList<GameEvent> events)
    {
        var history = new MatchHistory(GameplayCoverage.Db, CultureInfo.GetCultureInfo("en"));
        history.Add(new SeatUpdate(view, events, events.Count, null) { SessionId = new(1), Revision = 1 });
        var shown = history.Snapshot();
        var lines = shown.PresentedEvents.Select(p => p.EventSequence).ToHashSet();
        var reveals = shown.Reveals.Select(r => r.EventSequence).ToHashSet();
        var told = new HashSet<(string, bool, bool)>();
        // The cards the viewer has just picked from: shown there, so an effect that then says which they were need not show them again.
        HashSet<string> offered = [];
        foreach (var evt in events)
        {
            if (evt.Data is ChoicePending { Options: IEnumerable<string> options } choice && choice.PlayerId == view.ViewerId) offered = [.. options];
            bool line = lines.Contains(evt.Seq) || MatchHistory.Silent.ContainsKey(evt.Type), hidden = evt.Data == null;
            var cards = CardsTold(evt);
            bool seen = cards.Length == 0 || reveals.Contains(evt.Seq) || offered.SetEquals(cards);
            if (cards.Length > 0) offered = [];
            string what = evt.Type + (hidden ? ", as the other player sees it" : "");
            if (!told.Add((what, line, seen))) continue;
            if (line && seen) yield return (evt.Type, null);
            if (!line) yield return (evt.Type, new(GameplayCoverage.NoLine, what, "a sample event"));
            if (!seen) yield return (evt.Type, new(GameplayCoverage.CardsNotShown, what, string.Join(", ", cards)));
        }
    }

    /// <summary>The cards an event tells this viewer were looked at or revealed. Read from what was sent, so a hidden event tells of none.</summary>
    private static ImmutableArray<string> CardsTold(GameEvent evt) =>
        evt.Type is nameof(HandRevealed) or nameof(CardsRevealed) or nameof(DeckRevealed) or nameof(DeckLooked)
            && evt.Payload.GetValueOrDefault("cards") is IEnumerable<IReadOnlyDictionary<string, string>> cards ? [.. cards.Select(c => c["instanceId"])] : [];

    public static IReadOnlyList<Type> Types => [.. typeof(GameEventData).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(GameEventData)) && !t.IsAbstract).OrderBy(t => t.Name, StringComparer.Ordinal)];

    /// <summary>
    /// One made-up event of every type the engine has, as player A sees it and, when it hides something, as B does. Rare events (a Confused attack that fails) need no match
    /// to happen in, so the list of types without a line does not depend on how the matches go.
    /// </summary>
    public static IReadOnlyList<GameplayGap> ReadEveryType()
    {
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json"));
        var engine = new RulesEngine(rules, GameplayCoverage.Db, new EventBus(), new Rng(1)) { AllowScenarios = true };
        List<DeckListEntry> deck = [new("A1:A1-001", 20)];
        engine.StartGameState("events", [new("A", ["grass"], deck), new("B", ["grass"], deck)], 1, DeckRules.Scenario);
        var gaps = new List<GameplayGap>();
        foreach (var type in Types)
        {
            var bus = new EventBus();
            bus.Emit(Sample(type));
            foreach (string viewer in new[] { "A", "B" })
                gaps.AddRange(Read(engine.ViewFor(viewer), bus.GetLogFor(viewer)).Select(r => r.Gap).OfType<GameplayGap>());
        }
        return [.. gaps.DistinctBy(g => g.Name)];
    }

    internal static GameEventData Sample(Type type)
    {
        var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        return (GameEventData)constructor.Invoke([.. constructor.GetParameters().Select(p => Value(p.Name!, p.ParameterType))]);
    }

    private static object? Value(string name, Type type)
    {
        var plain = Nullable.GetUnderlyingType(type) ?? type;
        if (name == "Audience") return plain == typeof(string) ? "A" : new[] { "A" };
        if (name == "Redact") return new List<string> { "instanceId", "activeInstanceId", "cards", "found", "options", "candidates", "selected" };
        if (plain == typeof(string))
            return name.EndsWith("PlayerId", StringComparison.Ordinal) || name is "ViewerId" or "WinnerId" or "FirstPlayer" ? "A"
                : name.EndsWith("DefinitionKey", StringComparison.Ordinal) || name == "FromCardKey" ? "A1:A1-001"
                : name.Contains("Energy", StringComparison.Ordinal) || name is "From" or "To" or "Discarded" ? "grass"
                : name == "Status" ? "asleep" : name == "AttackId" ? "vine-whip" : "c-1";
        if (plain == typeof(int)) return 1;
        if (plain == typeof(bool)) return true;
        if (plain.IsEnum) return Enum.GetValues(plain).GetValue(0);
        if (plain.IsAssignableFrom(typeof(List<string>)) && plain != typeof(object)) return new List<string> { "c-1" };
        if (plain == typeof(IReadOnlyList<bool>)) return new List<bool> { true };
        if (name == "Cards") return new List<Dictionary<string, string>> { new() { ["instanceId"] = "c-1", ["definitionKey"] = "A1:A1-001" } };
        return null; // the other open-ended payloads (results, selections)
    }
}

/// <summary>The words in the released card files.</summary>
/// <param name="Strings">Every string in a card's data, by card key, with the property it is under.</param>
/// <param name="Filters">The filters it puts on Pokémon, by card key.</param>
/// <param name="Named">Every Pokémon a card's data names.</param>
/// <param name="Prompts">The questions card data writes out (`selection.prompt`).</param>
/// <param name="Labels">The answers card data writes out (a Choose option's `label`).</param>
internal sealed record CardTexts(IReadOnlyDictionary<string, List<(string Property, string Text)>> Strings, IReadOnlyDictionary<string, List<CardTexts.PokemonFilter>> Filters, IReadOnlySet<string> Named, IReadOnlyList<CardTexts.Written> Prompts, IReadOnlyList<CardTexts.Written> Labels)
{
    /// <summary>One filter a card's data puts on Pokémon, of the checks a printed card can answer.</summary>
    public sealed record PokemonFilter(ImmutableArray<(string Check, string[] Values)> Checks)
    {
        public bool Fits(CardDefinition card) => card.Pokemon is { } pokemon && Checks.All(c => c.Check switch
        {
            "type" => pokemon.Types.Any(c.Values.Contains),
            "stage" => c.Values.Contains(pokemon.Stage.ToString().ToLowerInvariant()),
            "name" => c.Values.Contains(card.Name),
            "hpAtMost" => int.TryParse(c.Values[0], out int most) && pokemon.Hp <= most,
            "tag" => pokemon.Tags?.Any(c.Values.Contains) == true,
            "evolutionInHand" => GameplayCoverage.LastStageOf(card) != null,
            _ => true,
        });
    }

    private static string[] Values(JsonElement value) => value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(v => v.ToString())] : value.ToString().Split('|');

    private static PokemonFilter? FilterOf(JsonElement element, string property)
    {
        var checks = new List<(string, string[])>();
        void Add(string? check, JsonElement value) { if (check is "type" or "stage" or "name" or "hpAtMost" or "tag" or "evolutionInHand") checks.Add((check, Values(value))); }
        if (property is "filters" or "condition" && element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
                if (item.TryGetProperty("check", out var check) && item.TryGetProperty("value", out var value)) Add(check.GetString(), value);
        if (property == "filter" && element.ValueKind == JsonValueKind.Object)
            foreach (var member in element.EnumerateObject()) Add(member.Name, member.Value);
        return checks.Count == 0 ? null : new([.. checks]);
    }

    public sealed record Written(string Card, string English, string? Spanish);

    public static CardTexts Load(string directory)
    {
        var strings = new Dictionary<string, List<(string, string)>>(StringComparer.Ordinal);
        var filters = new Dictionary<string, List<PokemonFilter>>(StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal);
        List<Written> prompts = [], labels = [];
        foreach (string file in Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string[] parts = Path.GetRelativePath(directory, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Any(p => p is CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            if (!document.RootElement.TryGetProperty("cards", out var cards)) continue;
            foreach (var card in cards.EnumerateArray())
            {
                string key = document.RootElement.GetProperty("setId").GetString() + ":" + card.GetProperty("id").GetString();
                var found = strings[key] = [];
                var fits = filters[key] = [];
                Walk(card, "");
                void Walk(JsonElement element, string property)
                {
                    switch (element.ValueKind)
                    {
                        case JsonValueKind.String: found.Add((property, element.GetString()!)); break;
                        case JsonValueKind.Array: foreach (var item in element.EnumerateArray()) Walk(item, property); break;
                        case JsonValueKind.Object: foreach (var member in element.EnumerateObject()) Walk(member.Value, member.Name); break;
                    }
                    if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("check", out var check) && check.GetString() is "name" or "pokemonInPlay" && element.TryGetProperty("value", out var names))
                        named.UnionWith(Values(names));
                    if (FilterOf(element, property) is { } filter) fits.Add(filter);
                    if (property is not ("prompt" or "label") || element.ValueKind is not (JsonValueKind.String or JsonValueKind.Object)) return;
                    string? In(string language) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(language, out var text) && text.GetString() is { } words && !string.IsNullOrWhiteSpace(words) ? words : null;
                    var written = new Written(key, element.ValueKind == JsonValueKind.String ? element.GetString()! : In("en") ?? "", In("es"));
                    (property == "prompt" ? prompts : labels).Add(written);
                }
            }
        }
        return new(strings, filters, named, prompts, labels);
    }
}
