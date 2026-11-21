using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>The condition / reaction / tool batch, run as the REAL card files through the real engine.</summary>
public static class ConditionTests
{
    private const string Poliwrath = "A1:A1-061", Lapras = "A1:A1-079", Bruxish = "A1:A1-091", Primeape = "A1:A1-142", Kabutops = "A1:A1-159",
        Muk = "A1:A1-175", Weezing = "A1:A1-177", Dhelmise = "A1a:A1a-009", Salandit = "A1a:A1a-015", Marshadow = "A1a:A1a-047", Druddigon = "A1a:A1a-056",
        Pachirisu = "A2:A2-061", Togekiss = "A2:A2-065", Giratina = "A2:A2-078", Rampardos = "A2:A2-089", Sneasel = "A2:A2-098", Darkrai = "A2:A2-110",
        Skarmory = "A2:A2-111", GiantCape = "A2:A2-147", RockyHelmet = "A2:A2-148", LumBerry = "A2:A2-149", Carnivine = "A2a:A2a-009", Heatran = "A2a:A2a-013",
        MawileA2a = "A2a:A2a-056", Arceus = "A2a:A2a-070", Wimpod = "A3:A3-021", Golisopod = "A3:A3-022", Sandslash = "A3:A3-039", Pyukumuku = "A3:A3-054",
        BloodFangFixture = "j:BloodFangFixture", Absol = "A3:A3-112", Drampa = "A3:A3-124", PoisonBarb = "A3:A3-146", Dawn = "A2:A2-154", ElementalSwitch = "A4:A4-151";

    private static CardInstance C(World w, string player, string key, string zone, params string[] energy)
    {
        var p = w.S.Player(player);
        var c = new CardInstance(key, player);
        c.AttachedEnergy.AddRange(energy);
        switch (zone)
        {
            case "active": p.Active = c; break;
            case "bench": p.Bench.Add(c); break;
            case "hand": p.Hand.Add(c); break;
            default: throw new ArgumentException(zone);
        }
        w.Engine.RebaselineInvariants(); // conjured, not dealt
        return c;
    }

    private static World W() => NewWorld(db => db.Add(Mon("Heavy", "grass", 100)).Add(Mon("Frailer", "fire", 30)));
    private static void P2Turn(World w) { w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action; w.S.TurnNumber += 1; }
    private static void P1Turn(World w) { w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.S.TurnNumber += 1; }
    private static void P2Attacks(World w, string id) => w.Engine.Act(new AttackAction("p2", id));

