using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// Hidden information, tested as a property rather than case by case: what a player may see must not depend on what they may not.
/// At every decision of seeded real games, the game is cloned into a TWIN that differs from it only in cards nobody but their owner may know (the order and identity of a hand and
/// a deck - the same cards, in different places). Whatever the observer is allowed to see must then be identical in both:
///   - their view of the table, and the legal actions they are offered,
///   - the events (projected for them) and the resulting view, when the same action is played in both.
/// A difference is a leak - unless it is one the rules intend: the card moved into the open (a discard, a revealed hand, a copied attack). Those are listed in <see cref="Intended"/>,
/// each with the reason, so a new difference has to be looked at before it is allowed.
/// </summary>
public static class NonInterferenceTests
{
    /// <summary>Event types that may differ between twins, because the rules show the card that moved. Anything else that differs is a leak.</summary>
    private static readonly Dictionary<string, string> Intended = new()
    {
        ["event seen by the actor: HandRevealed"] = "the point of Hand Scope / Psy Report: the acting player is shown the opponent's hand",
        ["Absol public hand reveal"] = "B1-150 Ominous Claw on heads explicitly reveals the opponent's hand, then discards a Supporter. Only this exact attack with a CardsRevealed event for the opposing hand in BOTH twins permits the revealed cards and resulting choice to differ; CardsRevealed from other actions is still checked",
        ["Silver public hand reveal"] = "A4-158 / A4B-336 / A4B-337 Silver: 'Your opponent reveals their hand. Choose a Supporter card you find there and shuffle it into your opponent's deck.' The card's own text reveals the hand (RevealHand, public), so the revealed cards, and the Supporters then offered, depend on that hand by design. Only a Silver played from the hand, with a CardsRevealed event for the opposing hand in BOTH twins, permits the revealed cards and resulting choice to differ; CardsRevealed from anything else is still checked",
        ["event seen by the actor: DeckRevealed"] = "the point of Looker: both players are shown which Supporters are in the opponent's deck",
        ["event seen by the actor: TargetsSelected"] = "Alolan Meowth's Meddle: the random Tool card taken from the opponent's hand is discarded face up, so which card it was (or that there was none) is shown to the actor. The view after the action is not excused separately: an explained event skips that check, so the discard pile shown is covered by this entry too. NOTE: keyed by event type, so this also hides a leak through any other TargetsSelected event - the 150-game sweep is where to look for one",
        ["event seen by the actor: CardsShuffledIntoDeck"] = "Prank Spinner (and Krookodile, Amoonguss): a card chosen at random from the opponent's hand is REVEALED to the other player as it is shuffled into its owner's deck - which card it was is shown to the actor by the card's own text",
        ["event seen by the actor: DeckLooked"] = "Morty: the acting player looks at the top cards of the OPPONENT's deck (and puts them back in an order of their choosing), so which cards they are is shown to the actor by the card's own text. The opponent is told only that their deck was looked at (EventRedaction drops the cards), which is checked in the opponent's own comparison. The view after the action is not excused separately: an explained event skips that check",
        ["event seen by the actor: SupporterCopied"] = "Penny: the Supporter chosen at random from the opponent's deck is shown to both players, because its effect is then used (the card's own text); which card it was is therefore public. The view after the action is not excused separately: an explained event skips that check",
        ["event seen by the opponent: PokemonPlayed"] = "a Pokemon an effect puts onto the Bench from a hidden zone (a random Basic from the deck) enters the open: which card it was is public from then on",
    };

    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private static string Show(object? o) => o == null ? "null" : JsonSerializer.Serialize(o, o.GetType(), Json);

    private static RulesEngine Clone(RulesEngine source, out EventBus bus)
    {
        bus = new EventBus();
        return source.Fork(bus);
    }

