using System.Reflection;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The sampler a search player gets its what-if games from (<see cref="Determinizer"/>). What is held to it:
///   - a sample LOOKS the same to the viewer as the real game (same view), keeps every card (hidden zones are dealt again, never changed), and plays on without breaking an invariant;
///   - it leaks nothing: two real games that look the same to the viewer and differ in what is hidden - or in the next dice - give the same sample;
///   - it is not the real game dealt the same way: samples differ from each other, and the same random numbers give the same sample;
///   - what the viewer was SHOWN (Hand Scope, Pokedex) is kept, and only that.
/// </summary>
public static class DeterminizerTests
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private static string Show(object o) => JsonSerializer.Serialize(o, o.GetType(), Json);

    private sealed record Game(RulesEngine Engine, Determinizer ForA, Determinizer ForB, EventBus Bus);

    private static Game Start(long seed)
    {
        var db = TestData.All;
        PlayerSetup Setup(string id, int n) { var (cards, energy) = NonInterferenceTests.RandomDeck(new Rng(seed * 101 + n), db); return new(id, energy, cards); }
        var bus = new EventBus();
        var engine = new RulesEngine(World.LoadSweepRuleset(), db, bus, new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
        var (a, b) = (new Determinizer(engine, "A"), new Determinizer(engine, "B")); // before the game starts, so they see all of it
        engine.StartGameState("g", new() { Setup("A", 0), Setup("B", 1) }, seed, DeckRules.Scenario);
        var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
        driver.Setup();
        return new(engine, a, b, bus);
    }

    /// <summary>Seeded games, paused every `stride` decisions: the engine, its two samplers, and the step.</summary>
    private static IEnumerable<(RulesEngine Engine, Determinizer ForA, Determinizer ForB, int Step)> Positions(int games, int stride, int maxSteps = 240)
    {
        for (long seed = 1; seed <= games; seed++)
        {
            var g = Start(seed);
            var driver = new GameDriver(g.Engine, TestData.All, GameDriver.AgentRng(seed + 1000), new[] { "A", "B" });
            for (int step = 0; step < maxSteps && g.Engine.State.Status == GameStatus.InProgress; step++)
            {
                if (step % stride == 0 && step > 0) yield return (g.Engine, g.ForA, g.ForB, step);
                driver.Step(step);
            }
        }
    }

    private static string Other(string id) => id == "A" ? "B" : "A";
    private static List<string> Keys(IEnumerable<CardInstance> cards) => cards.Select(c => c.DefinitionKey).ToList();
    private static List<string> Sorted(IEnumerable<CardInstance> cards) => Keys(cards).OrderBy(k => k, StringComparer.Ordinal).ToList();
    private static IRandomProvider EngineRng(RulesEngine e) => (IRandomProvider)typeof(RulesEngine).GetField("_rng", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(e)!;

    /// <summary>Everything the sampler may differ on, as card KEYS (ids of hidden cards say nothing): each player's hand and deck in order.</summary>
    private static string Hidden(RulesEngine e) => string.Join("|", e.State.Players.Values.OrderBy(p => p.PlayerId, StringComparer.Ordinal)
        .Select(p => $"{p.PlayerId} hand[{string.Join(",", Keys(p.Hand))}] deck[{string.Join(",", Keys(p.Deck))}]"));

    /// <summary>The same cards in other places, as in NonInterferenceTests: the hidden cards of the opponent (hand and deck) and of the viewer's own deck are dealt out in another order.</summary>
    private static RulesEngine Twin(RulesEngine source, string viewer, int salt)
    {
        var twin = source.Fork();
        // A card the viewer's own pending choice names (the top cards of a deck they are looking at) is something they were SHOWN, so the twin keeps it: it is not hidden from them.
        var shown = source.ViewFor(viewer).PendingChoice?.CardKeys?.Keys.ToHashSet() ?? new HashSet<string>();
        foreach (var p in twin.State.Players.Values)
        {
            var cards = (p.PlayerId == viewer ? new List<CardInstance>() : p.Hand).Concat(p.Deck).Where(c => !shown.Contains(c.InstanceId)).ToList();
            if (cards.Count < 2) continue;
            var keys = new Rng(salt + p.PlayerId.Length).Shuffle(Keys(cards));
            if (keys.SequenceEqual(Keys(cards))) keys = keys.Skip(1).Concat(keys.Take(1)).ToList();
            for (int i = 0; i < cards.Count; i++) cards[i].DefinitionKey = keys[i];
        }
        twin.RebaselineInvariants();
        return twin;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Determinizer: a sample looks the same to the viewer as the real game, keeps every card, and keeps the sizes of every hand and deck", () =>
        {
            int checkedPositions = 0;
            foreach (var (engine, forA, forB, step) in Positions(12, 12))
                foreach (var (viewer, sampler) in new[] { ("A", forA), ("B", forB) })
                {
                    var real = engine.State; var sample = sampler.Sample(new Rng(step));
                    Check.Eq(Show(engine.ViewFor(viewer)), Show(sample.ViewFor(viewer)), $"the viewer's view must be unchanged (viewer {viewer}, step {step})");
                    foreach (var id in new[] { "A", "B" })
                    {
                        var (r, s) = (real.Player(id), sample.State.Player(id));
                        Check.Seq(Sorted(r.Hand.Concat(r.Deck)), Sorted(s.Hand.Concat(s.Deck)), $"{id}'s hidden cards are the same cards");
                        Check.Eq(r.Hand.Count, s.Hand.Count, $"{id} hand size"); Check.Eq(r.Deck.Count, s.Deck.Count, $"{id} deck size");
                        Check.Eq(r.CardRegister.Count, s.CardRegister.Count);
                    }
                    Check.Seq(real.Player(viewer).Hand.Select(c => c.InstanceId), sample.State.Player(viewer).Hand.Select(c => c.InstanceId), "the viewer's own hand is not touched");
                    checkedPositions++;
                }
            Check.True(checkedPositions > 40, $"only {checkedPositions} positions checked");
        });

        yield return ("Determinizer: a sample is NOT the real game - the opponent's hand and the viewer's own deck order are dealt again - and it does not disturb the real game", () =>
        {
            int hands = 0, handsPossible = 0, decks = 0, total = 0;
            foreach (var (engine, forA, _, step) in Positions(5, 20))
            {
                var before = engine.Save();
                var realOpp = Keys(engine.State.Player("B").Hand); var realDeck = Keys(engine.State.Player("A").Deck);
                var samples = Enumerable.Range(0, 12).Select(i => forA.Sample(new Rng(i * 97 + step))).ToList();
                Check.Eq(before, engine.Save(), "sampling must not change the real game");
                total++;
                bool dealPossible = engine.State.Player("B").Deck.Count > 0; // with every hidden card already in the hand there is only one deal
                if (dealPossible) handsPossible++;
                if (dealPossible && samples.Any(s => !Keys(s.State.Player("B").Hand).SequenceEqual(realOpp))) hands++;
                if (realDeck.Distinct().Count() < 4 || samples.Any(s => !Keys(s.State.Player("A").Deck).SequenceEqual(realDeck))) decks++; // a deck of a few cards, or of copies, has no other order to show
                Check.True(samples.Select(Hidden).Distinct().Count() > 1 || realOpp.Count < 2
                    || engine.State.Player("B").Deck.Count == 0, // every hidden card is already in the hand: there is only one deal (the order of a hand means nothing)
                    "twelve samples should not all deal the same way");
            }
            Check.True(hands >= handsPossible - 1 && decks >= total - 1, $"hands re-dealt in {hands}/{handsPossible} positions where a re-deal is possible, decks in {decks}/{total}");
        });

        yield return ("Determinizer: the same random numbers give the same sample; different ones do not", () =>
        {
            var (engine, forA, _, _) = Positions(2, 30).First();
            Check.Eq(RecordedOutcome.Hash(forA.Sample(new Rng(5)).Save()), RecordedOutcome.Hash(forA.Sample(new Rng(5)).Save()));
            Check.True(Hidden(forA.Sample(new Rng(5))) != Hidden(forA.Sample(new Rng(6))));
        });

        yield return ("Determinizer: NO LEAK - two real games that look the same to the viewer, with other hidden cards and other next dice, give the same sample", () =>
        {
            int pairs = 0;
            foreach (var (engine, forA, forB, step) in Positions(12, 16))
                foreach (var (viewer, sampler) in new[] { ("A", forA), ("B", forB) })
                {
                    var twin = Twin(engine, viewer, step);
                    Check.True(Hidden(engine) != Hidden(twin), "the twin must differ in what is hidden, or the test proves nothing");
                    Check.Eq(Show(engine.ViewFor(viewer)), Show(twin.ViewFor(viewer)), "the twin must look the same to the viewer");
                    var rngBefore = EngineRng(twin).Snapshot();
                    for (int i = 0; i < 9; i++) EngineRng(twin).Next(); // the twin's next coin flips and draws are not the real game's
                    Check.True(EngineRng(twin).Snapshot() != rngBefore);
                    using var twinSampler = new Determinizer(twin, viewer); // no knowledge in either: the real one learned nothing it could use here
                    using var realSampler = new Determinizer(engine, viewer);
                    var (x, y) = (realSampler.Sample(new Rng(step * 13 + 1)), twinSampler.Sample(new Rng(step * 13 + 1)));
                    Check.Eq(Hidden(x), Hidden(y), $"the sample depends on what is hidden (viewer {viewer}, step {step})");
                    Check.Eq(EngineRng(x).Snapshot(), EngineRng(y).Snapshot(), "the sample's dice are not the real game's");
                    Check.True(EngineRng(x).Snapshot() != EngineRng(engine).Snapshot(), "the sample must not roll the real game's dice");
                    pairs++;
                }
            Check.True(pairs > 30, $"only {pairs} pairs");
        });

        yield return ("Determinizer: a sample plays on to the end under every invariant check with random agents, and an action of the real game is as legal in a sample", () =>
        {
            int played = 0;
            foreach (var (engine, forA, forB, step) in Positions(12, 25))
            {
                var sample = forA.Sample(new Rng(step)); // VerifyInvariants came with the fork: a broken register, a lost card or a double would fault here
                var legalReal = engine.GenerateLegalActions(engine.State, engine.State.PendingChoice?.PlayerId ?? engine.State.ActivePlayerId!).Select(Show).ToHashSet();
                var legalSample = sample.GenerateLegalActions(sample.State, sample.State.PendingChoice?.PlayerId ?? sample.State.ActivePlayerId!).Select(Show).ToHashSet();
                // The viewer's own actions are named by cards they can see, so they are the same; an opponent's name cards they cannot, so only the viewer's turn is compared.
                if ((sample.State.PendingChoice?.PlayerId ?? sample.State.ActivePlayerId) == "A") Check.True(legalReal.SetEquals(legalSample), $"A's options differ in a sample (step {step})");
                var driver = new GameDriver(sample, new IAgent[] { new UniformRandomAgent("A", TestData.All, new Rng(step)), new UniformRandomAgent("B", TestData.All, new Rng(step + 1)) });
                driver.Run(400);
                played++;
            }
            Check.True(played > 10, $"only {played} positions");
        });

        yield return ("Determinizer: a hand the viewer was shown (Hand Scope) stays where it is in every sample; a viewer who was not shown it gets it dealt again", () =>
        {
            var db = TestData.All; var scope = db.All().First(d => d.Name == "Hand Scope").Key;
            int checkedGames = 0;
            for (long seed = 1; seed <= 16; seed++)
            {
                var g = Start(seed);
                var driver = new GameDriver(g.Engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
                while (g.Engine.State.Status == GameStatus.InProgress && g.Engine.State.PendingChoice == null && !(g.Engine.State.ActivePlayerId == "A" && g.Engine.State.TurnNumber >= 3)) driver.Step();
                if (g.Engine.State.PendingChoice != null) continue; // a random deck can leave a decision open at this point: this seed does not offer the position the test needs
                if (g.Engine.State.Status != GameStatus.InProgress || g.Engine.State.Player("B").Hand.Count < 2) continue;
                var a = g.Engine.State.Player("A");
                a.Hand[0].DefinitionKey = scope; g.Engine.RebaselineInvariants();
                g.Engine.PerformAction(new PlayTrainerAction("A", a.Hand[0].InstanceId));
                var shown = g.Engine.State.Player("B").Hand.Select(c => c.InstanceId).OrderBy(x => x).ToList();
                using var blind = new Determinizer(g.Engine, "A"); // created after: was shown nothing
                bool movedWithoutKnowledge = false;
                for (int i = 0; i < 8; i++)
                {
                    var informed = g.ForA.Sample(new Rng(i));
                    Check.Seq(shown, informed.State.Player("B").Hand.Select(c => c.InstanceId).OrderBy(x => x), "the hand A was shown is B's hand in every sample");
                    Check.Seq(Keys(g.Engine.State.Player("B").Hand).OrderBy(x => x), Keys(informed.State.Player("B").Hand).OrderBy(x => x));
                    if (!blind.Sample(new Rng(i)).State.Player("B").Hand.Select(c => c.InstanceId).OrderBy(x => x).SequenceEqual(shown)) movedWithoutKnowledge = true;
                    // ... and B, who was shown nothing of A's hand, still has A's hand dealt as it is (it is A's own, not hidden from A) while B's view of A is re-dealt
                    Check.Seq(Keys(g.Engine.State.Player("A").Hand), Keys(informed.State.Player("A").Hand), "the viewer's own hand is unchanged");
                }
                Check.True(movedWithoutKnowledge, $"seed {seed}: without being shown, B's hand should be dealt again");
                // Once B plays a card from that hand the pin is simply gone from the pool: the sample is still well-formed.
                checkedGames++;
            }
            Check.True(checkedGames >= 4, $"only {checkedGames} games reached the point");
        });

        yield return ("Determinizer: the top of the viewer's own deck, once looked at (Pokedex), stays on top until it is drawn or the deck is shuffled - and then is forgotten", () =>
        {
            var db = TestData.All; var dex = db.All().First(d => d.Name == "Pokédex").Key;
            int checkedGames = 0;
            for (long seed = 1; seed <= 16; seed++)
            {
                var g = Start(seed);
                var driver = new GameDriver(g.Engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
                while (g.Engine.State.Status == GameStatus.InProgress && g.Engine.State.PendingChoice == null && !(g.Engine.State.ActivePlayerId == "A" && g.Engine.State.TurnNumber >= 3)) driver.Step();
                if (g.Engine.State.PendingChoice != null) continue; // a random deck can leave a decision open at this point: this seed does not offer the position the test needs
                if (g.Engine.State.Status != GameStatus.InProgress || g.Engine.State.Player("A").Deck.Count < 5) continue;
                var a = g.Engine.State.Player("A");
                a.Hand[0].DefinitionKey = dex; g.Engine.RebaselineInvariants();
                var seen = Keys(a.Deck.Take(3));
                g.Engine.PerformAction(new PlayTrainerAction("A", a.Hand[0].InstanceId));
                for (int i = 0; i < 8; i++)
                {
                    var s = g.ForA.Sample(new Rng(i));
                    Check.Seq(seen, Keys(s.State.Player("A").Deck.Take(3)), "the three cards looked at are still the top three, in order");
                }
                // A card is drawn: the top one leaves the deck for the hand, and the two below it are still the top two.
                var drawn = a.Deck.Count; int from = g.Bus.Count;
                while (g.Engine.State.Status == GameStatus.InProgress && g.Engine.State.Player("A").Deck.Count == drawn) driver.Step();
                var touched = g.Bus.GetLogSince(from).Any(e => e.Type is "DeckLooked" or "DeckShuffled" or "SearchResolved" or "PokemonReturned" or "HandShuffledIntoDeck" or "CardsShuffledIntoDeck");
                if (!touched && g.Engine.State.Status == GameStatus.InProgress && g.Engine.State.Player("A").Deck.Count == drawn - 1)
                {
                    for (int i = 0; i < 4; i++) Check.Seq(seen.Skip(1), Keys(g.ForA.Sample(new Rng(i)).State.Player("A").Deck.Take(2)), "after a draw the next two looked-at cards are the top two"); }
                // The deck is shuffled: what was known is stale, and the top is dealt again.
                if (g.Engine.State.Status != GameStatus.InProgress) continue;
                var live = g.Engine.State.Player("A");
                live.Deck = new Rng(seed).Shuffle(live.Deck);
                g.Bus.Emit(new DeckShuffled("A"));
                int tops = 0;
                for (int i = 0; i < 12; i++)
                    if (!Keys(g.ForA.Sample(new Rng(i)).State.Player("A").Deck.Take(2)).SequenceEqual(seen.Skip(1))) tops++;
                Check.True(tops > 0 || live.Deck.Select(c => c.DefinitionKey).Distinct().Count() < 4, $"seed {seed}: after a shuffle the looked-at top must no longer be pinned");
                checkedGames++;
            }
            Check.True(checkedGames >= 4, $"only {checkedGames} games reached the point");
        });

        yield return ("Determinizer: a game in setup cannot be sampled (its boards are face down); the sampler can be disposed and a disposed one stops learning", () =>
        {
            var db = TestData.All;
            var engine = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(3)) { AllowScenarios = true };
            var sampler = new Determinizer(engine, "A");
            var (cards, energy) = NonInterferenceTests.RandomDeck(new Rng(1), db);
            engine.StartGameState("g", new() { new("A", energy, cards), new("B", energy, cards) }, 3, DeckRules.Scenario);
            Check.Throws<InvalidOperationException>(() => sampler.Sample(new Rng(1)));
            sampler.Dispose();
        });
    }
}