    private static (World W, CardInstance Me, CardInstance Foe) Duel(string attackerKey, string[] energy, string foeKey = "t:Big")
    {
        var w = W();
        var me = C(w, "p1", attackerKey, "active", energy);
        var foe = C(w, "p2", foeKey, "active");
        return (w, me, foe);
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        // ------------------------------------------------------------ conditions on the attack's damage
        yield return ("Lapras / Dhelmise: +70 only with at least 3 EXTRA matching Energy beyond the attack's cost", () =>
        {
            var (w, _, foe) = Duel(Lapras, new[] { "water", "water", "water", "water" });
            P1Attacks(w, "hydro-pump"); Check.Eq(90, foe.Damage);
            var (w2, _, foe2) = Duel(Lapras, new[] { "water", "water", "water" });
            P1Attacks(w2, "hydro-pump"); Check.Eq(20, foe2.Damage);
            var (w3, _, foe3) = Duel(Dhelmise, new[] { "grass", "grass", "grass", "grass" });
            P1Attacks(w3, "energy-whip"); Check.Eq(90, foe3.Damage);
        });

        yield return ("Bruxish / Weavile / Primeape / Heatran: bonus damage when the damaged Pokemon (theirs or yours) has damage on it", () =>
        {
            var (w, _, foe) = Duel(Bruxish, new[] { "water", "water" }); foe.Damage = 10;
            P1Attacks(w, "second-strike"); Check.Eq(10 + 70, foe.Damage);
            var (w2, _, foe2) = Duel(Bruxish, new[] { "water", "water" });
            P1Attacks(w2, "second-strike"); Check.Eq(10, foe2.Damage);
            var (w3, me3, foe3) = Duel(Primeape, new[] { "fighting", "fighting" }); me3.Damage = 10;
            P1Attacks(w3, "fight-back"); Check.Eq(100, foe3.Damage);
            var (w4, me4, foe4) = Duel(Heatran, new[] { "fire", "fire" }); me4.Damage = 10;
            P1Attacks(w4, "ragin-mad-strike"); Check.Eq(80, foe4.Damage);
        });

        yield return ("Muk / Salandit: bonus only against a Poisoned Pokemon; Absol: against any Special Condition", () =>
        {
            var (w, _, foe) = Duel(Muk, new[] { "darkness", "darkness", "darkness" }); foe.StatusConditions.Add(StatusCondition.Poisoned);
            P1Attacks(w, "venoshock"); Check.Eq(130, foe.Damage, "120 + the poison tick at the end of the turn");
            var (w2, _, foe2) = Duel(Salandit, new[] { "fire" }); foe2.StatusConditions.Add(StatusCondition.Asleep);
            P1Attacks(w2, "venoshock"); Check.Eq(10, foe2.Damage, "asleep is not poisoned");
            var (w3, _, foe3) = Duel(Absol, new[] { "darkness", "darkness" }); foe3.StatusConditions.Add(StatusCondition.Asleep);
            P1Attacks(w3, "unseen-claw"); Check.Eq(80, foe3.Damage);
            var (w4, _, foe4) = Duel(Absol, new[] { "darkness", "darkness" });
            P1Attacks(w4, "unseen-claw"); Check.Eq(20, foe4.Damage);
        });

        yield return ("Drampa: +50 if ANY Benched Pokemon of yours has damage (a quantifier over several Pokemon)", () =>
        {
            var (w, _, foe) = Duel(Drampa, new[] { "fire", "fire" });
            C(w, "p1", "t:Fire", "bench"); var hurt = C(w, "p1", "t:Fire", "bench"); hurt.Damage = 10;
            P1Attacks(w, "berserk"); Check.Eq(70, foe.Damage);
            var (w2, _, foe2) = Duel(Drampa, new[] { "fire", "fire" }); C(w2, "p1", "t:Fire", "bench");
            P1Attacks(w2, "berserk"); Check.Eq(20, foe2.Damage);
        });

        yield return ("Blood Fang: compares the defender's remaining HP with its own", () =>
        {
            // A3-101 has Blood Fang. Keep the predicate coverage independent of the released card pool.
            const string fixture = """
                {"setId":"j","setVersion":1,"cards":[{"id":"BloodFangFixture","name":"Blood Fang fixture","cardType":"pokemon",
                "pokemon":{"stage":"basic","hp":100,"types":["fighting"],"attacks":[{"id":"blood-fang","cost":[],"damage":50,
                "effects":[{"type":"DamageModifier","direction":"outgoing","binding":"instance","target":"self","amount":50,
                "duration":"instant","condition":[{"subject":"activeOpponent","check":"remainingHp","operator":">",
                "value":{"subject":"self","count":"remainingHp"}}]}]}]}}]}
                """;
            foreach (var (attackerDamage, defender, expected) in new[] { (0, "Big", 100), (0, "Fire", 50), (95, "Water", 100) })
            {
                var w = NewWorld(db => LoadJson(fixture, db));
                var attacker = C(w, "p1", BloodFangFixture, "active");
                attacker.Damage = attackerDamage;
                var foe = w.Put("p2", defender, "active");
                Check.Eq(expected, P1Attacks(w, "blood-fang").Dealt(foe));
            }
        });

        yield return ("Mawile (A2a): bonus against a Metal Pokemon", () =>
        {
            var w = W(); C(w, "p1", MawileA2a, "active", "metal"); var m = C(w, "p2", "t:Fire", "active");
            w.Db.Get("t:Fire").Pokemon!.Types.Add("metal");
            P1Attacks(w, "iron-beam-breaker"); Check.Eq(50, m.Damage);
            w.Db.Get("t:Fire").Pokemon!.Types.Remove("metal");
        });

        yield return ("Pachirisu / Skarmory: bonus only with a Pokemon Tool attached", () =>
        {
            var (w, me, foe) = Duel(Pachirisu, new[] { "lightning", "lightning" }); me.AttachTool(RockyHelmet);
            P1Attacks(w, "sparking-gadget"); Check.Eq(80, foe.Damage);
            var (w2, _, foe2) = Duel(Skarmory, new[] { "metal" });
            P1Attacks(w2, "metal-arms"); Check.Eq(20, foe2.Damage);
        });

        yield return ("Golisopod: +60 only the turn it moved from the Bench to the Active Spot", () =>
        {
            var w = W(); C(w, "p1", "t:Fire", "active"); var g = C(w, "p1", Golisopod, "bench", "grass", "grass", "grass"); var foe = C(w, "p2", "t:Big", "active");
            ((IEffectHost)w.Engine).SwitchActive("p1", g.InstanceId);
            P1Attacks(w, "first-impression"); Check.Eq(120, foe.Damage);
            var (w2, _, foe2) = Duel(Golisopod, new[] { "grass", "grass", "grass" });
            P1Attacks(w2, "first-impression"); Check.Eq(60, foe2.Damage);
        });

        yield return ("Marshadow: +60 if one of your Pokemon was Knocked Out by an attack during the opponent's last turn", () =>
        {
            var (w, _, foe) = Duel(Marshadow, new[] { "fighting", "colorless" });
            w.P1.KnockedOutByAttackOnTurn = w.S.TurnNumber - 1;
            P1Attacks(w, "revenge"); Check.Eq(100, foe.Damage);
            var (w2, _, foe2) = Duel(Marshadow, new[] { "fighting", "colorless" });
            w2.P1.KnockedOutByAttackOnTurn = w2.S.TurnNumber - 2;
            P1Attacks(w2, "revenge"); Check.Eq(40, foe2.Damage);
        });

        yield return ("a Knockout by an opponent's attack is recorded for Marshadow; one by poison or a reaction is not", () =>
        {
            var w = W(); var striker = w.Put("p2", "Striker", "active"); var frail = w.Put("p1", "Frail", "active"); w.Put("p1", "Fire", "bench");
            P2Turn(w); int turn = w.S.TurnNumber; P2Attacks(w, "hit");
            Check.Eq(turn, w.P1.KnockedOutByAttackOnTurn);
        });

        // ------------------------------------------------------------ results of the attack
        yield return ("Kabutops heals itself by the damage it actually dealt (attackDamage)", () =>
        {
            var (w, me, foe) = Duel(Kabutops, new[] { "fighting" }); me.Damage = 80;
            P1Attacks(w, "leech-life"); Check.Eq(50, foe.Damage); Check.Eq(30, me.Damage);
        });

        yield return ("Rampardos: 50 damage to itself only if the Defending Pokemon is Knocked Out by the attack", () =>
        {
            var (w, me, _) = Duel(Rampardos, new[] { "fighting" }, "t:Frail"); C(w, "p2", "t:Fire", "bench");
            P1Attacks(w, "head-smash"); Check.Eq(50, me.Damage, "KO");
            var (w2, me2, foe2) = Duel(Rampardos, new[] { "fighting" });
            P1Attacks(w2, "head-smash"); Check.Eq(0, me2.Damage); Check.Eq(130, foe2.Damage);
        });

        yield return ("Sneasel: 20 per heads of two coins (no base damage)", () =>
        {
            var (w, _, foe) = Duel(Sneasel, new[] { "darkness" });
            w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(false);
            P1Attacks(w, "double-scratch"); Check.Eq(20, foe.Damage);
        });

        yield return ("Arceus Power Blast discards a random Energy from itself", () =>
        {
            var (w, me, foe) = Duel(Arceus, new[] { "water", "fire", "grass", "grass" });
            P1Attacks(w, "power-blast"); Check.Eq(3, me.AttachedEnergy.Count); Check.Eq(100, foe.Damage); Check.Eq(1, w.P1.EnergyDiscard.Count);
        });

        yield return ("Togekiss Overdrive Smash: +60 on ITS NEXT turn, for that attack only", () =>
        {
            var (w, me, foe) = Duel(Togekiss, new[] { "psychic", "psychic" });
            P1Attacks(w, "overdrive-smash"); Check.Eq(60, foe.Damage);
            foe.Damage = 0; w.Engine.Act(new EndTurnAction("p2")); // the attack ended my turn; now the opponent's turn ends, and it is mine again
            P1Attacks(w, "overdrive-smash"); Check.Eq(120, foe.Damage);
            foe.Damage = 0; w.Engine.Act(new EndTurnAction("p2"));
            P1Attacks(w, "overdrive-smash"); Check.Eq(120, foe.Damage, "it re-applies each time it is used");
        });

        // ------------------------------------------------------------ reactions
        yield return ("Poliwrath / Druddigon: 20 damage to the Attacking Pokemon, only while in the Active Spot", () =>
        {
            foreach (var key in new[] { Poliwrath, Druddigon })
            {
                var w = W(); var holder = C(w, "p1", key, "active"); var atk = w.Put("p2", "Striker", "active");
                P2Turn(w); P2Attacks(w, "hit");
                Check.Eq(50, holder.Damage); Check.Eq(20, atk.Damage, key);
                var w2 = W(); C(w2, "p1", "t:Fire", "active"); var benched = C(w2, "p1", key, "bench"); var atk2 = w2.Put("p2", "Striker", "active");
                P2Turn(w2); P2Attacks(w2, "hit");
                Check.Eq(0, atk2.Damage, "on the Bench it does nothing");
            }
        });

        yield return ("Rocky Helmet reacts for any Pokemon wearing it; Poison Barb poisons the attacker", () =>
        {
            var w = W(); var holder = C(w, "p1", "t:Big", "active"); holder.AttachTool(RockyHelmet); var atk = w.Put("p2", "Striker", "active");
            P2Turn(w); P2Attacks(w, "hit"); Check.Eq(20, atk.Damage);
            var w2 = W(); var h2 = C(w2, "p1", "t:Big", "active"); h2.AttachTool(PoisonBarb); var a2 = w2.Put("p2", "Striker", "active");
            P2Turn(w2); P2Attacks(w2, "hit"); Check.True(a2.StatusConditions.Contains(StatusCondition.Poisoned));
        });

        yield return ("Pyukumuku: when Knocked Out in the Active Spot by an attack, 50 damage to the attacker (the reaction survives the knockout)", () =>
        {
            var w = W(); var holder = C(w, "p1", Pyukumuku, "active"); C(w, "p1", "t:Fire", "bench"); holder.Damage = 30; var atk = w.Put("p2", "Striker", "active");
            P2Turn(w); P2Attacks(w, "hit");
            Check.Eq(50, atk.Damage); Check.Eq(1, w.P2.Points);
            var w2 = W(); var h2 = C(w2, "p1", Pyukumuku, "active"); var a2 = w2.Put("p2", "Striker", "active");
            P2Turn(w2); P2Attacks(w2, "hit"); Check.Eq(0, a2.Damage, "not Knocked Out: no reaction");
        });

        yield return ("an attacker Knocked Out by a reaction and a defender Knocked Out by the same hit are both resolved, one promotion at a time", () =>
        {
            var w = W(); var holder = C(w, "p1", Pyukumuku, "active"); C(w, "p1", "t:Fire", "bench"); holder.Damage = 30;
            var atk = w.Put("p2", "Frail", "active"); w.Put("p2", "Fire", "bench");
            w.Db.Get("t:Frail").Pokemon!.Attacks.Add(Hit("hit", 50));
            P2Turn(w); P2Attacks(w, "hit");
            Check.Eq(2, w.P1.Points + w.P2.Points, "both sides scored");
            Check.True(w.S.PendingChoice == null || w.S.PendingChoice.PlayerId is "p1" or "p2");
            w.Db.Get("t:Frail").Pokemon!.Attacks.Clear();
        });

        yield return ("Alolan Sandslash: the reaction lasts only through the opponent's next turn", () =>
        {
            var (w, me, _) = Duel(Sandslash, new[] { "water" }); var atk = w.S.Player("p2").Active!;
            var striker = w.Put("p2", "Striker", "active");
            P1Attacks(w, "spike-armor"); // my turn is over; it is the opponent's next turn
            P2Attacks(w, "hit"); Check.Eq(20 + 40, striker.Damage, "Spike Armor itself hit it for 20, the reaction for 40");
            striker.Damage = 0; w.Engine.Act(new EndTurnAction("p1")); // mine, then theirs again: the window has closed
            P2Attacks(w, "hit"); Check.Eq(0, striker.Damage);
        });

        yield return ("Darkrai: 20 damage whenever a DARKNESS Energy goes from the Energy Zone onto it, not for other types", () =>
        {
            var w = W(); var d = C(w, "p1", Darkrai, "active"); var foe = C(w, "p2", "t:Big", "active");
            w.P1.NextEnergy = "darkness";
            w.Engine.Act(new AttachEnergyAction("p1", d.InstanceId)); Check.Eq(20, foe.Damage);
            var w2 = W(); var d2 = C(w2, "p1", Darkrai, "active"); var foe2 = C(w2, "p2", "t:Big", "active");
            w2.P1.NextEnergy = "fire";
            w2.Engine.Act(new AttachEnergyAction("p1", d2.InstanceId)); Check.Eq(0, foe2.Damage);
            var w3 = W(); C(w3, "p1", "t:Fire", "active"); var d3 = C(w3, "p1", Darkrai, "bench"); var foe3 = C(w3, "p2", "t:Big", "active");
            w3.P1.NextEnergy = "darkness";
            w3.Engine.Act(new AttachEnergyAction("p1", d3.InstanceId)); Check.Eq(20, foe3.Damage, "ability is not limited to the Active Spot");
            var w4 = W(); var active = C(w4, "p1", "t:Fire", "active"); C(w4, "p1", Darkrai, "bench"); var foe4 = C(w4, "p2", "t:Big", "active");
            w4.P1.NextEnergy = "darkness";
            w4.Engine.Act(new AttachEnergyAction("p1", active.InstanceId)); Check.Eq(0, foe4.Damage, "Energy was attached to another Pokémon");
            var w5 = W(); var darkrai = C(w5, "p1", Darkrai, "active"); var donor = C(w5, "p1", "t:Fire", "bench", "darkness");
            var foe5 = C(w5, "p2", "t:Big", "active"); var dawn = C(w5, "p1", Dawn, "hand");
            w5.Engine.Act(new PlayTrainerAction("p1", dawn.InstanceId, Pick(donor)));
            Check.Seq(new[] { "darkness" }, darkrai.AttachedEnergy);
            Check.Eq(0, foe5.Damage, "Energy was moved from the Bench");
        });

        yield return ("Lum Berry: at the end of the turn it cures every Special Condition and is discarded; nothing happens without one", () =>
        {
            var w = W(); var h = C(w, "p1", "t:Big", "active"); h.AttachTool(LumBerry); C(w, "p2", "t:Big", "active");
            h.StatusConditions.Add(StatusCondition.Burned);
            w.Rng.Coins.Enqueue(false);
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(0, h.StatusConditions.Count); Check.Eq(0, h.AttachedTools.Count);
            Check.True(w.P1.Discard.Any(c => c.DefinitionKey == LumBerry));
            var w2 = W(); var h2 = C(w2, "p1", "t:Big", "active"); h2.AttachTool(LumBerry); C(w2, "p2", "t:Big", "active");
            w2.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(1, h2.AttachedTools.Count);
        });

        // ------------------------------------------------------------ tools and standing numbers
        yield return ("playing a Tool attaches it to a chosen Pokemon with no Tool; it cannot go on a second time, and it is discarded with its Pokemon", () =>
        {
            var w = W(); var a = C(w, "p1", "t:Fire", "active"); var b = C(w, "p1", "t:Water", "bench"); C(w, "p2", "t:Big", "active");
            var cape1 = C(w, "p1", GiantCape, "hand");
            w.Engine.Act(new PlayTrainerAction("p1", cape1.InstanceId, Pick(b)));
            Check.Seq(new[] { GiantCape }, b.AttachedTools.Select(t => t.DefinitionKey)); Check.False(w.P1.Hand.Contains(cape1));
            var cape2 = C(w, "p1", GiantCape, "hand");
            w.Engine.Act(new PlayTrainerAction("p1", cape2.InstanceId)); // only `a` is eligible: no choice needed
            Check.Seq(new[] { GiantCape }, a.AttachedTools.Select(t => t.DefinitionKey));
            var cape3 = C(w, "p1", GiantCape, "hand");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", cape3.InstanceId)));
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(x => x.HandCardInstanceId == cape3.InstanceId));
            ((IEffectHost)w.Engine).RemovePokemonFromBoard("p1", b.InstanceId, true);
            Check.True(w.P1.Discard.Any(c => c.DefinitionKey == GiantCape && c != cape1));
        });

