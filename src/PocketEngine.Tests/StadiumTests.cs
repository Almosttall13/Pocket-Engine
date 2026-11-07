using System.Globalization;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Stadiums: the REAL card files (Training Area B2-153, Starting Plains B2-154, Peculiar Plaza B2-155) through the real engine, and the rules a Stadium
/// brings with it - one slot for the whole table, a replaced Stadium goes to its owner's discard pile as the same card, and a Stadium whose effect was keeping
/// a Pokemon alive (+20 HP) takes that with it when it leaves.
/// </summary>
public static class StadiumTests
{
    private static CardDefinition Mon2(string name, string type, int hp, PokemonStage stage = PokemonStage.Basic, int retreat = 0, List<AttackDefinition>? attacks = null) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition
        {
            Hp = hp, Stage = stage, EvolvesFrom = stage == PokemonStage.Basic ? null : "Fire", Types = new() { type }, RetreatCost = retreat, Attacks = attacks ?? new(),
        },
    };

    private static World SW() => NewWorld(db =>
    {
        db.Add(Mon2("EvoHitter", "fire", 100, PokemonStage.Stage1, attacks: new() { Hit("hit", 50) }));
        db.Add(Mon2("Evo2Hitter", "fire", 100, PokemonStage.Stage2, attacks: new() { Hit("hit", 50) }));
        db.Add(Mon2("PsyBasic", "psychic", 100, retreat: 3));
        db.Add(Mon2("PsyOne", "psychic", 100, retreat: 1));
        db.Add(Mon2("PsyEvo", "psychic", 100, PokemonStage.Stage1, retreat: 3));
        db.Add(Mon2("FireBasic3", "fire", 100, retreat: 3));
    });

    /// <summary>Puts the named real Stadium into `player`'s hand and plays it, the way a player would.</summary>
    private static CardInstance Play(World w, string player, string stadiumName)
    {
        var card = Real(w, player, stadiumName, "hand");
        w.Engine.Act(new PlayTrainerAction(player, card.InstanceId));
        return card;
    }

    private static void ItsTurn(World w, string player) { w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; w.S.TurnNumber += 1; }

    private static int MaxHp(World w, CardInstance mon) => Modifiers.MaxHp(w.Ctx(mon.OwnerId, mon.InstanceId), mon);

    private static int RetreatMod(World w, CardInstance mon) => Modifiers.Sum(w.Ctx(mon.OwnerId, mon.InstanceId), mon, ModifierChannel.RetreatCost);

    private static string StadiumJson(string effects) =>
        "{\"setId\":\"js\",\"setVersion\":1,\"cards\":[{\"id\":\"S\",\"name\":\"S\",\"cardType\":\"trainer\",\"trainer\":{\"kind\":\"stadium\",\"effects\":[" + effects + "]}}]}";

    public static IEnumerable<(string Name, Action Body)> All()
    {
        // ------------------------------------------------------------ the one-slot rule (the bug: a replaced Stadium vanished)
        yield return ("Stadium: playing a second one discards the first to ITS OWNER's discard pile, as the same card, and the register stays sound", () =>
        {
            var w = SW(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var first = Play(w, "p1", "Training Area");
            Check.Eq(first.InstanceId, w.S.StadiumInPlay!.InstanceId);
            Check.False(w.P1.Hand.Contains(first), "it left the hand");

            ItsTurn(w, "p2");
            var second = Play(w, "p2", "Peculiar Plaza");
            Check.Eq(second.InstanceId, w.S.StadiumInPlay!.InstanceId, "the new Stadium is in play");
            Check.Eq(second.DefinitionKey, w.S.StadiumInPlay!.DefinitionKey);
            Check.Eq("p2", w.S.StadiumInPlay!.OwnerId);
            var lost = w.P1.Discard.SingleOrDefault(c => c.InstanceId == first.InstanceId);
            Check.True(lost != null, "the replaced Stadium is in p1's discard pile (its owner's), not p2's and not gone");
            Check.Eq(first.DefinitionKey, lost!.DefinitionKey);
            Check.Eq(0, w.P2.Discard.Count);
            var ev = w.Log("StadiumDiscarded").Single();
            Check.Eq(first.InstanceId, (string?)ev.Payload["instanceId"]);
            Check.Eq(second.InstanceId, (string?)ev.Payload["replacedBy"]);
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));
        });

        yield return ("Stadium: it needs no target (always offered), and only one may be played a turn", () =>
        {
            var w = SW(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var a = Real(w, "p1", "Training Area", "hand"); var b = Real(w, "p1", "Peculiar Plaza", "hand");
            w.Engine.RebaselineInvariants();
            Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(x => x.HandCardInstanceId == a.InstanceId));
            w.Engine.Act(new PlayTrainerAction("p1", a.InstanceId));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", b.InstanceId)));
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(x => x.HandCardInstanceId == b.InstanceId));
            Check.Eq(a.InstanceId, w.S.StadiumInPlay!.InstanceId, "the refused play changed nothing");
        });

        yield return ("Stadium: a Stadium with the SAME NAME as the one in play is refused (either owner), and never offered; a different one still replaces", () =>
        {
            var w = SW(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var first = Play(w, "p1", "Training Area");
            // the same player, next turn
            ItsTurn(w, "p1"); w.P1.StadiumsPlayedThisTurn = 0;
            var again = Real(w, "p1", "Training Area", "hand");
            w.Engine.RebaselineInvariants();
            Check.True(!w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(x => x.HandCardInstanceId == again.InstanceId), "not offered");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", again.InstanceId)));
            Check.Eq(first.InstanceId, w.S.StadiumInPlay!.InstanceId, "the refused play changed nothing");
            Check.True(w.P1.Hand.Contains(again), "and the card stayed in hand");
            // the opponent, holding the same card
            ItsTurn(w, "p2");
            var theirs = Real(w, "p2", "Training Area", "hand");
            w.Engine.RebaselineInvariants();
            Check.True(!w.Engine.GenerateLegalActions(w.S, "p2").OfType<PlayTrainerAction>().Any(x => x.HandCardInstanceId == theirs.InstanceId));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p2", theirs.InstanceId)));
            // a different name replaces it, and then the old name is playable again
            Play(w, "p2", "Peculiar Plaza");
            ItsTurn(w, "p1"); w.P1.StadiumsPlayedThisTurn = 0;
            Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(x => x.HandCardInstanceId == again.InstanceId), "Training Area is legal again once it left play");
        });

        // ------------------------------------------------------------ Training Area
        yield return ("Training Area: +10 damage from a Stage 1 attacker to the opponent's Active, for either player; Basics and Stage 2s get nothing", () =>
        {
            foreach (var (attacker, withStadium, expected) in new[] { ("EvoHitter", false, 50), ("EvoHitter", true, 60), ("Evo2Hitter", true, 50), ("Striker", true, 50) })
            {
                var w = SW(); w.Put("p1", attacker, "active"); var foe = w.Put("p2", "Big", "active");
                if (withStadium) Play(w, "p1", "Training Area");
                w.Engine.Act(new AttackAction("p1", "hit"));
                Check.Eq(expected, foe.Damage, $"{attacker}, Stadium in play: {withStadium}");
            }

            var both = SW(); var mine = both.Put("p1", "EvoHitter", "active"); var theirs = both.Put("p2", "EvoHitter", "active");
            Play(both, "p1", "Training Area"); // p1's Stadium helps p2's Stage 1 just the same
            both.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(60, theirs.Damage);
            Check.Eq("p2", both.S.ActivePlayerId);
            both.Engine.Act(new AttackAction("p2", "hit"));
            Check.Eq(60, mine.Damage, "the opponent's Stage 1 gets the bonus too");
        });

        // ------------------------------------------------------------ Starting Plains
        yield return ("Starting Plains: each Basic in play, both players', gets +20 HP; evolved Pokemon do not", () =>
        {
            var w = SW();
            var basic = w.Put("p1", "Fire", "active"); var evo = w.Put("p1", "EvoHitter", "bench"); var foeBasic = w.Put("p2", "Water", "active");
            Check.Eq(100, MaxHp(w, basic));
            Play(w, "p1", "Starting Plains");
            Check.Eq(120, MaxHp(w, basic)); Check.Eq(100, MaxHp(w, evo)); Check.Eq(120, MaxHp(w, foeBasic));
        });

        yield return ("Starting Plains: a Basic is Knocked Out against its CURRENT maximum - 110 damage on 100 + 20 HP survives", () =>
        {
            var w = SW(); w.Put("p1", "Striker", "active"); var foe = w.Put("p2", "Water", "active"); w.Put("p2", "Fire", "bench");
            foe.Damage = 60;
            Play(w, "p1", "Starting Plains");
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(110, foe.Damage); Check.Eq(0, w.P1.Points, "100 + 20 HP survives 110");
        });

        yield return ("Starting Plains: when it is replaced, a Basic whose damage the bonus was covering is Knocked Out, and the opponent scores", () =>
        {
            var w = SW(); w.Put("p1", "Fire", "active"); var weak = w.Put("p1", "Fire", "bench"); w.Put("p2", "Water", "active");
            var plains = Play(w, "p1", "Starting Plains");
            weak.Damage = 110; // fine at 120 HP
            ItsTurn(w, "p2");
            Play(w, "p2", "Training Area");
            Check.False(w.P1.Bench.Contains(weak), "110 damage on a 100 HP Basic: Knocked Out when the +20 left");
            Check.Eq(1, w.P2.Points);
            Check.True(w.P1.Discard.Any(c => c.InstanceId == weak.InstanceId), "the Knocked-Out Pokemon is in its owner's discard pile");
            Check.True(w.P1.Discard.Any(c => c.InstanceId == plains.InstanceId), "and so is the Stadium");
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));
        });

        yield return ("Starting Plains: discarded by an effect, it takes its +20 HP with it the same way", () =>
        {
            var w = SW(); var attacker = w.Put("p1", "Striker", "active"); w.Put("p2", "Water", "active"); var weak = w.Put("p2", "Fire", "bench");
            Play(w, "p1", "Starting Plains");
            weak.Damage = 110;
            var discard = new EffectData
            {
                Type = "Discard",
                Target = new EffectTarget { Spec = new QueryTarget(
                    new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { "stadium" }), Owner = "self" },
                    new SelectionSpec { Cardinality = new ExactlyCardinality(1) }) },
            };
            var (last, remaining) = w.Run(w.Ctx("p1", attacker.InstanceId), discard);
            Check.False(last.IsPaused); Check.True(remaining == null);
            Check.True(w.S.StadiumInPlay == null);
            Check.False(w.P2.Bench.Contains(weak), "Knocked Out once the Stadium was gone");
            Check.Eq(1, w.P1.Points);
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));
        });

        // ------------------------------------------------------------ Peculiar Plaza
        yield return ("Peculiar Plaza: Psychic Pokemon of either player, at any stage, have a Retreat Cost 2 less; other types are untouched", () =>
        {
            var w = SW();
            var psy = w.Put("p1", "PsyBasic", "active", "psychic"); var fire = w.Put("p1", "Fire", "bench"); var psyEvo = w.Put("p1", "PsyEvo", "bench");
            var foePsy = w.Put("p2", "PsyBasic", "active"); var foeFire = w.Put("p2", "FireBasic3", "bench");
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any(), "a cost of 3 with one Energy attached: no retreat");
            Play(w, "p1", "Peculiar Plaza");
            Check.Eq(-2, RetreatMod(w, psy)); Check.Eq(-2, RetreatMod(w, psyEvo)); Check.Eq(-2, RetreatMod(w, foePsy));
            Check.Eq(0, RetreatMod(w, fire)); Check.Eq(0, RetreatMod(w, foeFire));

            var retreat = w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().First(r => r.BenchInstanceId == fire.InstanceId);
            Check.Eq(1, retreat.EnergyToDiscard!.Count, "3 - 2 = 1 Energy");
            w.Engine.Act(new RetreatAction("p1", fire.InstanceId, new[] { "psychic" }));
            Check.True(w.P1.Active == fire && w.P1.Bench.Contains(psy));
        });

        yield return ("Peculiar Plaza: the Retreat Cost is floored at 0, and the effect ends when the Stadium is replaced", () =>
        {
            var w = SW(); w.Put("p1", "PsyOne", "active"); w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "active");
            bool FreeRetreat() => w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any(a => a.EnergyToDiscard!.Count == 0);
            Check.False(FreeRetreat(), "cost 1, nothing attached");
            Play(w, "p1", "Peculiar Plaza");
            Check.True(FreeRetreat(), "1 - 2 floors at 0");
            ItsTurn(w, "p2");
            Play(w, "p2", "Training Area");
            ItsTurn(w, "p1");
            Check.False(FreeRetreat(), "Peculiar Plaza is gone, so is its discount");
        });

        // ------------------------------------------------------------ loading
        yield return ("loader: a Stadium's effects are standing effects - each needs binding 'global' and a channel a Stadium can feed", () =>
        {
            var noBinding = Check.Throws<InvalidDataException>(() => LoadJson(StadiumJson("{\"type\":\"HpModifier\",\"amount\":20}")));
            Check.True(noBinding.Message.Contains("global"), noBinding.Message);
            var wrongChannel = Check.Throws<InvalidDataException>(() => LoadJson(StadiumJson("{\"type\":\"EnergyMultiplier\",\"multiplier\":2,\"energyType\":\"grass\",\"binding\":\"global\"}")));
            Check.True(wrongChannel.Message.Contains("cannot feed"), wrongChannel.Message);
            var db = LoadJson(StadiumJson("{\"type\":\"HpModifier\",\"amount\":20,\"binding\":\"global\"}"));
            Check.True(db.Has("js:S"));
        });
    }
}

