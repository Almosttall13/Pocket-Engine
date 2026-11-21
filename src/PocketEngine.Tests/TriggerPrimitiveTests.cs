using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The effect primitives behind the triggered abilities (docs/examples/trigger-primitives.json): EvolveFromDeck, Search / SearchRandom reading the discard pile, a random Energy for
/// MoveEnergy, and the cards that needed no new primitive (reveal a hand, shuffle it away and draw by points). Each is played through the real engine from real JSON cards.
/// </summary>
public static class TriggerPrimitiveTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "trigger-primitives.json")));

    private static CardInstance Make(World w, string owner, string name) => new(w.Db.All().First(d => d.Name == name).Key, owner);
    private static CardInstance Place(World w, string name, string zone)
    {
        var c = Make(w, "p1", name);
        if (zone == "active") w.P1.Active = c; else if (zone == "bench") w.P1.Bench.Add(c); else if (zone == "hand") w.P1.Hand.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static CardInstance Give(World w, string owner, string name, string zone)
    {
        var c = Make(w, owner, name);
        var p = w.S.Player(owner);
        (zone switch { "deck" => p.Deck, "discard" => p.Discard, _ => p.Hand }).Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static string NameOf(World w, CardInstance c) => w.Db.Get(c.DefinitionKey).Name;
    private static PlayerAction Answer(World w, string option) => new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, option));
    private static PlayerAction PickPokemon(World w, CardInstance pick) => new SubmitChoiceAction("p1", new ChoiceResponse { ContextId = w.S.PendingChoice!.ContextId, Selected = new List<Candidate> { new(CandidateIds.Pokemon(pick.InstanceId)) } });
    /// <summary>Answers a card choice: a deck/discard search asks for instance ids; a hand discard goes through the targeting pipeline and asks for candidates.</summary>
    private static PlayerAction PickCard(World w, CardInstance pick) => w.S.PendingChoice!.Kind == "instance"
        ? new SubmitChoiceAction("p1", ChoiceResponse.ForInstances(w.S.PendingChoice.ContextId, new[] { pick.InstanceId }))
        : new SubmitChoiceAction("p1", new ChoiceResponse { ContextId = w.S.PendingChoice.ContextId, Selected = new List<Candidate> { new(CandidateIds.Card(pick.InstanceId)) } });

    /// <summary>Plays `evolution` from hand onto `basic` and accepts the offer.</summary>
    private static void EvolveAndAccept(World w, CardInstance basic, CardInstance evolution)
    {
        w.Engine.Act(new EvolvePokemonAction("p1", basic.InstanceId, evolution.InstanceId));
        w.Engine.Act(Answer(w, RulesEngine.ConfirmYes));
    }

    public static void RegisterAll()
    {
        Test("trigger primitives: the example file loads", () => { Table(); });

        // ------------------------------------------------------------------ EvolveFromDeck
        Test("EvolveFromDeck (Caterpie): the ability puts a random matching evolution from the deck onto the Pokemon, keeping damage and Energy", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            var seed = Place(w, "Seedling", "active"); seed.Damage = 20; seed.AttachedEnergy.Add("grass");
            var sapling = Give(w, "p1", "Sapling", "deck"); Give(w, "p1", "Treeling", "deck"); Give(w, "p1", "Fire Pup", "deck");
            int deckBefore = w.P1.Deck.Count;
            w.Engine.Act(new UseAbilityAction("p1", seed.InstanceId, "go"));
            Assert.Equal("Sapling", NameOf(w, seed), "it evolved");
            Assert.Equal(20, seed.Damage, "damage stays"); Assert.Equal(1, seed.AttachedEnergy.Count, "Energy stays");
            Assert.True(!w.P1.Deck.Contains(sapling), "the card left the deck");
            Assert.Equal(deckBefore - 1, w.P1.Deck.Count, "nothing else left the deck");
            Assert.Equal(1, w.Log("PokemonEvolved").Count(e => e.Data is PocketEngine.Events.PokemonEvolved { FromEffect: true }), "reported as an effect's evolution");
            Assert.Equal(w.S.TurnNumber, seed.TurnEvolved, "it counts as having evolved this turn");
        });

        Test("EvolveFromDeck: the first-turn and just-played rules do not apply to an effect, but a card that does not evolve from it is never taken", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            var seed = Place(w, "Seedling", "active"); seed.TurnPlayed = w.S.TurnNumber; w.P1.TurnsTaken = 1;
            Give(w, "p1", "Treeling", "deck"); // evolves from Sapling, not Seedling
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", seed.InstanceId, "go")));
            Give(w, "p1", "Sapling", "deck");
            w.Engine.Act(new UseAbilityAction("p1", seed.InstanceId, "go"));
            Assert.Equal("Sapling", NameOf(w, seed), "evolved the turn it was played, on the player's first turn");
        });

        Test("EvolveFromDeck (Quick-Grow Extract): the chosen Grass Pokemon evolves into a random Grass card from the deck", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            var seed = Place(w, "Seedling", "bench"); var sapling = Place(w, "Sapling", "active"); Place(w, "Fire Cub", "bench");
            var tonic = Place(w, "Growth Tonic", "hand");
            var treeling = Give(w, "p1", "Treeling", "deck"); Give(w, "p1", "Fire Pup", "deck");
            w.Engine.Act(new PlayTrainerAction("p1", tonic.InstanceId));
            Assert.True(w.S.PendingChoice is { Kind: "select" }, "which Grass Pokemon?");
            Assert.Equal(2, w.S.PendingChoice!.Candidates!.Count, "only the two Grass Pokemon are offered");
            w.Engine.Act(PickPokemon(w, sapling));
            Assert.Equal("Treeling", NameOf(w, sapling), "the Stage 1 became its Stage 2");
            Assert.True(!w.P1.Deck.Contains(treeling), "from the deck");
            Assert.Equal("Seedling", NameOf(w, seed), "the other Pokemon did not change");
        });

        Test("EvolveFromDeck: with no matching card it does nothing, and Count is 0", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            var a = Place(w, "Seedling", "bench"); var b = Place(w, "Seedling", "active");
            var tonic = Place(w, "Growth Tonic", "hand"); Give(w, "p1", "Fire Pup", "deck");
            // (the card is not playable at all when nothing could evolve - the loader's CanResolve)
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", tonic.InstanceId)));
            Assert.Equal("Seedling", NameOf(w, a)); Assert.Equal("Seedling", NameOf(w, b));
        });

        // ------------------------------------------------------------------ MoveEnergy / EnergyDiscard: a random Energy
        Test("MoveEnergy random (Team Rocket's Raticate ex): one Energy from the opponent's Active goes to this Pokemon, picked by the engine", () =>
        {
            var w = Table();
            var foe = w.Put("p2", "Fire", "active", "fire", "water", "grass");
            var scout = Place(w, "Rat Scout", "active"); var boss = Give(w, "p1", "Rat Boss", "hand");
            EvolveAndAccept(w, scout, boss);
            Assert.True(w.S.PendingChoice == null, "the engine picked: no question");
            Assert.Equal(2, foe.AttachedEnergy.Count, "one Energy left the opponent's Active");
            Assert.Equal(1, scout.AttachedEnergy.Count, "and arrived on this Pokemon");
        });

        Test("EnergyDiscard random (Crawdaunt): one Energy from the opponent's Active is discarded to its owner's Energy Discard Pile", () =>
        {
            var w = Table();
            var foe = w.Put("p2", "Fire", "active", "fire", "water");
            var scout = Place(w, "Crab Scout", "active"); var boss = Give(w, "p1", "Crab Boss", "hand");
            EvolveAndAccept(w, scout, boss);
            Assert.Equal(1, foe.AttachedEnergy.Count); Assert.Equal(1, w.P2.EnergyDiscard.Count);
        });

        // ------------------------------------------------------------------ Search / SearchRandom from the discard pile
        Test("Search from the discard pile (Delcatty): choose a Supporter from your discard pile; it goes to your hand and nothing is shuffled", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            var scout = Place(w, "Cat Scout", "active"); var medic = Give(w, "p1", "Cat Medic", "hand");
            var h1 = Give(w, "p1", "Helper", "discard"); var h2 = Give(w, "p1", "Helper", "discard"); Give(w, "p1", "Rusty Cape", "discard");
            Give(w, "p1", "Fire Cub", "deck");
            var shuffles = w.Log("DeckShuffled").Count();
            EvolveAndAccept(w, scout, medic);
            Assert.True(w.S.PendingChoice != null, "two Supporters to choose from");
            Assert.True(!w.S.PendingChoice!.Options.Contains(w.P1.Discard.First(c => NameOf(w, c) == "Rusty Cape").InstanceId), "the Tool is not offered");
            w.Engine.Act(PickCard(w, h2));
            Assert.True(w.P1.Hand.Contains(h2) && !w.P1.Discard.Contains(h2), "the chosen Supporter moved to the hand");
            Assert.True(w.P1.Discard.Contains(h1), "the other stayed");
            Assert.Equal(shuffles, w.Log("DeckShuffled").Count(), "a discard pile is not a deck: no shuffle");
        });

        Test("SearchRandom from the discard pile (Galarian Perrserker): two random Pokemon Tools go to your hand", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            var scout = Place(w, "Cat Scout", "active"); var smith = Give(w, "p1", "Cat Smith", "hand");
            for (var i = 0; i < 3; i++) Give(w, "p1", "Rusty Cape", "discard");
            Give(w, "p1", "Helper", "discard");
            EvolveAndAccept(w, scout, smith);
            Assert.Equal(2, w.P1.Hand.Count(c => NameOf(w, c) == "Rusty Cape"), "two Tools in hand");
            Assert.Equal(1, w.P1.Discard.Count(c => NameOf(w, c) == "Rusty Cape"), "one left in the pile");
            Assert.Equal(1, w.P1.Discard.Count(c => NameOf(w, c) == "Helper"), "the Supporter was not a candidate");
        });

        Test("Search from the discard pile: a source the engine does not know is refused at load", () =>
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path, """{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "weakness": "water", "retreatCost": 1, "attacks": [], "abilities": [ { "id": "go", "name": { "en": "Go" }, "effects": [ { "type": "Search", "source": "bench", "destination": "hand" } ], "text": { "en": "x" } } ] } } ] }""");
            string? refusal = null;
            try { new CardDatabase().LoadSetFile(path); } catch (Exception ex) { refusal = ex.Message; } finally { File.Delete(path); }
            Assert.True(refusal != null && refusal.Contains("'deck'") && refusal.Contains("discard"), "refused with a pointer to the right words: " + refusal);
        });

        // ------------------------------------------------------------------ cards that needed no new primitive
        Test("shuffle the opponent's hand away and draw by points (Polteageist): they redraw one card per point they still need", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            w.P2.Points = 1; // 3 to win: 2 still needed
            for (var i = 0; i < 4; i++) Give(w, "p2", "Fire Cub", "hand");
            for (var i = 0; i < 5; i++) Give(w, "p2", "Fire Cub", "deck");
            int deckBefore = w.P2.Deck.Count;
            var scout = Place(w, "Tea Scout", "active"); var pot = Give(w, "p1", "Tea Pot", "hand");
            EvolveAndAccept(w, scout, pot);
            Assert.Equal(2, w.P2.Hand.Count, "drew 2 (points still needed)");
            Assert.Equal(deckBefore + 4 - 2, w.P2.Deck.Count, "the 4 shuffled in, 2 drawn back out");
        });

        Test("reveal the opponent's hand (Misdreavus): the hand is shown to the player and nothing moves", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            Give(w, "p2", "Helper", "hand"); Give(w, "p2", "Fire Cub", "hand");
            var scout = Place(w, "Peek Scout", "active"); var ghost = Give(w, "p1", "Peek Ghost", "hand");
            EvolveAndAccept(w, scout, ghost);
            Assert.Equal(1, w.Log("HandRevealed").Count(), "revealed once"); Assert.Equal(2, w.P2.Hand.Count, "nothing moved");
        });

        Test("reveal then discard a chosen Supporter (Absol): the controller picks among the Supporters found there", () =>
        {
            var w = Table(); w.Put("p2", "Fire", "active");
            var s1 = Give(w, "p2", "Helper", "hand"); Give(w, "p2", "Helper", "hand"); var cub = Give(w, "p2", "Fire Cub", "hand");
            var scout = Place(w, "Peek Scout", "active"); var fang = Give(w, "p1", "Peek Fang", "hand");
            EvolveAndAccept(w, scout, fang);
            Assert.True(w.S.PendingChoice != null, "which Supporter?");
            Assert.True(!w.S.PendingChoice!.Options.Contains(cub.InstanceId), "only Supporters are offered");
            w.Engine.Act(PickCard(w, s1));
            Assert.True(w.P2.Discard.Contains(s1), "discarded"); Assert.Equal(2, w.P2.Hand.Count);
        });
    }
}