    /// <summary>The same cards in other places: `owner`'s hidden cards (the deck, and the hand too when `hand`) are dealt out again in a different order.</summary>
    private static void Rehide(RulesEngine twin, string owner, bool hand, int salt, HashSet<string>? shown = null)
    {
        var p = twin.State.Player(owner);
        var cards = (hand ? p.Hand : new List<CardInstance>()).Concat(p.Deck).Where(c => shown == null || !shown.Contains(c.InstanceId)).ToList();
        if (cards.Count < 2) return;
        var keys = new Rng(salt).Shuffle(cards.Select(c => c.DefinitionKey).ToList());
        if (keys.SequenceEqual(cards.Select(c => c.DefinitionKey))) keys = keys.Skip(1).Concat(keys.Take(1)).ToList(); // always a different arrangement when there is one
        for (int i = 0; i < cards.Count; i++) cards[i].DefinitionKey = keys[i];
        twin.RebaselineInvariants();
    }

    /// <summary>
    /// The opponent's hand cards the ACTOR was legitimately shown: while the actor's open choice is made ENTIRELY of cards in the opponent's hand, and a HandRevealed to this actor has fired since the
    /// turn began ("Look at your opponent's hand and put any number of Basic Pokemon you find there onto their Bench", Team Rocket's Boss), or a public CardsRevealed explicitly named every offered card
    /// (Absol, Silver), those cards are public to the actor and are left where they are
    /// when the opponent's hand is dealt out again. Nothing else is exempt: a choice that offers any other card is still compared in full.
    /// </summary>
    private static HashSet<string> ShownByReveal(RulesEngine engine, EventBus bus, string actor, string foe)
    {
        var none = new HashSet<string>();
        var pc = engine.State.PendingChoice;
        if (pc == null || pc.PlayerId != actor || pc.Candidates.Count == 0) return none;
        var hand = engine.State.Player(foe).Hand.Select(c => c.InstanceId).ToHashSet();
        var offered = new HashSet<string>();
        foreach (var c in pc.Candidates)
        {
            if (!PocketEngine.Targeting.CandidateIds.TryCard(c.Id, out var id) || !hand.Contains(id)) return none;
            offered.Add(id);
        }
        var log = bus.GetLog().ToList();
        int turn = Math.Max(0, log.FindLastIndex(e => e.Type == "TurnStarted"));
        bool privateReveal = log.Skip(turn).Any(e => e.Type == "HandRevealed" && (string?)e.Payload["playerId"] == foe && (string?)e.Payload["viewerId"] == actor);
        bool publicReveal = log.Skip(turn).Any(e => e.Data is CardsRevealed r && r.PlayerId == foe
            && r.Cards is IEnumerable<Dictionary<string, string>> cards && offered.IsSubsetOf(cards.Select(c => c["instanceId"])));
        return privateReveal || publicReveal ? offered : none;
    }

    private static bool IsAbsolReveal(PlayerAction action, string? attackerKey, IEnumerable<GameEvent> events, string handOwner) =>
        attackerKey == "B1:B1-150" && action is AttackAction { AttackId: "ominous-claw" }
        && events.Any(e => e.Data is CardsRevealed r && r.PlayerId == handOwner);

    /// <summary>Every printing of Silver (key = set:id): the Supporter whose text is "Your opponent reveals their hand", then one Supporter found there is shuffled into their deck.</summary>
    private static readonly HashSet<string> SilverKeys = new() { "A4:A4-158", "A4B:A4B-336", "A4B:A4B-337" };

    /// <summary>Silver's reveal: a Trainer played from the hand (`playedKey` is its definition key) that is one of <see cref="SilverKeys"/>, with a CardsRevealed event for the hand's owner.</summary>
    private static bool IsSilverReveal(PlayerAction action, string? playedKey, IEnumerable<GameEvent> events, string handOwner) =>
        action is PlayTrainerAction && playedKey != null && SilverKeys.Contains(playedKey)
        && events.Any(e => e.Data is CardsRevealed r && r.PlayerId == handOwner);

