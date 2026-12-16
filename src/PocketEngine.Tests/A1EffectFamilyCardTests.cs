using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.InformationAndBoardCardTests;

namespace PocketEngine.Tests;

/// <summary>The rest of the A1 cards that have effects, as the real card files: one test per effect family, run through the real engine.</summary>
public static class A1EffectFamilyCardTests
{
    private static string A1(int n) => $"A1:A1-{n:000}";

    /// <summary>`attacker` (with `energy`) uses `attackId` against a 200-HP Foe; `coins` are the scripted flips. Returns the world and the Foe.</summary>
    private static (World W, CardInstance Foe) Duel(string attacker, string attackId, string[] energy, params bool[] coins)
    {
        var w = W(); Put(w, "p1", attacker, "active", energy); var foe = Put(w, "p2", "t:Foe", "active");
        foreach (var c in coins) w.Rng.Coins.Enqueue(c);
        P1Attacks(w, attackId);
        return (w, foe);
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("A1 Special Conditions: Vileplume / Frosmoth / Wigglytuff ex put the Defending Pokemon to sleep; Venomoth / Tentacruel / Nidoking poison it", () =>
        {
            foreach (var (n, id, e, status) in new[]
            {
                (13, "soothing-scent", new[] { "grass", "grass", "grass" }, StatusCondition.Asleep), (93, "powder-snow", new[] { "water", "water" }, StatusCondition.Asleep),
                (195, "sleepy-song", new[] { "colorless", "colorless", "colorless" }, StatusCondition.Asleep), (17, "poison-powder", new[] { "grass" }, StatusCondition.Poisoned),
                (63, "poison-tentacles", new[] { "water", "water" }, StatusCondition.Poisoned), (171, "poison-horn", new[] { "darkness", "darkness", "darkness" }, StatusCondition.Poisoned),
            })
            {
                var (w, foe) = Duel(A1(n), id, e);
                Check.True(w.Log("StatusApplied").Any(e => (string)e.Payload["status"]! == status.Camel()), $"A1-{n}: {status}"); // (a sleeper may wake at the Checkup, so read the log, not the Pokemon)
                Check.True(foe.Damage >= w.Db.Get(A1(n)).Pokemon!.Attacks[0].Damage - 0, $"A1-{n} still does its damage");
            }
        });

        yield return ("A1 coin-flip Paralysis: Articuno / Eelektross / Pincurchin - heads paralyzes, tails does only the damage", () =>
        {
            foreach (var (n, id, e) in new[] { (83, "ice-beam", new[] { "water", "water", "water" }), (109, "thunder-fang", new[] { "lightning", "lightning", "lightning" }), (112, "thunder-shock", new[] { "lightning", "lightning" }) })
            {
                var (_, heads) = Duel(A1(n), id, e, true); var (w, tails) = Duel(A1(n), id, e, false);
                Check.True(heads.StatusConditions.Contains(StatusCondition.Paralyzed), $"A1-{n} heads"); Check.False(tails.StatusConditions.Contains(StatusCondition.Paralyzed), $"A1-{n} tails");
                Check.True(tails.Damage > 0, "tails still damages"); Check.Eq(1, w.Log("CoinsFlipped").Count());
            }
        });

        yield return ("A1 healing attacks: Venusaur ex 30, Tangela 10, Vaporeon 30 - from the attacker, never below 0", () =>
        {
            foreach (var (n, id, e, heal) in new[] { (4, "giant-bloom", new[] { "grass", "grass", "grass", "grass" }, 30), (24, "absorb", new[] { "grass", "grass" }, 10), (80, "bubble-drain", new[] { "water", "water", "water" }, 30) })
            {
                var w = W(); var me = Put(w, "p1", A1(n), "active", e); Put(w, "p2", "t:Foe", "active"); me.Damage = 50;
                P1Attacks(w, id); Check.Eq(50 - heal, me.Damage, $"A1-{n}");
                var w2 = W(); var me2 = Put(w2, "p1", A1(n), "active", e); Put(w2, "p2", "t:Foe", "active"); me2.Damage = 5;
                P1Attacks(w2, id); Check.Eq(0, me2.Damage);
            }
        });

        yield return ("Butterfree's Powder Heal: 20 damage off EACH of your Pokemon (Active and Bench), only your own, once a turn", () =>
        {
            var w = W(); var bf = Put(w, "p1", A1(7), "active"); var a = Put(w, "p1", "t:Blob", "bench"); var b = Put(w, "p1", "t:Foe", "bench"); var foe = Put(w, "p2", "t:Foe", "active");
            bf.Damage = 30; a.Damage = 10; b.Damage = 60; foe.Damage = 90;
            w.Engine.Act(new UseAbilityAction("p1", bf.InstanceId, "powder-heal"));
            Check.Eq(10, bf.Damage); Check.Eq(0, a.Damage); Check.Eq(40, b.Damage); Check.Eq(90, foe.Damage, "the opponent's Pokemon are not healed");
            Check.Eq(3, w.Log("DamageHealed").Count(), "one report per Pokemon that had damage to heal");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", bf.InstanceId, "powder-heal")));
        });

        yield return ("A1 coin bonuses: Exeggutor ex / Heliolisk +40 on heads; Electabuzz +40 on heads, 20 to itself on tails; Kingler +80 only if BOTH coins are heads", () =>
        {
            var (_, h) = Duel(A1(23), "tropical-swing", new[] { "grass" }, true); var (_, t) = Duel(A1(23), "tropical-swing", new[] { "grass" }, false);
            Check.Eq(80, h.Damage); Check.Eq(40, t.Damage);
            var (_, h2) = Duel(A1(111), "quick-attack", new[] { "colorless", "colorless" }, true); Check.Eq(80, h2.Damage);

            var w = W(); var eb = Put(w, "p1", A1(101), "active", "lightning", "lightning"); var f1 = Put(w, "p2", "t:Foe", "active"); w.Rng.Coins.Enqueue(true);
            P1Attacks(w, "thunder-punch"); Check.Eq(80, f1.Damage); Check.Eq(0, eb.Damage);
            var w2 = W(); var eb2 = Put(w2, "p1", A1(101), "active", "lightning", "lightning"); var f2 = Put(w2, "p2", "t:Foe", "active"); w2.Rng.Coins.Enqueue(false);
            P1Attacks(w2, "thunder-punch"); Check.Eq(40, f2.Damage); Check.Eq(20, eb2.Damage);

            foreach (var (coins, expected) in new[] { (new[] { true, true }, 160), (new[] { true, false }, 80), (new[] { false, true }, 80), (new[] { false, false }, 80) })
            { var (w3, k) = Duel(A1(69), "ko-crab", new[] { "water", "water", "water" }, coins); Check.Eq(expected, k.Damage, string.Join(",", coins)); Check.Eq(1, w3.Log("CoinsFlipped").Count()); }
        });

        yield return ("A1 'damage for each heads': Jolteon 40x4, Zapdos ex 50x4, Golurk 100x2, Marowak ex 80x2, Kangaskhan 30x2; Lickitung 60 per heads before the first tails", () =>
        {
            foreach (var (n, id, e, per, coins) in new[] { (102, "pin-missile", new[] { "lightning", "colorless" }, 40, 4), (104, "thundering-hurricane", new[] { "lightning", "lightning", "lightning" }, 50, 4),
                (136, "double-lariat", new[] { "psychic", "psychic", "colorless", "colorless" }, 100, 2), (153, "bonemerang", new[] { "fighting", "fighting" }, 80, 2), (203, "dizzy-punch", new[] { "colorless" }, 30, 2) })
                for (int heads = 0; heads <= coins; heads++)
                {
                    var script = Enumerable.Range(0, coins).Select(i => i < heads).ToArray();
                    var (w, foe) = Duel(A1(n), id, e, script);
                    if (per * heads >= 200) Check.Eq(1, w.P1.Points, $"A1-{n} with {heads} heads knocks the 200 HP Foe out"); else Check.Eq(per * heads, foe.Damage, $"A1-{n} with {heads} heads"); Check.Eq(coins, (int)w.Log("CoinsFlipped").Single().Payload["coins"]!);
                }
            foreach (var (script, expected) in new[] { (new[] { false }, 0), (new[] { true, false }, 60), (new[] { true, true, true, false }, 180) })
            { var (w, foe) = Duel(A1(201), "continuous-lick", new[] { "colorless", "colorless", "colorless" }, script); Check.Eq(expected, foe.Damage); Check.Eq(script.Length, (int)w.Log("CoinsFlipped").Single().Payload["coins"]!); }
        });

        yield return ("A1 'if tails, this attack does nothing': Skiddo and Seaking - heads is the full damage, tails no damage at all", () =>
        {
            var (_, h) = Duel(A1(31), "surprise-attack", new[] { "colorless" }, true); var (_, t) = Duel(A1(31), "surprise-attack", new[] { "colorless" }, false);
            Check.Eq(40, h.Damage); Check.Eq(0, t.Damage);
            var (_, h2) = Duel(A1(73), "horn-hazard", new[] { "water" }, true); var (w, t2) = Duel(A1(73), "horn-hazard", new[] { "water" }, false);
            Check.Eq(80, h2.Damage); Check.Eq(0, t2.Damage); Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("A1 Energy discard: Charizard ex 2 Fire, Ninetales / Flareon / Centiskorch 1 Fire, Mewtwo 2 Psychic - from the attacker, to the Energy Discard Pile", () =>
        {
            foreach (var (n, id, e, type, count) in new[]
            {
                (36, "crimson-storm", new[] { "fire", "fire", "colorless", "colorless" }, "fire", 2), (38, "flamethrower", new[] { "fire", "fire" }, "fire", 1), (45, "flamethrower", new[] { "fire", "colorless", "colorless" }, "fire", 1),
                (52, "fire-blast", new[] { "fire", "colorless", "colorless", "colorless" }, "fire", 1), (128, "power-blast", new[] { "psychic", "psychic", "colorless", "colorless" }, "psychic", 2),
            })
            {
                var w = W(); var me = Put(w, "p1", A1(n), "active", e); Put(w, "p2", "t:Foe", "active");
                int before = me.AttachedEnergy.Count(x => x == type); P1Attacks(w, id);
                Check.Eq(before - count, me.AttachedEnergy.Count(x => x == type), $"A1-{n}"); Check.Eq(count, w.P1.EnergyDiscard.Count(x => x == type));
            }
        });

        yield return ("A1 recoil: Arcanine 20, Arcanine ex 20, Golem 50 damage to the attacker - after dealing the full damage", () =>
        {
            foreach (var (n, id, e, dmg, recoil) in new[] { (40, "heat-tackle", new[] { "fire", "fire", "colorless" }, 100, 20), (41, "inferno-onrush", new[] { "fire", "fire", "colorless" }, 120, 20), (149, "double-edge", new[] { "fighting", "colorless", "colorless", "colorless" }, 150, 50) })
            { var (w, foe) = Duel(A1(n), id, e); Check.Eq(dmg, foe.Damage, $"A1-{n}"); Check.Eq(recoil, w.P1.Active!.Damage); }
        });

        yield return ("Blastoise ex's Hydro Bazooka: +60 only with at least 2 Energy beyond its cost", () =>
        {
            var (_, plain) = Duel(A1(56), "hydro-bazooka", new[] { "water", "water", "colorless" }); var (_, one) = Duel(A1(56), "hydro-bazooka", new[] { "water", "water", "colorless", "water" });
            var (_, two) = Duel(A1(56), "hydro-bazooka", new[] { "water", "water", "colorless", "water", "water" });
            Check.Eq(100, plain.Damage); Check.Eq(100, one.Damage); Check.Eq(160, two.Damage);
        });

        yield return ("Seadra's Water Arrow (50 to any one of the opponent's Pokemon) and Zapdos's Raging Thunder (100, plus 30 to one of your own Benched Pokemon)", () =>
        {
            var w = W(); Put(w, "p1", A1(71), "active", "water", "water", "water"); var act = Put(w, "p2", "t:Foe", "active"); var ben = Put(w, "p2", "t:Foe", "bench");
            P1Attacks(w, "water-arrow"); var pending = w.S.PendingChoice!; Check.Eq(2, pending.Candidates!.Count);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(ben.InstanceId)) })));
            Check.Eq(50, ben.Damage); Check.Eq(0, act.Damage);