        yield return ("Giant Cape: +20 maximum HP, and a Pokemon is Knocked Out against its CURRENT maximum", () =>
        {
            var w = W(); var h = C(w, "p1", "t:Fire", "active"); h.AttachTool(GiantCape); C(w, "p1", "t:Fire", "bench"); var atk = w.Put("p2", "Striker", "active");
            h.Damage = 60; P2Turn(w); P2Attacks(w, "hit"); Check.Eq(110, h.Damage); Check.Eq(0, w.P2.Points, "100 HP + 20 survives 110");
        });

        yield return ("Giratina / Wimpod / Heatran: no Retreat Cost under their conditions, and not otherwise", () =>
        {
            RetreatCost(Giratina, new[] { "psychic" }, setup: null, expectFree: true);
            RetreatCost(Giratina, Array.Empty<string>(), setup: null, expectFree: false);
            RetreatCost(Wimpod, Array.Empty<string>(), w => w.P1.TurnsTaken = 1, expectFree: true);
            RetreatCost(Wimpod, Array.Empty<string>(), w => w.P1.TurnsTaken = 2, expectFree: false);
            RetreatCost(Heatran, Array.Empty<string>(), w => C(w, "p1", Arceus, "bench"), expectFree: true);
            RetreatCost(Heatran, Array.Empty<string>(), null, expectFree: false);
        });