    /// <summary>
    /// Morty ("look at the top cards of your opponent's deck and put them back in any order"): while the actor's open `order` choice offers ONLY cards from the opponent's deck, the actor is looking at
    /// those cards - that is the card's own text - so they are left where they are when the opponent's deck is dealt out again. The opponent's side is still compared in full (the choice is `chooserOnly`).
    /// </summary>
    private static HashSet<string> OpponentDeckLookedAt(GameState state, string actor, string foe)
    {
        var none = new HashSet<string>();
        var pc = state.PendingChoice;
        if (pc == null || pc.PlayerId != actor || pc.Kind != "order" || pc.Options.Count == 0) return none;
        var deck = state.Player(foe).Deck.Select(c => c.InstanceId).ToHashSet();
        return pc.Options.All(deck.Contains) ? pc.Options.ToHashSet() : none;
    }

    /// <summary>Cards whose effects look at, move or copy a hidden zone: the ones a leak would come from.</summary>
    private static readonly string[] HiddenZoneEffects =
        { "RevealHand", "RevealDeck", "LookAtDeck", "ShuffleHandIntoDeck", "ShuffleDeck", "CopyAttack", "CopySupporter", "Search", "SearchRandom", "ShuffleIntoDeck", "ArrangeDeckTop", "PutOnBench", "EvolveFromDeck", "Discard", "ReturnPokemon", "Draw" };

