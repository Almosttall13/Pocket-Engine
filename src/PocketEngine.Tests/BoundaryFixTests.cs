using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Fixes at the engine's edges, each pinned by the situation that exposed it:
///   - a Search "for up to n cards" answered with none asked the same question again for ever
///   - the read-only view handed out the live Stadium object, so a client could change the game through it
///   - an event listener could call back into the engine (act, start, save, load) in the middle of an action
///   - a Knocked Out evolved Pokemon went to the discard pile as one merged card instead of the cards it is made of
/// </summary>
public static class BoundaryFixTests
{
    private static AttackDefinition Atk(string id, params EffectData[] effects) => new() { Id = id, Cost = new(), Damage = null, Effects = effects.ToList() };

    private static CardDefinition Stage1(string name, string from) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = 120, Stage = PokemonStage.Stage1, EvolvesFrom = from, Types = new() { "water" } },
    };

    private static void Stock(World w)
    {
        foreach (var p in new[] { "p1", "p2" }) for (int i = 0; i < 4; i++) w.Put(p, "Fire", "deck");
    }

    public static IEnumerable<(string, Action)> All()
    {
        // ------------------------------------------------------------------ a Search for "up to n" answered with none
        yield return ("search: 'up to 2 cards' answered with NO cards takes nothing and is over - it is not asked again", () =>
        {
            var w = new World(db => db.Add(TrainerCard("Finder", E("Search", count: 2, destination: "hand"))));
            var finder = w.Put("p1", "Finder", "hand"); w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active");
            w.P1.Deck.Clear(); // (the fixture's dealt deck) - the deck is exactly these three
            for (int i = 0; i < 3; i++) w.Put("p1", "Grass", "deck");
            w.Engine.Act(new PlayTrainerAction("p1", finder.InstanceId));
            var pending = w.S.PendingChoice!;
            Check.Eq(0, pending.MinCount, "'up to': none is a legal answer");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstances(pending.ContextId, Array.Empty<string>())));
            Check.True(w.S.PendingChoice == null, "the Search is over (it used to raise the same question again)");
            Check.Eq(0, w.P1.Hand.Count, "nothing taken, and the Trainer is in the discard pile");
            Check.Eq(3, w.P1.Deck.Count);
            Check.True(w.P1.Discard.Any(c => c.InstanceId == finder.InstanceId));
            Check.Eq(1, w.Log("SearchResolved").Count());
        });

        yield return ("search: answered with some cards still takes them (the 'none' answer changes nothing else)", () =>
        {
            var w = new World(db => db.Add(TrainerCard("Finder", E("Search", count: 2, destination: "hand"))));
            var finder = w.Put("p1", "Finder", "hand"); w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active");
            var cards = Enumerable.Range(0, 3).Select(_ => w.Put("p1", "Grass", "deck")).ToList();
            w.Engine.Act(new PlayTrainerAction("p1", finder.InstanceId));
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstances(w.S.PendingChoice!.ContextId, new[] { cards[2].InstanceId })));
            Check.True(w.S.PendingChoice == null);
            Check.Seq(new[] { cards[2].InstanceId }, w.P1.Hand.Select(c => c.InstanceId));
        });

        // ------------------------------------------------------------------ the view's Stadium is a copy
        yield return ("view: the Stadium in a view is a copy - changing it does not change the game, and later changes to the game do not change the view", () =>
        {
            var w = new World(db => db.Add(new CardDefinition { Id = "Arena", Name = "Arena", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Stadium, Effects = new() } }));
            w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active");
            w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "ci-arena", OwnerId = "p1", DefinitionKey = K("Arena") };
            w.Engine.RebaselineInvariants();
            var view = w.Engine.ViewFor("p1");
            Check.False(ReferenceEquals(view.Stadium, w.S.StadiumInPlay));
            if (view.Stadium!.AbilityUsedOnTurn is Dictionary<string, int> writable) writable["p1"] = 99; // a client that casts and writes...
            Check.True(w.S.StadiumInPlay.AbilityUsedOnTurn == null, "...changes nothing in the game");
            w.S.StadiumInPlay.AbilityUsedOnTurn = new() { ["p2"] = 3 };
            Check.False(view.Stadium.AbilityUsedOnTurn.ContainsKey("p2"), "a view is a snapshot");
            Check.Eq(3, w.Engine.ViewFor("p1").Stadium!.AbilityUsedOnTurn["p2"], "a new view shows the new state");
        });

        // ------------------------------------------------------------------ event listeners may not call back in
        yield return ("re-entrancy: a listener that tries to act in the middle of an action is refused; the action it interrupted carries on normally", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active"); Stock(w);
            Exception? refused = null;
            using (w.Events.On("TurnStarted", _ =>
            {
                try { w.Engine.PerformAction(new EndTurnAction("p2")); } catch (Exception ex) { refused = ex; }
            }))
            {
                w.Engine.Act(new EndTurnAction("p1"));
            }
            Check.True(refused is InvalidOperationException, $"refused as a misuse, not accepted mid-turn (got {refused?.GetType().Name ?? "nothing"})");
            Check.False(w.Engine.IsFaulted);
            Check.Eq("p2", w.S.ActivePlayerId); Check.Eq(TurnPhase.Action, w.S.Phase);
            Check.Eq(1, w.P2.Hand.Count, "p2's turn started properly: it drew its card");
        });

        yield return ("re-entrancy: Save and Load from a listener mid-action are refused; after the action both work", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", E("Damage", "defendingActive", amount: 10)) })));
            w.Put("p1", "Biter", "active"); w.Put("p2", "Big", "active"); Stock(w);
            var good = w.Engine.Save();
            Exception? saveRefused = null, loadRefused = null;
            using (w.Events.On("DamageApplied", _ =>
            {
                try { w.Engine.Save(); } catch (Exception ex) { saveRefused = ex; }
                try { w.Engine.Load(good); } catch (Exception ex) { loadRefused = ex; }
            }))
            {
                w.Engine.Act(new AttackAction("p1", "bite"));
            }
            Check.True(saveRefused is InvalidOperationException, "a save of a half-done attack would load stuck");
            Check.True(loadRefused is InvalidOperationException, "a load would replace the game under the running action");
            Check.False(w.Engine.IsFaulted);
            Check.Eq("p2", w.S.ActivePlayerId, "the attack finished and the turn passed");
            var after = w.Engine.Save(); // allowed now
            w.Engine.Load(after);
            Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("re-entrancy: listeners may still READ during an action (views, legal actions, would-admit)", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active"); Stock(w);
            int reads = 0;
            using (w.Events.On("TurnStarted", e =>
            {
                _ = w.Engine.ViewFor(null); _ = w.Engine.GenerateLegalActions("p2"); _ = w.Engine.WouldAdmit(new EndTurnAction("p2"), out _); reads++;
            }))
            {
                w.Engine.Act(new EndTurnAction("p1"));
            }
            Check.Eq(1, reads); Check.False(w.Engine.IsFaulted);
        });

        // ------------------------------------------------------------------ an evolved Pokemon is discarded as separate cards
        yield return ("knockout: an evolved Pokemon goes to the discard pile as the separate cards it is made of; the event names what it was", () =>
        {
            var w = new World(db => { db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", E("Damage", "defendingActive", amount: 999)) })); db.Add(Stage1("Wave", "Water")); });
            w.Put("p1", "Biter", "active"); Stock(w);
            var mon = w.Put("p2", "Water", "active"); var top = new CardInstance(K("Wave"), "p2"); mon.Evolve(top);
            w.Put("p2", "Grass", "bench"); w.Engine.RebaselineInvariants();
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "bite"));
            var discard = w.P2.Discard;
            Check.Eq(2, discard.Count, "a Water and a Wave, not one 'Wave' with a Water inside");
            Check.True(discard.Any(c => c.InstanceId == mon.InstanceId && c.DefinitionKey == K("Water")), "the Basic keeps the Pokemon's id");
            Check.True(discard.Any(c => c.InstanceId == top.InstanceId && c.DefinitionKey == K("Wave")), "the evolution card keeps its own id");
            Check.True(discard.All(c => c.Under.Count == 0 && c.Damage == 0));
            var ko = w.Events.GetLog().Skip(from).Select(e => e.Data).OfType<PokemonKnockedOut>().Single();
            Check.Eq(K("Wave"), ko.DefinitionKey, "the event says it was the Wave that was Knocked Out");
            Check.Eq(1, w.P1.Points);
        });

        yield return ("knockout: a Pokemon that never evolved goes to the discard pile as itself", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", E("Damage", "defendingActive", amount: 999)) })));
            w.Put("p1", "Biter", "active"); Stock(w);
            var mon = w.Put("p2", "Water", "active"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.Eq(1, w.P2.Discard.Count); Check.True(ReferenceEquals(mon, w.P2.Discard[0]));
        });
    }
}