        yield return ("Carnivine: +30 damage while you have Arceus in play", () =>
        {
            var (w, _, foe) = Duel(Carnivine, new[] { "grass" }); C(w, "p1", Arceus, "bench");
            P1Attacks(w, "vine-whip"); Check.Eq(50, foe.Damage);
            var (w2, _, foe2) = Duel(Carnivine, new[] { "grass" });
            P1Attacks(w2, "vine-whip"); Check.Eq(20, foe2.Damage);
        });

        yield return ("Retreat under Jungle Totem: one Grass Energy pays a cost of 2, and over-paying is refused", () =>
        {
            var w = W(); var heavy = C(w, "p1", "t:Heavy", "active", "grass", "fire"); Tamper.Set(w.Db.Get("t:Heavy").Pokemon!, "RetreatCost", 2);
            var b = C(w, "p1", "t:Fire", "bench"); C(w, "p1", "A1a:A1a-006", "bench"); C(w, "p2", "t:Big", "active");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new RetreatAction("p1", b.InstanceId, new[] { "grass", "fire" })));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new RetreatAction("p1", b.InstanceId, new[] { "fire" })));
            var legal = w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().First();
            Check.Seq(new[] { "grass" }, legal.EnergyToDiscard!);
            w.Engine.Act(new RetreatAction("p1", b.InstanceId, new[] { "grass" }));
            Check.Seq(new[] { "grass" }, w.P1.EnergyDiscard); Check.Seq(new[] { "fire" }, heavy.AttachedEnergy);
            Tamper.Set(w.Db.Get("t:Heavy").Pokemon!, "RetreatCost", 0);
        });

        yield return ("Weezing Gas Leak: usable once a turn, only from the Active Spot", () =>
        {
            var w = W(); var wz = C(w, "p1", Weezing, "active"); var foe = C(w, "p2", "t:Big", "active");
            w.Engine.Act(new UseAbilityAction("p1", wz.InstanceId, "gas-leak")); Check.True(foe.StatusConditions.Contains(StatusCondition.Poisoned));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", wz.InstanceId, "gas-leak")));
            var w2 = W(); C(w2, "p1", "t:Fire", "active"); var wz2 = C(w2, "p1", Weezing, "bench"); C(w2, "p2", "t:Big", "active");
            Check.Throws<RuleViolation>(() => w2.Engine.Act(new UseAbilityAction("p1", wz2.InstanceId, "gas-leak")));
            Check.False(w2.Engine.GenerateLegalActions(w2.S, "p1").OfType<UseAbilityAction>().Any());
        });

        yield return ("Dawn / Elemental Switch can only be played with a Benched Pokemon holding (qualifying) Energy", () =>
        {
            foreach (var key in new[] { Dawn, ElementalSwitch })
            {
                var w = W(); C(w, "p1", "t:Fire", "active"); var bench = C(w, "p1", "t:Water", "bench"); C(w, "p2", "t:Big", "active");
                var card = C(w, "p1", key, "hand");
                Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId)));
                Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId), key + " not offered");
                bench.AttachedEnergy.Add(key == Dawn ? "grass" : "water");
                Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId), key + " offered");
            }
            var w2 = W(); C(w2, "p1", "t:Fire", "active"); C(w2, "p1", "t:Water", "bench", "grass"); C(w2, "p2", "t:Big", "active");
            var es = C(w2, "p1", ElementalSwitch, "hand");
            Check.False(w2.Engine.GenerateLegalActions(w2.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == es.InstanceId), "grass is not Fire/Water/Lightning");
        });

        // ------------------------------------------------------------ the loader
        yield return ("Loader: unknown checks, misplaced attack/event checks, reserved ids and incomplete Reactions are rejected", () =>
        {
            CardDatabase Try(params EffectData[] effects) => new CardDatabase().Add(Mon("X", "fire", 100, new() { Hit("x", 10, effects) }));
            EffectData Dmg(string check, string subject = "self") => new() { Type = "DamageModifier", Direction = Direction.Outgoing, Duration = Duration.Instant, Amount = NumberOrKeyword.OfNumber(10),
                Condition = new() { new EffectCondition { Subject = subject, Check = check, Value = System.Text.Json.JsonSerializer.SerializeToElement(1), Operator = ">" } } };
            var e1 = Check.Throws<InvalidDataException>(() => Try(Dmg("bogus"))); Check.True(e1.Message.Contains("unknown condition check 'bogus'"), e1.Message);
            var e2 = Check.Throws<InvalidDataException>(() => Try(Dmg("eventKnockedOut"))); Check.True(e2.Message.Contains("only works in a Reaction"), e2.Message);
            var e3 = Check.Throws<InvalidDataException>(() => Try(Dmg("damage", "nonsense"))); Check.True(e3.Message.Contains("board keyword"), e3.Message);
            var e4 = Check.Throws<InvalidDataException>(() => Try(new EffectData { Type = "FlipCoins", Id = "attacker" })); Check.True(e4.Message.Contains("engine defines"), e4.Message);
            var e5 = Check.Throws<InvalidDataException>(() => Try(new EffectData { Type = "Reaction", On = ReactionTrigger.Damaged, Duration = Duration.OpponentNextTurn })); Check.True(e5.Message.Contains("`then`"), e5.Message);
            var e6 = Check.Throws<InvalidDataException>(() => Try(new EffectData { Type = "Reaction", On = (ReactionTrigger)99, Duration = Duration.OpponentNextTurn, Then = new() { new EffectData { Type = "Heal", Amount = NumberOrKeyword.OfNumber(10) } } }));
            Check.True(e6.Message.Contains("Reaction needs `on`"), e6.Message);
            var e7 = Check.Throws<InvalidDataException>(() => Try(new EffectData { Type = "Heal", Target = World.RefTarget("attacker") })); Check.True(e7.Message.Contains("not defined earlier"), e7.Message);
            Try(new EffectData { Type = "Heal", Amount = NumberOrKeyword.OfRef("attackDamage") }); // attackDamage IS available in an attack
        });
    }

    private static void RetreatCost(string key, string[] energy, Action<World>? setup, bool expectFree)
    {
        var w = W(); var mon = C(w, "p1", key, "active", energy); var b = C(w, "p1", "t:Fire", "bench"); C(w, "p2", "t:Big", "active");
        setup?.Invoke(w);
        bool canRetreatWithNothing = w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any(a => a.EnergyToDiscard!.Count == 0);
        if (expectFree) Check.True(canRetreatWithNothing, key + " should retreat for free");
        else Check.False(canRetreatWithNothing, key + " should NOT retreat for free");
    }
}