    /// <summary>Keys of the cards whose files name one of <see cref="HiddenZoneEffects"/> (read from the files: effect values hold raw JSON).</summary>
    private static readonly Lazy<HashSet<string>> HiddenKeys = new(() =>
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(World.RepoRoot(), "data", "cards"), "*.json", SearchOption.AllDirectories))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("setId", out var set) || !doc.RootElement.TryGetProperty("cards", out var cards)) continue;
            foreach (var card in cards.EnumerateArray())
            {
                var text = card.GetRawText();
                if (HiddenZoneEffects.Any(t => text.Contains($"\"type\": \"{t}\"") || text.Contains($"\"type\":\"{t}\""))) keys.Add($"{set.GetString()}:{card.GetProperty("id").GetString()}");
            }
        }
        return keys;
    });
    /// <summary>A 20-card deck from every card there is, with a good share of cards that touch a hidden zone and at least six Basics.</summary>
    internal static (List<DeckListEntry> Cards, List<string> Energy) RandomDeck(Rng rng, CardDatabase db)
    {
        var pool = db.All().Where(d => d.SetId != "t").OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        var hot = HiddenKeys.Value;
        var touching = pool.Where(d => hot.Contains(d.Key)).ToList();
        var basics = pool.Where(d => d.Pokemon?.Stage == PokemonStage.Basic).ToList();
        var chosen = new List<CardDefinition>();
        void TryAdd(CardDefinition c) { if (chosen.Count < 20 && chosen.Count(x => x.Name == c.Name) < 2) chosen.Add(c); }
        while (chosen.Count < 7) TryAdd(touching[rng.IntRange(touching.Count)]);
        while (chosen.Count(c => c.Pokemon?.Stage == PokemonStage.Basic) < 6) TryAdd(basics[rng.IntRange(basics.Count)]);
        while (chosen.Count < 20) TryAdd(pool[rng.IntRange(pool.Count)]);
        var energy = chosen.Where(c => c.Pokemon != null).SelectMany(c => c.Pokemon!.Types).Where(t => t != "colorless").GroupBy(t => t).OrderByDescending(g => g.Count()).Take(2).Select(g => g.Key).ToList();
        if (energy.Count == 0) energy.Add("fire");
        return (chosen.GroupBy(c => c.Key).Select(g => new DeckListEntry(g.Key, g.Count())).ToList(), energy);
    }

    private static string Other(string id) => id == "A" ? "B" : "A";

    private static List<string> Legal(RulesEngine e, string who) => e.GenerateLegalActions(e.State, who).Select(a => a.GetType().Name + Show(a)).ToList();

    private static List<string> Lines(IEnumerable<GameEvent> events) => events.Select(e => e.Type + " " + JsonSerializer.Serialize(e.Payload)).ToList();

    /// <summary>
    /// Renames the card ids in a set of lines by order of first appearance. A card's id says nothing about what it is or where it sat (ids are dealt out in a random order, see Setup),
    /// but the two twins hold different cards at the same ids, so a card the rules pick out of a hidden zone carries a different id in each. That is no leak; who it points at, and who else it points at, still shows.
    /// </summary>
    private static List<string> Canon(List<string> lines)
    {
        var names = new Dictionary<string, string>();
        // What a looker keeps of the top cards they saw (to hand, to the bottom) is public: the hand grows, as the card's own text says. Their cards stay hidden, and that is checked.
        lines = lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, "\"toHand\":\\d+,\"toBottom\":\\d+", "")).ToList();
        return lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"ci-\d+", m => names.TryGetValue(m.Value, out var n) ? n : names[m.Value] = $"card#{names.Count}")).ToList();
    }
    private static string CanonShow(object o) => string.Join("\n", Canon(new() { Show(o) }));
    /// <summary>The view with hand and deck sizes left out: after a deck look (Mythical Slab: a Psychic Pokemon goes to the hand, anything else to the bottom) the sizes are public and say what the looker saw, as the card's text intends.</summary>
    /// <summary>The view with every discard pile emptied. A discard is public, so when an action discards cards from a hidden zone (Persian's random card from the opponent's hand, Mega Tyranitar's top two cards) the discard piles
    /// legitimately differ between twins; everything ELSE must still match.</summary>
    private static string CanonShowNoDiscards(object o)
    {
        static void Strip(System.Text.Json.Nodes.JsonNode? n)
        {
            if (n is System.Text.Json.Nodes.JsonObject obj) { obj.Remove("Discard"); foreach (var kv in obj.ToList()) Strip(kv.Value); }
            else if (n is System.Text.Json.Nodes.JsonArray arr) foreach (var x in arr) Strip(x);
        }
        var node = System.Text.Json.Nodes.JsonNode.Parse(Show(o)); Strip(node);
        return string.Join("\n", Canon(new() { node!.ToJsonString() }));
    }
    private static string CanonShowNoSizes(object o) => System.Text.RegularExpressions.Regex.Replace(CanonShow(o), "\"(HandCount|DeckCount)\":\\d+", "");

    private sealed record Finding(string What, string Detail);

    /// <summary>One seeded game, every decision checked; returns what differed.</summary>
    private static (List<Finding> Findings, int Checked) Play(long seed, int maxSteps, int stride, bool randomDecks)
    {
        var db = TestData.All;
        var rng = new Rng(seed);
        PlayerSetup SetupOf(string id, int n)
        {
            if (randomDecks) { var (cards, energy) = RandomDeck(new Rng(seed * 101 + n), db); return new(id, energy, cards); }
            var deck = Decks.Value[(int)((seed * (n == 0 ? 1 : 5) + n) % Decks.Value.Count)];
            return new(id, deck.EnergyTypes, deck.Resolve(db));
        }
        var bus = new EventBus();
        var engine = new RulesEngine(World.LoadRuleset(), db, bus, rng) { VerifyInvariants = true, AllowScenarios = true };
        engine.StartGameState("g", new() { SetupOf("A", 0), SetupOf("B", 1) }, seed, DeckRules.Scenario);
        var agents = new Dictionary<string, HeuristicAgent> { ["A"] = new("A", db, GameDriver.AgentRng(seed), engine), ["B"] = new("B", db, GameDriver.AgentRng(seed + 1), engine) };
        foreach (var (id, agent) in agents) engine.PerformAction(agent.DecideSetup(engine.ViewFor(id)));

        var findings = new List<Finding>(); int checkedSteps = 0;
        void Differ(string what, string detail) => findings.Add(new Finding(what, $"seed {seed}: {detail}"));

        for (int step = 0; step < maxSteps && engine.State.Status == GameStatus.InProgress; step++)
        {
            var actor = engine.State.PendingChoice?.PlayerId ?? engine.State.ActivePlayerId!;
            var foe = Other(actor);
            string? attackerKey = engine.State.Player(actor).Active?.DefinitionKey;
            var view = engine.ViewFor(actor);
            PlayerAction action = engine.State.PendingChoice != null ? agents[actor].DecidePendingChoice(view) : agents[actor].DecideAction(view) ?? new EndTurnAction(actor);

            // What the action is, for a finding: its type, the card it plays or the Pokemon that uses it, and its JSON. ("PlayTrainerAction" alone does not say which Trainer leaked.)
            string desc;
            string? playedKey = null; // the definition key of the Trainer a PlayTrainerAction plays (Silver's allowance is by card)
            {
                var id = (action.GetType().GetProperty("HandCardInstanceId") ?? action.GetType().GetProperty("InstanceId"))?.GetValue(action) as string;
                var card = id == null ? engine.State.Player(actor).Active : engine.State.Player(actor).Hand.FirstOrDefault(c => c.InstanceId == id) ?? engine.State.Player(actor).FindInstance(id);
                desc = $"{action.GetType().Name} [{(card == null ? "?" : db.Get(card.DefinitionKey).Name)}] {Show(action)}";
                if (action is PlayTrainerAction) playedKey = card?.DefinitionKey;
            }
            if (step % stride == 0)
            {
                checkedSteps++;
                // 1. The actor, against a twin whose OPPONENT's hand and deck are dealt out differently.
                var shownByReveal = ShownByReveal(engine, bus, actor, foe); shownByReveal.UnionWith(OpponentDeckLookedAt(engine.State, actor, foe));
                var twin = Clone(engine, out _); Rehide(twin, foe, hand: true, salt: step * 31 + 7, shownByReveal);
                if (Show(engine.ViewFor(actor)) != Show(twin.ViewFor(actor))) Differ("view of the actor", $"step {step}, {actor} before {desc}");
                if (!Legal(engine, actor).SequenceEqual(Legal(twin, actor))) Differ("legal actions", $"step {step}, {actor} before {desc}");

                // 2. The opponent, against a twin whose ACTOR's hand and deck are dealt out differently (what the actor holds must not show on the opponent's side).
                var twin2 = Clone(engine, out _); Rehide(twin2, actor, hand: true, salt: step * 17 + 3);
                if (Show(engine.ViewFor(foe)) != Show(twin2.ViewFor(foe))) Differ("view of the opponent", $"step {step}, {actor} before {desc}");
                if (!Legal(engine, foe).SequenceEqual(Legal(twin2, foe))) Differ("legal actions of the opponent", $"step {step}, {actor} before {desc}");

                // 3. The same action in both worlds: the actor sees the same events and the same table, and so does the opponent when only the actor's DECK differs.
                var seqBefore = bus.Count;
                var twin3 = Clone(engine, out _); Rehide(twin3, foe, hand: true, salt: step * 13 + 1, shownByReveal);
                var twin4 = Clone(engine, out var bus4); Rehide(twin4, actor, hand: false, salt: step * 11 + 5);
                StateTransition? real = null, t3 = null, t4 = null;
                try { t3 = twin3.PerformAction(action); } catch (RuleViolation ex) { Differ("action refused in a twin", $"step {step}: {desc} - {ex.Message}"); }
                try { t4 = twin4.PerformAction(action); } catch (RuleViolation ex) { Differ("action refused in a twin", $"step {step}: {desc} - {ex.Message}"); }
                real = engine.PerformAction(action);
                bool explainedActor = OpponentDeckLookedAt(engine.State, actor, foe).Count > 0, explainedFoe = false, lookedAtDeck = false; // Morty: the order choice just opened offers the opponent's top cards to the actor
                if (t3 != null)
                {
                    bool absolReveal = IsAbsolReveal(action, attackerKey, real.Events, foe) && IsAbsolReveal(action, attackerKey, t3.Events, foe);
                    bool silverReveal = IsSilverReveal(action, playedKey, real.Events, foe) && IsSilverReveal(action, playedKey, t3.Events, foe);
                    bool publicHandReveal = absolReveal || silverReveal;
                    var ea = Canon(Lines(real.Events)); var eb = Canon(Lines(t3.Events));
                    for (int i = 0; i < Math.Max(ea.Count, eb.Count); i++)
                        if ((i < ea.Count ? ea[i] : "") != (i < eb.Count ? eb[i] : ""))
                        {
                            var what = "event seen by the actor: " + (i < ea.Count ? ea[i] : eb[i]).Split(' ')[0];
                            if (publicHandReveal && what == "event seen by the actor: CardsRevealed") what = absolReveal ? "Absol public hand reveal" : "Silver public hand reveal";
                            explainedActor = Intended.ContainsKey(what); Differ(what, $"step {step}: {desc}"); break;
                        }
                    if (!explainedActor && !publicHandReveal && (real.Events.Any(e => e.Type == "CardsDiscarded") ? CanonShowNoDiscards(real.ResultingState) != CanonShowNoDiscards(t3.ResultingState) : CanonShow(real.ResultingState) != CanonShow(t3.ResultingState))) Differ("view of the actor after the action", $"step {step}: {desc}{(Environment.GetEnvironmentVariable("POCKET_NI_VERBOSE") != null ? "\n  pending " + (engine.State.PendingChoice?.Prompt ?? "-") + " | events " + string.Join(",", real.Events.Select(e => e.Type)) + "\n  real " + CanonShow(real.ResultingState) + "\n  twin " + CanonShow(t3.ResultingState) : "")}");
                }
                if (t4 != null)
                {
                    lookedAtDeck = bus.GetLogSince(seqBefore).Any(e => e.Type == "DeckLooked");
                    var ea = Canon(Lines(bus.GetLogSince(seqBefore).Select(e => e.ProjectFor(foe)))); var eb = Canon(Lines(bus4.GetLog().Select(e => e.ProjectFor(foe))));
                    for (int i = 0; i < Math.Max(ea.Count, eb.Count); i++)
                        if ((i < ea.Count ? ea[i] : "") != (i < eb.Count ? eb[i] : "")) { var what = "event seen by the opponent: " + (i < ea.Count ? ea[i] : eb[i]).Split(' ')[0]; explainedFoe = Intended.ContainsKey(what); Differ(what, $"step {step}: {desc}{(Environment.GetEnvironmentVariable("POCKET_NI_VERBOSE") != null ? "\n   real: " + (i < ea.Count ? ea[i] : "-") + "\n   twin: " + (i < eb.Count ? eb[i] : "-") : "")}"); break; }
                    if (!explainedFoe && (lookedAtDeck ? CanonShowNoSizes(engine.ViewFor(foe)) != CanonShowNoSizes(twin4.ViewFor(foe)) : bus.GetLogSince(seqBefore).Any(e => e.Type == "CardsDiscarded") ? CanonShowNoDiscards(engine.ViewFor(foe)) != CanonShowNoDiscards(twin4.ViewFor(foe)) : CanonShow(engine.ViewFor(foe)) != CanonShow(twin4.ViewFor(foe)))) Differ("view of the opponent after the action", $"step {step}: {desc}");
                }
            }
            else engine.PerformAction(action);
        }
        return (findings, checkedSteps);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Hidden information: Absol's public reveal allowance requires its exact attack and the opposing hand's public event", () =>
        {
            var bus = new EventBus();
            bus.Emit(CardsRevealed.Of("B", new List<Dictionary<string, string>>()));
            var action = new AttackAction("A", "ominous-claw");
            Check.True(IsAbsolReveal(action, "B1:B1-150", bus.GetLog(), "B"));
            Check.False(IsAbsolReveal(action, "A3:A3-112", bus.GetLog(), "B"));
            Check.False(IsAbsolReveal(new AttackAction("A", "unseen-claw"), "B1:B1-150", bus.GetLog(), "B"));
            Check.False(IsAbsolReveal(action, "B1:B1-150", bus.GetLog(), "A"));
            Check.False(IsAbsolReveal(action, "B1:B1-150", Array.Empty<GameEvent>(), "B"));
            Check.False(Intended.ContainsKey("event seen by the actor: CardsRevealed"), "other public-reveal events receive no blanket exemption");
        });

        yield return ("Hidden information: Silver's public reveal allowance requires a Silver played from the hand and the opposing hand's public event in the same run", () =>
        {
            var bus = new EventBus();
            bus.Emit(CardsRevealed.Of("B", new List<Dictionary<string, string>>()));
            var play = new PlayTrainerAction("A", "ci-9");
            foreach (var key in SilverKeys) Check.True(IsSilverReveal(play, key, bus.GetLog(), "B"), key + " is allowed");
            Check.False(IsSilverReveal(play, "A4:A4-157", bus.GetLog(), "B"), "another Trainer is not Silver");
            Check.False(IsSilverReveal(play, "B1:B1-150", bus.GetLog(), "B"), "Absol's key is not Silver");
            Check.False(IsSilverReveal(play, null, bus.GetLog(), "B"), "no card, no allowance");
            Check.False(IsSilverReveal(new AttackAction("A", "ominous-claw"), "A4:A4-158", bus.GetLog(), "B"), "an attack is not a played Trainer");
            Check.False(IsSilverReveal(new EndTurnAction("A"), "A4:A4-158", bus.GetLog(), "B"), "ending the turn is not a played Trainer");
            Check.False(IsSilverReveal(play, "A4:A4-158", bus.GetLog(), "A"), "the reveal must be of the opposing hand");
            Check.False(IsSilverReveal(play, "A4:A4-158", Array.Empty<GameEvent>(), "B"), "no reveal event, no allowance");
            Check.False(IsAbsolReveal(new AttackAction("A", "ominous-claw"), "A4:A4-158", bus.GetLog(), "B"), "Silver's key does not open Absol's allowance");
            Check.False(Intended.ContainsKey("event seen by the actor: CardsRevealed"), "other public-reveal events receive no blanket exemption");
        });

        yield return ("Hidden information: every key in Silver's allowance is a Silver whose text reveals the opponent's hand publicly and then shuffles a chosen Supporter into their deck", () =>
        {
            var db = TestData.All;
            foreach (var key in SilverKeys)
            {
                var card = db.Get(key);
                Check.Eq("Silver", card.Name);
                var effects = card.Trainer!.Effects;
                Check.Eq(2, effects.Count);
                Check.True(effects[0].Type == "RevealHand" && effects[0].Public == true, key + " reveals the hand publicly");
                Check.Eq("ShuffleIntoDeck", effects[1].Type);
            }
        });

        yield return ("OFR-9 Hidden information: with the opponent's hand and deck dealt out differently, what a player sees, is offered and is told stays the same - at every decision of seeded real games", () =>
        {
            int games = int.TryParse(Environment.GetEnvironmentVariable("POCKET_NI_GAMES"), out var g) ? g : 10;
            int stride = int.TryParse(Environment.GetEnvironmentVariable("POCKET_NI_STRIDE"), out var s) ? s : 3;
            var all = new List<Finding>(); int decisions = 0;
            for (int seed = 1; seed <= games; seed++) { var (found, n) = Play(seed, 400, stride, randomDecks: seed % 2 == 0); all.AddRange(found); decisions += n; }
            Console.WriteLine($"# non-interference: {decisions} decisions checked in {games} games (every {stride}), {all.Count} differences");
            Check.True(decisions > 100, "the games are long enough to mean something");
            var leaks = all.Where(f => !Intended.ContainsKey(f.What)).ToList();
            // Per kind of difference: how many, the first example, and every distinct card behind them (the name between the brackets of the finding), so one run says what to look at.
            string CardOf(Finding f) { var a = f.Detail.IndexOf('['); var b = a < 0 ? -1 : f.Detail.IndexOf(']', a); return a < 0 || b < 0 ? "?" : f.Detail.Substring(a + 1, b - a - 1); }
            var summary = string.Join("\n", leaks.GroupBy(f => f.What).Select(grp => $"  {grp.Count(),4} x {grp.Key}   e.g. {grp.First().Detail}\n        cards: " + string.Join(", ", grp.GroupBy(CardOf).OrderByDescending(c => c.Count()).Select(c => $"{c.Key} x{c.Count()}"))));
            if (Environment.GetEnvironmentVariable("POCKET_NI_VERBOSE") != null) foreach (var f in leaks) Console.WriteLine($"# ni-leak {f.What} | {f.Detail}");
            Check.True(leaks.Count == 0, "the observer's information depended on cards they may not see:\n" + summary);
        });
    }
}
