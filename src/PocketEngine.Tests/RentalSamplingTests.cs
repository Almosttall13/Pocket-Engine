using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// Review probes (C1 review plan, A11): what the search player's sampler and the position fingerprint do with RENTAL cards (cards made from outside the game, in no deck list) and with the
/// per-Pokemon Asleep recovery coins. The earlier test ("a rental Sweet Honey in hand gives sound samples") plays heuristic games and samples them, but never checks that a rental exists in the
/// position it samples; here the rentals are put there on purpose, in the OPPONENT's hidden zones, which is where a searching player has to guess.
/// The gap the first version of these probes found (the sampler dealt an opponent's rental into their deck in most samples, even where the rules forbid it) is closed: the sampler keeps a hidden rental in the hand
/// unless it is possible for it to have reached a deck.
/// </summary>
public static class RentalSamplingTests
{
    private static Ruleset V2(string handToDeck)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));
        rules.Rental = new RentalConfig { HandToDeck = handToDeck };
        return rules;
    }
    private static readonly Lazy<List<DeckList>> Precons = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());
    private static DeckList Deck(string id) => Precons.Value.First(d => d.DeckId == id);

    /// <summary>A game between two precons, played with heuristic agents until A is to act in the Action phase on turn 3 or later with nothing pending; null if the seed does not get there.</summary>
    private static (RulesEngine Engine, Determinizer ForA, EventBus Bus)? Reach(long seed, string handToDeck, bool lateViewer = false)
    {
        var db = TestData.All; var (a, b) = (Deck("honey-gather"), Deck("pikachu-ex"));
        var bus = new EventBus(); var engine = new RulesEngine(V2(handToDeck), db, bus, new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
        var forA = lateViewer ? null! : new Determinizer(engine, "A"); // (a late viewer is attached below, once the game is under way)
        engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed, DeckRules.Scenario);
        var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
        driver.Setup();
        int guard = 0;
        while (engine.State.Status == GameStatus.InProgress && guard++ < 600 && !(engine.State.PendingChoice == null && engine.State.ActivePlayerId == "A" && engine.State.TurnNumber >= 3 && engine.State.Phase == TurnPhase.Action)) driver.Step();
        if (engine.State.Status != GameStatus.InProgress || engine.State.PendingChoice != null) return null;
        var (pa, pb) = (engine.State.Player("A"), engine.State.Player("B"));
        if (pa.Active == null || pb.Active == null || pb.Hand.Count < 2 || pb.Hand.Count > 7 || pb.Deck.Count < 6) return null;
        if (lateViewer) forA = new Determinizer(engine, "A");
        return (engine, forA, bus);
    }

    /// <summary>Gives `playerId` n rental Sweet Honey in hand, exactly as Honey Gather would leave them (a new card id, in the rental register, in the hand).</summary>
    private static List<string> GiveRentals(RulesEngine engine, string playerId, int n)
    {
        var key = TestData.All.All().First(d => d.Name == "Sweet Honey" && d.SetId == "C1").Key;
        var p = engine.State.Player(playerId); var ids = new List<string>();
        for (int i = 0; i < n; i++)
        {
            var card = engine.State.NewCard(key, playerId);
            (p.RentalRegister ??= new()).Add(new CardRef(card.InstanceId, card.DefinitionKey));
            p.Hand.Add(card); ids.Add(card.InstanceId);
        }
        engine.RebaselineInvariants();
        return ids;
    }

    /// <summary>For each of `samples` samples as seen by A: whether the opponent's rentals are all still in B's hand-or-deck, and how many samples put at least one in B's DECK.</summary>
    private static (int sound, int inDeck, int total) Probe(string handToDeck, int positions = 4, int samples = 40, bool handShuffleSeen = false, bool lateViewer = false)
    {
        int sound = 0, inDeck = 0, total = 0, found = 0;
        for (long seed = 1; seed <= 60 && found < positions; seed++)
        {
            if (Reach(seed, handToDeck, lateViewer) is not { } g) continue;
            found++;
            if (handShuffleSeen) g.Bus.Emit(new HandShuffledIntoDeck("B", 0)); // B was seen putting a hand into a deck: a rental could be there now
            var rentals = GiveRentals(g.Engine, "B", 2);
            var before = g.Engine.State.Player("B"); int hand = before.Hand.Count, deck = before.Deck.Count;
            for (int i = 0; i < samples; i++)
            {
                var s = g.ForA.Sample(new Rng(i)); var b = s.State.Player("B"); total++;
                var held = b.Hand.Concat(b.Deck).Select(c => c.InstanceId).ToHashSet();
                bool ok = b.Hand.Count == hand && b.Deck.Count == deck && rentals.All(held.Contains) && b.RentalRegister?.Count == 2 && s.CheckInvariants().Count == 0;
                if (ok) sound++;
                if (b.Deck.Any(c => rentals.Contains(c.InstanceId))) inDeck++;
            }
        }
        Check.True(found >= positions, $"only {found} of {positions} positions reached");
        return (sound, inDeck, total);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("rental sampling: samples of the OPPONENT's rentals keep every card, the sizes of both hidden zones and every invariant (rentals dealt into hand or deck)", () =>
        {
            var (sound, inDeck, total) = Probe("deck");
            Console.WriteLine($"# probe rental sampling (handToDeck=deck): {sound}/{total} samples sound; a rental was dealt into B's deck in {inDeck}");
            Check.Eq(total, sound, "every sample is sound");
        });

        yield return ("rental sampling: under handToDeck=\"deck\", with no hand seen going into a deck, the opponent's rental is in their HAND in every sample (it cannot have reached the deck)", () =>
        {
            var (sound, inDeck, total) = Probe("deck");
            Console.WriteLine($"# probe rental sampling (handToDeck=deck, no shuffle seen): {sound}/{total} sound; rental in B's deck in {inDeck}");
            Check.Eq(total, sound, "sound"); Check.Eq(0, inDeck, "never dealt into the deck");
        });

        yield return ("rental sampling: under handToDeck=\"deck\", once a hand was seen going into the deck the rental may be dealt anywhere hidden (a rule that allows it)", () =>
        {
            var (sound, inDeck, total) = Probe("deck", handShuffleSeen: true);
            Check.Eq(total, sound, "sound"); Check.True(inDeck > 0, "a rental can now be in the deck");
        });

        yield return ("rental sampling: under handToDeck=\"discard\" a rental is never dealt into a deck, whenever the sampler was attached", () =>
        {
            foreach (var late in new[] { false, true })
            {
                var (sound, inDeck, total) = Probe("discard", lateViewer: late);
                Check.Eq(total, sound, "sound"); Check.Eq(0, inDeck, $"never in the deck (viewer attached late: {late})");
            }
        });

        yield return ("rental sampling: a viewer attached mid-game cannot know what it missed, so under handToDeck=\"deck\" it assumes nothing about where a rental is", () =>
        {
            var (sound, inDeck, total) = Probe("deck", lateViewer: true);
            Check.Eq(total, sound, "sound"); Check.True(inDeck > 0, "the rental may be dealt into the deck");
        });

        yield return ("fingerprint: a rental, or a different Asleep recovery count, makes a different position; a fork, a save and a load are the same position", () =>
        {
            var g = Enumerable.Range(1, 60).Select(s => Reach(s, "deck")).First(x => x != null)!.Value;
            var state = g.Engine.State; var plain = StateFingerprint.Of(state);
            Check.Eq(plain, StateFingerprint.Of(g.Engine.Fork().State), "a fork");
            var asleep = state.Player("B").Active!; asleep.StatusConditions.Add(StatusCondition.Asleep);
            var one = StateFingerprint.Of(state); asleep.AsleepRecoveryCoins = 2; var two = StateFingerprint.Of(state);
            Check.True(one != two, "Asleep with 1 and with 2 recovery coins are different positions");
            Check.True(plain != one, "asleep and awake are different positions");
            asleep.AsleepRecoveryCoins = 0; asleep.StatusConditions.Remove(StatusCondition.Asleep);
            GiveRentals(g.Engine, "B", 1);
            Check.True(StateFingerprint.Of(state) != plain, "a rental card in the hand is a different position");
            var loaded = new RulesEngine(V2("deck"), TestData.All, new EventBus(), new Rng(1)) { VerifyInvariants = true, AllowScenarios = true };
            loaded.Load(g.Engine.Save());
            Check.Eq(StateFingerprint.Of(state), StateFingerprint.Of(loaded.State), "a saved and loaded game with a rental is the same position");
        });

        yield return ("rental coverage: how many whole heuristic and uniform-random games between honey-gather decks make a rental card at all (informational)", () =>
        {
            var db = TestData.All; var deck = Deck("honey-gather");
            foreach (var kind in new[] { "heuristic", "random" })
            {
                int games = 0, withRental = 0, made = 0;
                for (long seed = 1; seed <= 40; seed++)
                {
                    var bus = new EventBus();
                    var engine = new RulesEngine(V2("deck"), db, bus, new Rng(seed)) { VerifyInvariants = true };
                    engine.StartGame("g", new() { new("A", deck.EnergyTypes, deck.Resolve(db)), new("B", deck.EnergyTypes, deck.Resolve(db)) }, seed);
                    var rng = GameDriver.AgentRng(seed);
                    IAgent[] agents = kind == "heuristic" ? new IAgent[] { new HeuristicAgent("A", db, rng), new HeuristicAgent("B", db, rng) } : new IAgent[] { new UniformRandomAgent("A", db, rng), new UniformRandomAgent("B", db, rng) };
                    var driver = new GameDriver(engine, agents); driver.Setup(); driver.Run(400);
                    games++; int n = bus.GetLog().Count(e => e.Type == "CardCreated"); made += n; if (n > 0) withRental++;
                }
                Console.WriteLine($"# probe: {kind} agents, honey-gather mirror: {withRental} of {games} games made a rental card ({made} in all)");
            }
        });

        yield return ("rental sampling: how often the heuristic games the earlier rental test samples actually contain a rental (informational)", () =>
        {
            int positions = 0, withRental = 0;
            for (long seed = 1; seed <= 60; seed++)
            {
                if (Reach(seed, "deck") is not { } g) continue;
                positions++;
                if (g.Engine.State.Players.Values.Any(p => p.RentalRegister is { Count: > 0 })) withRental++;
            }
            Console.WriteLine($"# probe: of {positions} honey-gather vs pikachu-ex positions reached by turn 3, {withRental} contain a rental card");
            Check.True(positions > 0, "positions were reached");
        });
    }
}