            var w2 = W(); Put(w2, "p1", A1(103), "active", "lightning", "lightning", "colorless"); var foe = Put(w2, "p2", "t:Foe", "active");
            var mine = Put(w2, "p1", "t:Foe", "bench"); Put(w2, "p1", "t:Foe", "bench");
            P1Attacks(w2, "raging-thunder"); var p2 = w2.S.PendingChoice!; Check.Eq(2, p2.Candidates!.Count, "only my own Bench");
            w2.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(p2.ContextId, new[] { new Candidate(CandidateIds.Pokemon(mine.InstanceId)) })));
            Check.Eq(100, foe.Damage); Check.Eq(30, w2.P1.Bench.First(b => b.InstanceId == mine.InstanceId).Damage);
        });

        yield return ("Counted attacks: Cinccino 30 per Benched Pokemon, Pikachu ex 30 per Benched Lightning Pokemon, Nidoqueen +50 per Benched Nidoking", () =>
        {
            var w = W(); Put(w, "p1", A1(213), "active", "colorless", "colorless", "colorless"); var f = Put(w, "p2", "t:Foe", "active");
            for (int i = 0; i < 3; i++) Put(w, "p1", "t:Blob", "bench");
            P1Attacks(w, "do-the-wave"); Check.Eq(90, f.Damage);

            var w2 = W(); Put(w2, "p1", A1(96), "active", "lightning", "lightning"); var f2 = Put(w2, "p2", "t:Foe", "active");
            Put(w2, "p1", A1(97), "bench"); Put(w2, "p1", A1(97), "bench"); Put(w2, "p1", "t:Blob", "bench");
            P1Attacks(w2, "circle-circuit"); Check.Eq(60, f2.Damage, "the Water Pokemon on the Bench does not count");

            var w3 = W(); Put(w3, "p1", A1(168), "active", "darkness", "darkness", "colorless"); var f3 = Put(w3, "p2", "t:Foe", "active");
            Put(w3, "p1", A1(171), "bench"); Put(w3, "p1", A1(171), "bench"); Put(w3, "p1", A1(170), "bench");
            P1Attacks(w3, "lovestrike"); Check.Eq(80 + 100, f3.Damage, "Nidorino is not Nidoking");
            var w4 = W(); Put(w4, "p1", A1(168), "active", "darkness", "darkness", "colorless"); var f4 = Put(w4, "p2", "t:Foe", "active");
            P1Attacks(w4, "lovestrike"); Check.Eq(80, f4.Damage);
        });

        yield return ("Magneton's Volt Charge: a Lightning Energy from the Zone onto itself, once per turn", () =>
        {
            var w = W(); var m = Put(w, "p1", A1(98), "active"); Put(w, "p2", "t:Foe", "active");
            w.Engine.Act(new UseAbilityAction("p1", m.InstanceId, "volt-charge")); Check.Seq(new[] { "lightning" }, m.AttachedEnergy);
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", m.InstanceId, "volt-charge")));
        });

        yield return ("Gengar ex's Shadowy Spellbind: the opponent cannot play Supporters while it is Active - and can when it is on the Bench", () =>
        {
            var w = W(); Put(w, "p1", A1(123), "active"); Put(w, "p2", "t:Foe", "active");
            var sup = Put(w, "p2", RedCardOrSupporter(w), "hand"); w.S.ActivePlayerId = "p2";
            Check.False(Playable(w, sup, "p2"), "blocked while Gengar ex is Active");
            var w2 = W(); Put(w2, "p1", "t:Foe", "active"); Put(w2, "p1", A1(123), "bench"); Put(w2, "p2", "t:Foe", "active");
            var sup2 = Put(w2, "p2", RedCardOrSupporter(w2), "hand"); w2.S.ActivePlayerId = "p2";
            Check.True(Playable(w2, sup2, "p2"), "no effect from the Bench");
        });

        yield return ("Victreebel's Fragrance Trap: only from the Active Spot; pulls one of the opponent's Benched BASIC Pokemon into the Active Spot", () =>
        {
            var w = W(); var v = Put(w, "p1", A1(20), "bench"); Put(w, "p1", "t:Foe", "active"); Put(w, "p2", "t:Foe", "active"); Put(w, "p2", "t:Blob", "bench");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", v.InstanceId, "fragrance-trap")));

            var w2 = W(); var v2 = Put(w2, "p1", A1(20), "active"); Put(w2, "p2", "t:Foe", "active"); var basic = Put(w2, "p2", "t:Blob", "bench"); Put(w2, "p2", "t:Hatchling", "bench");
            w2.Engine.Act(new UseAbilityAction("p1", v2.InstanceId, "fragrance-trap"));
            Check.Eq(basic.InstanceId, w2.P2.Active!.InstanceId, "the Basic is the only one it can pull; Hatchling is Stage 1");
        });

        yield return ("Pidgeot's Drive Off and Grapploct's Knock Back: the opponent's Active goes to the Bench and the OPPONENT picks the replacement", () =>
        {
            var w = W(); var pj = Put(w, "p1", A1(188), "active"); var old = Put(w, "p2", "t:Foe", "active"); var b1 = Put(w, "p2", "t:Blob", "bench"); var b2 = Put(w, "p2", "t:Striker", "bench");
            w.Engine.Act(new UseAbilityAction("p1", pj.InstanceId, "drive-off"));
            var pending = w.S.PendingChoice!; Check.Eq("p2", pending.PlayerId);
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForSelected(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(b2.InstanceId)) })));
            Check.Eq(b2.InstanceId, w.P2.Active!.InstanceId); Check.True(Contains(w.P2.Bench, old));

            var w2 = W(); Put(w2, "p1", A1(163), "active", "fighting", "fighting", "colorless"); var o2 = Put(w2, "p2", "t:Foe", "active"); Put(w2, "p2", "t:Blob", "bench"); var c2 = Put(w2, "p2", "t:Striker", "bench");
            P1Attacks(w2, "knock-back"); var p2 = w2.S.PendingChoice!; Check.Eq("p2", p2.PlayerId);
            w2.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForSelected(p2.ContextId, new[] { new Candidate(CandidateIds.Pokemon(c2.InstanceId)) })));
            Check.Eq(c2.InstanceId, w2.P2.Active!.InstanceId); Check.Eq(70, w2.P2.Bench.First(b => b.InstanceId == o2.InstanceId).Damage, "the attack's damage landed on the old Active");
        });

        yield return ("Brock: a Fighting Energy from the Zone onto Golem or Onix only - unplayable without either in play", () =>
        {
            var w = W(); Put(w, "p1", "t:Foe", "active"); Put(w, "p2", "t:Foe", "active"); var golem = Put(w, "p1", A1(149), "bench"); Put(w, "p1", "t:Blob", "bench");
            var brock = Put(w, "p1", A1(224), "hand"); Check.True(Playable(w, brock));
            PlayTrainer(w, brock); Check.Seq(new[] { "fighting" }, golem.AttachedEnergy);
            var w2 = W(); Put(w2, "p1", "t:Foe", "active"); Put(w2, "p2", "t:Foe", "active"); var b2 = Put(w2, "p1", A1(224), "hand");
            Check.False(Playable(w2, b2), "no Golem or Onix");
        });

        yield return ("Caterpie's Find a Friend: a random Grass Pokemon from the deck into the hand; none in the deck does nothing", () =>
        {
            var w = W(); Put(w, "p1", A1(5), "active", "colorless"); Put(w, "p2", "t:Foe", "active");
            Put(w, "p1", "t:Foe", "deck"); var grass = Put(w, "p1", A1(6), "deck"); 
            P1Attacks(w, "find-a-friend"); Check.Eq(1, w.P1.Hand.Count); Check.Eq(grass.InstanceId, w.P1.Hand[0].InstanceId);
            var w2 = W(); Put(w2, "p1", A1(5), "active", "colorless"); Put(w2, "p2", "t:Foe", "active"); Put(w2, "p1", "t:Foe", "deck");
            P1Attacks(w2, "find-a-friend"); Check.Eq(0, w2.P1.Hand.Count); Check.Eq("p2", w2.S.ActivePlayerId);
        });
        // Found before C2 promotion: the `filter` on Erika's Heal was read and then ignored, so a damaged Fire Pokemon was on offer too.
        yield return ("A1 Erika: heals 50 from 1 of your Grass Pokemon only; a damaged Pokemon of another type is not on offer", () =>
        {
            foreach (var print in new[] { A1(219), "A4B:A4B-328", "A4B:A4B-329" })
            {
                var w = NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
                var charmander = Real(w, "p1", "C1:C1-016", "active"); var bulbasaur = Real(w, "p1", "C1:C1-001", "bench"); var paras = Real(w, "p1", A1(14), "bench");
                Real(w, "p2", "t:Dummy", "active");
                charmander.Damage = 40; bulbasaur.Damage = 60; paras.Damage = 30;
                var erika = Real(w, "p1", print, "hand");
                w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                w.Engine.Act(new PlayTrainerAction("p1", erika.InstanceId));
                var choice = w.S.PendingChoice;
                Check.True(choice != null, print + ": two Grass Pokemon have damage, so the player chooses");
                Check.False(choice!.Options.Contains(charmander.InstanceId), print + ": the Fire Pokemon is not on offer");
                Check.True(choice.Options.Contains(bulbasaur.InstanceId) && choice.Options.Contains(paras.InstanceId), print + ": both Grass Pokemon are");
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(choice.ContextId, bulbasaur.InstanceId)));
                Check.Eq(10, bulbasaur.Damage, print + ": 50 healed");
                Check.Eq(40, charmander.Damage, print + ": the Fire Pokemon keeps its damage");
            }
        });
    }

    /// <summary>Any real Supporter in the database (Erika).</summary>
    private static string RedCardOrSupporter(World w) => A1(219);
}
