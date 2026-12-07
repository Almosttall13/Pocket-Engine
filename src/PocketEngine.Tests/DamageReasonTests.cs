using PocketEngine.Actions;
using DamageReason = PocketEngine.Model.DamageReason;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.World;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// `DamageApplied` says where a hit came from (`reason`) and, for an attack, what Weakness added to it (`weaknessBonus`, left out when Weakness did not apply).
/// Weakness is part of an attack's damage, not a reason of its own, so it is reported beside the reason on the one event rather than as a second one.
/// </summary>
public static class DamageReasonTests
{
    private const string BoundedField = "B3:B3-155";

    private static CardDefinition Mon(string name, string type, int hp, string? weakness, params AttackDefinition[] attacks) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Weakness = weakness, Attacks = attacks.ToList(), RetreatCost = 0 },
    };

    private static AttackDefinition Free(string id, int? damage, params EffectData[] effects) => new() { Id = id, Cost = new(), Damage = damage, Effects = effects.ToList() };

    /// <summary>Every DamageApplied since `from`, in order.</summary>
    private static List<(DamageApplied Data, GameEvent Event)> Hits(World w, int from = 0) =>
        w.Events.GetLog().Skip(from).Where(e => e.Type == "DamageApplied").Select(e => ((DamageApplied)e.Data!, e)).ToList();

    private static World Ready(Action<World> setup, string? stadium = null)
    {
        var w = new World(db =>
        {
            LoadRealCards(db);
            db.Add(Mon("Torch", "fire", 300, null, Free("burn", 50)));
            db.Add(Mon("Slasher", "grass", 300, null, Free("slash", 40)));
            db.Add(Mon("TwoHits", "grass", 300, null, Free("two", 40, E("Damage", "defendingActive", amount: 30))));
            db.Add(Mon("Recoiler", "fire", 300, null, Free("crash", 40, E("Damage", "self", amount: 20))));
            db.Add(Mon("WeakToGrass", "colorless", 1000, "grass"));
            db.Add(Mon("WeakToFire", "colorless", 1000, "fire"));
            db.Add(Mon("Dummy", "colorless", 1000, null));
            db.Add(TrainerCard("Zap", E("Damage", "defendingActive", amount: 20)));
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        if (stadium != null)
        {
            var card = Real(w, "p1", stadium, "hand"); w.Engine.RebaselineInvariants();
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        }
        return w;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("an attack hit on a Pokemon that is weak to it reports reason attack and weaknessBonus 20 (50 + 20)", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Torch", "active"); foe = Real(w, "p2", "t:WeakToFire", "active"); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "burn"));
            var hit = Hits(w, from).Single();
            Check.Eq(DamageReason.Attack, hit.Data.Reason); Check.Eq(70, hit.Data.Amount); Check.Eq(20, hit.Data.WeaknessBonus!.Value);
            Check.Eq("attack", (string)hit.Event.Payload["reason"]!); Check.Eq(20, Convert.ToInt32(hit.Event.Payload["weaknessBonus"]));
        });

        yield return ("a hit that is not weak reports no weaknessBonus at all (the key is absent, not 0)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Torch", "active"); Real(w, "p2", "t:WeakToGrass", "active"); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "burn"));
            var hit = Hits(w, from).Single();
            Check.Eq(50, hit.Data.Amount); Check.True(hit.Data.WeaknessBonus == null);
            Check.False(hit.Event.Payload.ContainsKey("weaknessBonus"), "left out of the event");
            Check.Eq("attack", (string)hit.Event.Payload["reason"]!);
        });

        yield return ("weaknessBonus is what Weakness added BEFORE the defender's reduction: 40 + 20 - 20 lands as 40, and the bonus is still 20", () =>
        {
            CardInstance foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); foe = Real(w, "p2", "t:WeakToGrass", "active"); foe.IncomingDamageModifiers.Add(new ModifierTag { Amount = -20, Permanent = true }); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "slash"));
            var hit = Hits(w, from).Single();
            Check.Eq(40, hit.Data.Amount); Check.Eq(20, hit.Data.WeaknessBonus!.Value);
        });

        yield return ("under Bounded Field the bonus is the doubling: (40 + 10 Giovanni) x 2 = 100, weaknessBonus 50", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Slasher", "active"); Real(w, "p2", "t:WeakToGrass", "active"); }, BoundedField);
            w.P1.TeamOutgoingDamageModifiers.Add(new ModifierTag { Amount = 10, Permanent = true });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "slash"));
            var hit = Hits(w, from).Single();
            Check.Eq(100, hit.Data.Amount); Check.Eq(50, hit.Data.WeaknessBonus!.Value);
        });

        yield return ("Weakness is reported once per attack: the printed 40 carries it, the attack's own 30-damage Damage effect on the same Pokemon does not", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:TwoHits", "active"); Real(w, "p2", "t:WeakToGrass", "active"); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "two"));
            var hits = Hits(w, from);
            Check.Eq(2, hits.Count);
            Check.Eq(60, hits[0].Data.Amount); Check.Eq(20, hits[0].Data.WeaknessBonus!.Value);
            Check.Eq(30, hits[1].Data.Amount); Check.True(hits[1].Data.WeaknessBonus == null);
            Check.True(hits.All(h => h.Data.Reason == DamageReason.Attack));
        });

        yield return ("an attack's damage to the attacker's own Pokemon is recoil, and carries no weakness", () =>
        {
            CardInstance me = null!;
            var w = Ready(w => { me = Real(w, "p1", "t:Recoiler", "active"); Real(w, "p2", "t:WeakToFire", "active"); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "crash"));
            var hits = Hits(w, from);
            var recoil = hits.Single(h => h.Data.InstanceId == me.InstanceId).Data;
            Check.Eq(DamageReason.Recoil, recoil.Reason); Check.Eq(20, recoil.Amount); Check.True(recoil.WeaknessBonus == null);
            Check.Eq(DamageReason.Attack, hits.Single(h => h.Data.InstanceId != me.InstanceId).Data.Reason);
        });

        yield return ("a Trainer card's damage reports reason trainer", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:WeakToFire", "active"); var z = Real(w, "p1", "t:Zap", "hand"); });
            var zap = w.P1.Hand.First(c => w.Db.Get(c.DefinitionKey).Name == "Zap");
            int from = w.Events.Count;
            w.Engine.Act(new PlayTrainerAction("p1", zap.InstanceId));
            var hit = Hits(w, from).Single();
            Check.Eq(DamageReason.Trainer, hit.Data.Reason); Check.Eq(20, hit.Data.Amount); Check.True(hit.Data.WeaknessBonus == null);
        });

        yield return ("an Ability's damage (Greninja's Water Shuriken) reports reason ability", () =>
        {
            var w = NewWorld();
            var gren = Real(w, "p1", "Greninja", "active"); Real(w, "p2", "Dugtrio", "active");
            int from = w.Events.Count;
            w.Engine.Act(new UseAbilityAction("p1", gren.InstanceId, "water-shuriken"));
            var hit = Hits(w, from).Single();
            Check.Eq(DamageReason.Ability, hit.Data.Reason); Check.Eq(20, hit.Data.Amount);
        });

        yield return ("a Reaction's damage (Rocky Helmet) reports reason reaction, not ability; the hit that caused it is an attack", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Wearer", "water", 300, null)));
            var atk = Real(w, "p1", "t:Striker", "active"); var holder = Real(w, "p2", "t:Wearer", "active");
            holder.AttachTool("A2:A2-148");
            w.Engine.RebaselineInvariants();
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "hit"));
            var hits = Hits(w, from);
            Check.Eq(DamageReason.Attack, hits.Single(h => h.Data.InstanceId == holder.InstanceId).Data.Reason);
            var back = hits.Single(h => h.Data.InstanceId == atk.InstanceId).Data;
            Check.Eq(DamageReason.Reaction, back.Reason); Check.Eq(20, back.Amount);
        });

        foreach (var (status, reason, damage) in new[] { (StatusCondition.Poisoned, DamageReason.Poison, 10), (StatusCondition.Burned, DamageReason.Burn, 20) })
            yield return ($"{status} damage at the Checkup reports reason {reason.ToString().ToLowerInvariant()}", () =>
            {
                var w = new World();
                var me = w.Put("p1", "Big", "active"); w.Put("p2", "Fire", "active");
                for (int i = 0; i < 4; i++) { w.Put("p1", "Fire", "deck"); w.Put("p2", "Fire", "deck"); }
                w.Engine.RebaselineInvariants();
                me.StatusConditions.Add(status);
                w.Rng.Coins.Enqueue(false);
                int from = w.Events.Count;
                w.Engine.Act(new EndTurnAction("p1"));
                var hit = Hits(w, from).Single();
                Check.Eq(reason, hit.Data.Reason); Check.Eq(damage, hit.Data.Amount); Check.True(hit.Data.WeaknessBonus == null);
            });

        yield return ("every ApplyDamage call in the engine says where the damage came from (no call falls back to 'other' by accident)", () =>
        {
            // The only calls allowed without `reason:` are the definitions, the forwarding facade, and the one inside the knockout resolver that recurses nowhere.
            var allowed = new[] { "bool ApplyDamage(", "bool IEffectHost.ApplyDamage(" };
            var root = Path.Combine(World.RepoRoot(), "src", "PocketEngine");
            var bad = new List<string>();
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            {
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i].Trim();
                    if (line.StartsWith("//") || line.StartsWith("///") || !line.Contains("ApplyDamage(")) continue;
                    if (allowed.Any(a => line.Contains(a))) continue;
                    if (!line.Contains("reason:")) bad.Add($"{Path.GetFileName(file)}:{i + 1}: {line}");
                }
            }
            Check.Eq(0, bad.Count, "ApplyDamage calls without a reason:\n  " + string.Join("\n  ", bad));
        });
    }
}
