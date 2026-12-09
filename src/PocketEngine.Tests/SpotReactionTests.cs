using PocketEngine.Actions;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// A Reaction left on a SPOT (`anchor: "spot"`), not on a Pokemon: "Choose a spot from among your opponent's Active Spot and Bench. At the end of your opponent's next turn, do 70 damage to
/// (Knock Out) the Pokemon in the spot you chose" (Meowscarada ex B2a-003, Armaldo B4-082; register row U21). The REAL card files (review-needed) played through the real engine.
/// </summary>
public static class SpotReactionTests
{
    private const string Meowscarada = "B2a:B2a-003", Armaldo = "B4:B4-082";

    private sealed class Table
    {
        public World W = null!; public CardInstance Me = null!, FoeActive = null!, FoeBench1 = null!, FoeBench2 = null!;
    }

    /// <summary>`attacker` (a real card) Active for p1 with plenty of Energy; p2 has an Active and two Benched Dummies; decks to draw from; p1 to act.</summary>
    private static Table Board(string attacker, params string[] energy)
    {
        var t = new Table();
        t.W = NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 500)));
        t.Me = Real(t.W, "p1", attacker, "active", energy);
        Real(t.W, "p1", "t:Dummy", "bench");
        t.FoeActive = Real(t.W, "p2", "t:Dummy", "active");
        t.FoeBench1 = Real(t.W, "p2", "t:Dummy", "bench");
        t.FoeBench2 = Real(t.W, "p2", "t:Dummy", "bench");
        for (int i = 0; i < 5; i++) { Real(t.W, "p1", "t:Dummy", "deck"); Real(t.W, "p2", "t:Dummy", "deck"); }
        t.W.Engine.RebaselineInvariants();
        t.W.S.ActivePlayerId = "p1"; t.W.S.Phase = TurnPhase.Action;
        return t;
    }

    /// <summary>p1 uses `attack` and picks `spot` (the Pokemon in it now).</summary>
    private static void Mark(Table t, string attack, CardInstance spot)
    {
        t.W.Engine.Act(new AttackAction("p1", attack));
        Check.True(t.W.S.PendingChoice != null, "the attack asks which spot");
        var offered = t.W.S.PendingChoice!.Candidates.Select(c => c.Id).ToList();
        Check.Eq(3, offered.Count, "the opponent's Active Spot and both Bench spots are offered");
        t.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(t.W.S.PendingChoice!.ContextId, spot.InstanceId)));
    }

    private static void EndTurn(Table t, string player) => t.W.Engine.Act(new EndTurnAction(player));

    public static void RegisterAll()
    {
        Test("spot reaction: Meowscarada ex's Flower Trick does 70 to the Pokemon in the chosen Bench spot at the end of the opponent's next turn, and not before", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeBench1);
            Check.Eq(0, t.FoeBench1.Damage, "nothing happens when the attack is used");
            Check.Eq(1, t.W.P2.SpotReactions.Count, "the reaction is on p2's spot");
            Check.Eq("bench 1", t.W.P2.SpotReactions[0].SpotName);
            Check.Eq(1, t.W.Log("SpotMarked").Count(), "the chosen spot is announced");
            // p1's attack ended p1's turn: the end of THAT turn is not the end of the opponent's next turn.
            Check.Eq(0, t.FoeBench1.Damage, "not at the end of the attacker's own turn");
            Check.Eq("p2", t.W.S.ActivePlayerId);
            EndTurn(t, "p2");
            Check.Eq(70, t.FoeBench1.Damage, "70 at the end of the opponent's next turn");
            Check.Eq(0, t.FoeActive.Damage); Check.Eq(0, t.FoeBench2.Damage);
            Check.Eq(0, t.W.P2.SpotReactions.Count(r => !r.Lifetime.IsExpired(t.W.S.TurnNumber)), "used up");
            EndTurn(t, "p1"); EndTurn(t, "p2");
            Check.Eq(70, t.FoeBench1.Damage, "once only");
            Check.Eq(0, t.W.P2.SpotReactions.Count, "the spent tag is dropped");
        });

        Test("spot reaction: it follows the SPOT, not the Pokemon - after a retreat the new Active takes the damage and the old one does not", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeActive);
            // p2 retreats its Active, bringing FoeBench1 in (the Dummy retreats for free).
            t.W.Engine.Act(new RetreatAction("p2", t.FoeBench1.InstanceId));
            Check.Eq(t.FoeBench1.InstanceId, t.W.P2.Active!.InstanceId);
            EndTurn(t, "p2");
            Check.Eq(70, t.FoeBench1.Damage, "the Pokemon in the Active Spot at the end of the turn is hit");
            Check.Eq(0, t.FoeActive.Damage, "the one that left the spot is not");
        });

        Test("spot reaction: an empty spot does nothing, and says so", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeBench2);
            t.W.P2.Bench.Remove(t.FoeBench2); t.W.P2.Hand.Add(t.FoeBench2); // as if bounced to the hand during p2's turn
            t.W.Engine.RebaselineInvariants();
            EndTurn(t, "p2");
            Check.Eq(0, t.FoeBench1.Damage + t.FoeActive.Damage + t.FoeBench2.Damage, "nobody is hit");
            var fired = t.W.Log("SpotReactionTriggered").Single();
            Check.True(fired.Data is SpotReactionTriggered { InstanceId: null }, "the event says the spot was empty");
        });

        Test("spot reaction: a Bench spot is a SLOT - when the Pokemon beside it leaves, the Pokemon in the marked slot is still the one hit", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeBench2);
            Check.Eq("bench 2", t.W.P2.SpotReactions[0].SpotName);
            t.W.P2.Bench.Remove(t.FoeBench1); t.W.P2.Hand.Add(t.FoeBench1); // slot 1 empties; the Bench does not close up
            t.W.Engine.RebaselineInvariants();
            EndTurn(t, "p2");
            Check.Eq(70, t.FoeBench2.Damage, "the Pokemon still in Bench slot 2 is hit");
            Check.Eq(0, t.FoeBench1.Damage + t.FoeActive.Damage);
        });

        Test("spot reaction: it outlives the Pokemon that left it (Meowscarada ex Knocked Out during the opponent's turn)", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeBench1);
            t.W.P1.Active!.Damage = 1000; // Knocked Out by the opponent's turn, as far as the reaction cares: remove it from play
            t.W.P1.Active = null; t.W.P1.Discard.Add(t.Me);
            t.W.P1.Active = t.W.P1.Bench[0]; t.W.P1.Bench.RemoveAt(0);
            t.Me.Damage = 0;
            t.W.Engine.RebaselineInvariants();
            EndTurn(t, "p2");
            Check.Eq(70, t.FoeBench1.Damage, "the damage still lands");
        });

        Test("spot reaction: Armaldo's Abyssal Drop discards all its Energy and Knocks Out the Pokemon in the chosen spot at the end of the opponent's next turn; the points are Armaldo's player's", () =>
        {
            var t = Board(Armaldo, "fighting", "fighting", "fire", "water");
            Mark(t, "abyssal-drop", t.FoeActive);
            Check.Eq(0, t.Me.AttachedEnergy.Count, "all Energy discarded");
            Check.True(t.W.P2.Active?.InstanceId == t.FoeActive.InstanceId, "still standing after the attack");
            int pointsBefore = t.W.P1.Points;
            EndTurn(t, "p2");
            Check.True(t.W.P2.Discard.Any(c => c.InstanceId == t.FoeActive.InstanceId), "Knocked Out at the end of the opponent's turn");
            Check.Eq(pointsBefore + 1, t.W.P1.Points, "p1 scores the Knockout");
        });

        Test("spot reaction: a game saved between the attack and its turn end loads with the marked spot, and the forked game keeps its own copy", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeBench1);
            var save = t.W.Engine.Save();
            Check.True(save.Contains("SpotReactions"), "the save carries the spot");
            var fork = t.W.Engine.Fork();
            t.W.P2.SpotReactions.Clear();
            Check.Eq(1, fork.State.Player("p2").SpotReactions.Count, "a fork does not share the list");
            t.W.Engine.Load(save);
            Check.Eq(1, t.W.P2.SpotReactions.Count, "loaded back");
            EndTurn(t, "p2");
            Check.Eq(70, t.W.P2.Bench[0].Damage, "and it still fires");
        });

        Test("spot reaction: a save whose spot tag is damaged (an unknown position) is refused, naming it", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeBench1);
            var save = t.W.Engine.Save();
            Check.True(save.Contains("\"Position\":\"bench\""), "the spot is saved as a position");
            var damaged = save.Replace("\"Position\":\"bench\"", "\"Position\":\"corner\"");
            string? error = null;
            try { t.W.Engine.Load(damaged); } catch (Exception ex) { error = ex.Message; }
            Check.True(error != null && error.Contains("spot reactions[0]") && error.Contains("corner"), "refused: " + (error ?? "it loaded"));
            Check.Eq(1, t.W.P2.SpotReactions.Count, "and the game is untouched");
        });

        Test("spot reaction: the opponent's view shows the marked spot as a standing effect on the player", () =>
        {
            var t = Board(Meowscarada, "grass");
            Mark(t, "flower-trick", t.FoeBench2);
            var view = GameView.Of(t.W.S, "p2");
            var effect = view.Players["p2"].StandingEffects.Single(e => e.Name == "Spot reaction");
            Check.Eq("bench 2", effect.Detail); Check.Eq(t.W.S.TurnNumber, effect.Turn);
        });

        Test("spot reaction: a game without one saves exactly as before (no SpotReactions field)", () =>
        {
            var t = Board(Meowscarada, "grass");
            Check.False(t.W.Engine.Save().Contains("SpotReactions"));
        });

        Test("spot reaction: the loader refuses the shapes that would not work", () =>
        {
            const string Pick = """{ "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";
            const string All = """{ "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "all" } } }""";
            const string Then = """[ { "type": "Damage", "amount": 70, "target": { "ref": "holder" } } ]""";
            string Spot(string extra, string target = Pick) => $$"""{ "type": "Reaction", "anchor": "spot", "target": {{target}}, "then": {{Then}} {{extra}} }""";
            void Refused(string effect, string expected)
            {
                string? error = null;
                try { LoadJson(PokemonJson("Probe", attackEffectsJson: effect)); } catch (Exception ex) { error = ex.Message; }
                Check.True(error != null && error.Contains(expected, StringComparison.OrdinalIgnoreCase), $"expected a refusal naming '{expected}', got: {error ?? "it loads"}");
            }
            LoadJson(PokemonJson("Fine", attackEffectsJson: Spot(""", "on": "endOfTurn", "duration": "opponentNextTurn" """))); // the card shape loads
            Refused(Spot(""", "on": "endOfTurn" """), "give it a `duration`");
            Refused(Spot(""", "on": "endOfTurn", "duration": "permanent" """), "give it a `duration`");
            Refused(Spot(""", "on": "damaged", "duration": "opponentNextTurn" """), "can only answer");
            Refused(Spot(""", "on": "endOfTurn", "duration": "opponentNextTurn", "binding": "team" """), "`binding` must be omitted");
            Refused(Spot(""", "on": "endOfTurn", "duration": "opponentNextTurn" """, All), "marks ONE spot");
            Refused("""{ "type": "Damage", "amount": 10, "anchor": "spot" }""", "anchor");
            Refused("""{ "type": "Reaction", "anchor": "corner", "on": "endOfTurn", "duration": "opponentNextTurn", "then": [ { "type": "Draw", "amount": 1 } ] }""", "corner");
            // A spot reaction runs between turns: it cannot ask anyone anything (the same rule as every timed Reaction).
            Refused(Spot(""", "on": "endOfTurn", "duration": "opponentNextTurn" """).Replace(Then, $$"""[ { "type": "Damage", "amount": 10, "target": {{Pick}} } ]"""), "Reaction's `then`");
        });
    }
}