/// <summary>Seeds: a 64-bit seed must not silently lose its upper half, and every 32-bit seed must start exactly the stream it always did.</summary>
public static class RngSeedTests
{
    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Rng: every 32-bit seed (signed or unsigned) starts the same stream as before the fix", () =>
        {
            foreach (long seed in new long[] { 0, 1, 42, -1, -5, int.MaxValue, int.MinValue, uint.MaxValue })
                Check.Eq(unchecked((uint)seed).ToString(CultureInfo.InvariantCulture), new Rng(seed).Snapshot(), $"seed {seed}");
        });

        yield return ("Rng: seeds that differ only in their upper 32 bits start different streams (1 and 2^32+1 used to be identical)", () =>
        {
            var seeds = new long[] { 1, (1L << 32) + 1, (2L << 32) + 1, 1L << 32, 0, -(1L << 32) + 1 };
            var snapshots = seeds.Select(s => new Rng(s).Snapshot()).ToList();
            Check.Eq(seeds.Length, snapshots.Distinct().Count(), string.Join(", ", snapshots));
            Check.True(new Rng(1).Next() != new Rng((1L << 32) + 1).Next());
        });

        yield return ("Rng: a wide seed is still deterministic", () =>
        {
            long seed = 0x1234_5678_9ABC_DEF0;
            var a = new Rng(seed); var b = new Rng(seed);
            for (int i = 0; i < 20; i++) Check.Eq(a.Next(), b.Next());
        });
    }
}
