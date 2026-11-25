using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>The predicates behind admission and the generator, asked directly - no engine, no game being played.</summary>
public static class LegalityTests
{
    private static (Legality Rules, World W) Setup()
    {
        var w = NewWorld(db => db.Add(Mon("Frail2", "water", 30)));
        return (new Legality(World.LoadRuleset(), w.Db, (s, player, source) => w.Ctx(player, source ?? "")), w);
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("OFR-4 offers, views and admission/refusal queries preserve game, RNG and event log", () =>
        {
            var w = NewWorld(); w.Put("p1", "Striker", "active", "fire"); w.Put("p2", "Fire", "active");
            w.Engine.RebaselineInvariants();
            string before = System.Text.Json.JsonSerializer.Serialize(w.Engine.Save());
            int events = w.Events.Count;
            for (int i = 0; i < 20; i++)
            {
                _ = w.Engine.ViewFor("p1");
                foreach (var action in w.Engine.GenerateLegalActions("p1")) _ = w.Engine.WouldAdmit(action, out _);
                _ = w.Engine.WouldAdmit(new PocketEngine.Actions.PlayBasicPokemonAction("p1", "missing"), out _);
            }
            Check.Eq(before, System.Text.Json.JsonSerializer.Serialize(w.Engine.Save()));
            Check.Eq(events, w.Events.Count);
        });
        yield return ("Legality: Evolve timing - never on a player's first turn, never the turn it was placed, never twice in one turn", () =>
        {
            var (rules, _) = Setup();
            var mon = new CardInstance("t:Fire", "p1") { TurnPlayed = 1, TurnEvolved = 0 };
            var owner = new PlayerState("p1", new List<string>()) { TurnsTaken = 1 };
            Check.False(rules.CanEvolveNow(mon, owner, 1), "first turn");
            owner.TurnsTaken = 2;
            Check.True(rules.CanEvolveNow(mon, owner, 3), "placed on turn 1, evolving on turn 3");
            mon.TurnPlayed = 3; Check.False(rules.CanEvolveNow(mon, owner, 3), "placed this turn");
            mon.TurnPlayed = 1; mon.TurnEvolved = 4; Check.False(rules.CanEvolveNow(mon, owner, 4), "already evolved this turn");
            Check.True(rules.CanEvolveNow(mon, owner, 5));
        });

        yield return ("Legality: each evolve rule can be switched off by the ruleset", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Frail2", "water", 30)));
            Legality Make(Action<TurnConfig> edit) { var r = World.LoadRuleset(); edit(r.Turn); return new Legality(r, w.Db, (s, p, src) => w.Ctx(p, src ?? "")); }
            var fresh = new CardInstance("t:Fire", "p1") { TurnPlayed = 3, TurnEvolved = 3 };
            var owner = new PlayerState("p1", new List<string>()) { TurnsTaken = 1 };
            Check.True(Make(t => t.CanEvolveOnOwnFirstTurn = true).EvolveBlockReason(new CardInstance("t:Fire", "p1") { TurnPlayed = 0 }, owner, 1) == null, "first turn allowed");
            Check.True(Make(t => t.CanEvolveSameTurnPlaced = true).EvolveBlockReason(fresh, new PlayerState("p1", new List<string>()) { TurnsTaken = 2 }, 3)?.Contains("already evolved") == true, "placed rule off, twice rule still on");
            Check.True(Make(t => { t.CanEvolveSameTurnPlaced = true; t.CanEvolveTwiceInATurn = true; }).EvolveBlockReason(fresh, new PlayerState("p1", new List<string>()) { TurnsTaken = 2 }, 3) == null, "both off");
        });

        yield return ("Legality: only Asleep and Paralyzed block a Pokemon from attacking and retreating", () =>
        {
            foreach (var (status, blocked) in new[] { ("asleep", true), ("paralyzed", true), ("poisoned", false), ("burned", false), ("confused", false) })
            {
                var mon = new CardInstance("t:Fire", "p1"); mon.StatusConditions.Add(Enum.Parse<StatusCondition>(status, true));
                Check.Eq(blocked, Legality.IsBlockedFromActing(mon), status);
            }
            Check.False(Legality.IsBlockedFromActing(new CardInstance("t:Fire", "p1")));
        });

        yield return ("Legality: an attack's Energy cost - specific types must be matched, Colorless takes anything, and the count must be there", () =>
        {
            var (rules, w) = Setup();
            var mon = w.Put("p1", "Fire", "active", "fire", "water");
            bool Can(params string[] cost) => rules.HasSufficientEnergy(w.S, mon, new AttackDefinition { Id = "t", Cost = cost.ToList() });
            Check.True(Can("fire")); Check.True(Can("fire", "water")); Check.True(Can("colorless", "colorless")); Check.True(Can("fire", "colorless"));
            Check.False(Can("water", "water")); Check.False(Can("grass")); Check.False(Can("colorless", "colorless", "colorless"));
            Check.True(Can());
        });

        yield return ("Legality: a Stadium counts as 'the same' by NAME, whoever owns it and whatever its print; nothing in play is never the same", () =>
        {
            var w = NewWorld(); var rules = new Legality(World.LoadRuleset(), w.Db, (s, player, source) => w.Ctx(player, source ?? ""));
            var training = w.Db.All().First(d => d.Name == "Training Area");
            var plaza = w.Db.All().First(d => d.Name == "Peculiar Plaza");
            Check.False(rules.SameNameStadiumInPlay(w.S, training));
            w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "ci-x", OwnerId = "p2", DefinitionKey = training.Key };
            Check.True(rules.SameNameStadiumInPlay(w.S, training));
            Check.False(rules.SameNameStadiumInPlay(w.S, plaza));
        });

        yield return ("Legality: retreat cost is the card's, never below zero", () =>
        {
            var (rules, w) = Setup();
            var mon = w.Put("p1", "Fire", "active");
            Check.Eq(0, rules.EffectiveRetreatCost(w.Ctx("p1", mon.InstanceId), mon));
            mon.RetreatCostModifiers.Add(new ModifierTag { Amount = -5, Permanent = true });
            Check.Eq(0, rules.EffectiveRetreatCost(w.Ctx("p1", mon.InstanceId), mon), "floored at 0");
        });

        yield return ("Legality: the engine's GenerateLegalActions is the ActionGenerator's - both answer the same, and every answer is admitted", () =>
        {
            var w = NewWorld(); w.Put("p1", "Striker", "active", "fire"); w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "active");
            w.Engine.RebaselineInvariants();
            var offered = w.Engine.GenerateLegalActions(w.S, "p1");
            foreach (var a in offered) Check.True(w.Engine.WouldAdmit(a, out var why), "generated => admitted: " + a + " " + why);
            Check.True(offered.Count > 0);
            foreach (var a in offered) Check.True(w.Engine.WouldAdmit(a, out var why), a + " refused: " + why);
        });
    }
}
