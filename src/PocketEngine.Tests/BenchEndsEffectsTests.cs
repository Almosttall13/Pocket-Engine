using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>Issue 120: moving from the Active Spot to the Bench ends every effect on a Pokemon, whichever way it moved.</summary>
public static class BenchEndsEffectsTests
{
    private const string Deoxys = "C1:C1-062", Sabrina = "A1:A1-225";

    private static void Turn(World w, string player) { w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; }

    private static (World w, CardInstance deoxys, CardInstance other) Table()
    {
        var w = NewWorld(db => db.Add(Mon("Wall", "colorless", 2000)));
        var deoxys = Real(w, "p1", Deoxys, "active", "psychic", "psychic", "colorless");
        var other = w.Put("p1", "Wall", "bench"); other.AttachedEnergy.AddRange(new[] { "fire", "fire", "fire" });
        w.Put("p2", "Wall", "active"); w.Put("p2", "Wall", "bench");
        for (int i = 0; i < 6; i++) { w.Put("p1", "Wall", "deck"); w.Put("p2", "Wall", "deck"); }
        return (w, deoxys, other);
    }

    private static void Settle(World w) { for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First()); }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Issue 120: Deoxys' Psycho Boost is back to 100 after Sabrina sends it to the Bench and it returns; without the switch it does 50", () =>
        {
            foreach (bool switched in new[] { true, false })
            {
                var (w, deoxys, other) = Table();
                Turn(w, "p1");
                w.Engine.Act(new AttackAction("p1", "psycho-boost"));
                Check.Eq(1, deoxys.OutgoingDamageModifiers.Count); Check.Eq("p2", w.S.ActivePlayerId);
                if (switched)
                {
                    var sabrina = Real(w, "p2", Sabrina, "hand"); w.Engine.RebaselineInvariants();
                    int from = w.Events.Count;
                    w.Engine.Act(new PlayTrainerAction("p2", sabrina.InstanceId)); Settle(w);
                    Check.Eq(other.InstanceId, w.P1.Active!.InstanceId); Check.Eq(0, deoxys.OutgoingDamageModifiers.Count);
                    Check.Eq(1, w.Events.GetLog().Skip(from).Select(e => e.Data).OfType<EffectsEnded>().Single().Count);
                }
                w.Engine.Act(new EndTurnAction("p2")); Settle(w);
                if (switched)
                {
                    int cost = w.Db.Get(other.DefinitionKey).InPlayPokemon!.RetreatCost;
                    w.Engine.Act(new RetreatAction("p1", deoxys.InstanceId, Enumerable.Repeat("fire", cost).ToList()));
                }
                int before = w.P2.Active!.Damage;
                w.Engine.Act(new AttackAction("p1", "psycho-boost"));
                Check.Eq(switched ? 100 : 50, w.P2.Active!.Damage - before, switched ? "the debuff ended on the Bench" : "the debuff applies while it stays Active");
            }
        });

        yield return ("Issue 120: a Retreat ends the effects too, only the retreating Pokemon's own, and says nothing when there were none", () =>
        {
            var (w, deoxys, other) = Table();
            int now = w.S.TurnNumber;
            deoxys.IncomingDamageModifiers.Add(new ModifierTag { Amount = 20, ValidAtTurnNumber = now });
            other.IncomingDamageModifiers.Add(new ModifierTag { Amount = 20, ValidAtTurnNumber = now });
            w.P1.TeamOutgoingDamageModifiers.Add(new ModifierTag { Amount = 10, ValidAtTurnNumber = now }); // Giovanni
            Turn(w, "p1");
            w.Engine.Act(new RetreatAction("p1", other.InstanceId, new List<string> { "colorless" }));
            Check.Eq(0, deoxys.IncomingDamageModifiers.Count); Check.Eq(1, other.IncomingDamageModifiers.Count, "the Pokemon coming up keeps its own");
            Check.Eq(1, w.P1.TeamOutgoingDamageModifiers.Count, "an effect on the whole side stays");
            Check.Eq(1, w.Log("EffectsEnded").Count());

            var (w2, _, other2) = Table(); Turn(w2, "p1");
            w2.Engine.Act(new RetreatAction("p1", other2.InstanceId, new List<string> { "colorless" }));
            Check.Eq(0, w2.Log("EffectsEnded").Count());
        });

        yield return ("Issue 120: Hala's protection is for the player's Hariyama wherever they stand, so a move to the Bench keeps it", () =>
        {
            var (w, _, other) = Table();
            var hariyama = w.P1.Active!; // stands in for a Pokemon Hala names: the Reaction is the card's own
            var effect = w.Db.Get(w.Db.All().First(d => d.Id == "B1-222").Key).Trainer!.Effects.First(e => e.Type == "Reaction");
            hariyama.Reactions.Add(new ReactionTag { Effect = effect, Lifetime = new ModifierTag { Amount = 0, ValidAtTurnNumber = w.S.TurnNumber + 1 } });
            Turn(w, "p1");
            w.Engine.Act(new RetreatAction("p1", other.InstanceId, new List<string> { "colorless" }));
            Check.Eq(1, hariyama.Reactions.Count);
        });
    }
}
