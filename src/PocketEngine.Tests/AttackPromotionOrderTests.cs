using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// All of an attack's damage lands before a Knocked Out Active Pokemon is replaced: the replacement was on the Bench when "10 damage to each of your opponent's Benched Pokemon" was
/// dealt, so it takes that damage like the rest. (The replacement used to come up in between and take none.)
/// </summary>
public static class AttackPromotionOrderTests
{
    private const string Articuno = "A1:A1-084";

    private static void Attack(World w, string id, string player = "p1")
    {
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction(player, id));
    }

    private static void Answer(World w, CardInstance pick) => w.Engine.Act(new SubmitChoiceAction(w.S.PendingChoice!.PlayerId, ChoiceResponse.ForInstance(w.S.PendingChoice.ContextId, pick.InstanceId)));

    /// <summary>p1's Articuno ex can Knock Out p2's Frail; p2 has the given Pokemon on the Bench.</summary>
    private static (World w, List<CardInstance> bench) Blizzard(params string[] benched)
    {
        var w = NewWorld();
        Real(w, "p1", Articuno, "active", "water", "water", "water");
        w.Put("p2", "Frail", "active");
        return (w, benched.Select(b => w.Put("p2", b, "bench")).ToList());
    }

    private static int SeqOf(World w, int from, string type) => w.Events.GetLog().Skip(from).First(e => e.Type == type).Seq;
    private static int LastSeqOf(World w, int from, string type) => w.Events.GetLog().Skip(from).Last(e => e.Type == type).Seq;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Articuno ex's Blizzard Knocks Out the Active: the only Benched Pokemon takes its 10 damage and is promoted after it", () =>
        {
            var (w, bench) = Blizzard("Big");
            int from = w.Events.Count;
            Attack(w, "blizzard");
            Check.Eq(bench[0].InstanceId, w.P2.Active!.InstanceId); Check.Eq(10, bench[0].Damage, "the promoted Pokemon was on the Bench when the damage landed");
            Check.True(SeqOf(w, from, "PokemonKnockedOut") < LastSeqOf(w, from, "DamageApplied") && LastSeqOf(w, from, "DamageApplied") < SeqOf(w, from, "ActivePromoted"), "Knock Out, Bench damage, promotion");
            Check.True(SeqOf(w, from, "ActivePromoted") < SeqOf(w, from, "TurnEnded"), "the turn ends after the promotion");
            Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("Articuno ex's Blizzard with several Benched Pokemon: all of them are damaged by the time the owner is asked who comes up", () =>
        {
            var (w, bench) = Blizzard("Big", "Water", "Grass");
            Attack(w, "blizzard");
            Check.Eq("p2", w.S.PendingChoice!.PlayerId); Check.Seq(new[] { 10, 10, 10 }, bench.Select(b => b.Damage));
            Answer(w, bench[1]);
            Check.Eq(bench[1].InstanceId, w.P2.Active!.InstanceId); Check.Seq(new[] { 10, 10, 10 }, bench.Select(b => b.Damage), "nothing is dealt twice");
            Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("Bench damage that Knocks Out a Benched Pokemon too: it is not on offer as the replacement, and each Knock Out scores", () =>
        {
            var (w, bench) = Blizzard("Frail", "Big", "Water");
            bench[0].Damage = w.Db.Get(bench[0].DefinitionKey).InPlayPokemon!.Hp - 10;
            Attack(w, "blizzard");
            Check.Eq(2, w.P1.Points); Check.Seq(new[] { bench[1].InstanceId, bench[2].InstanceId }, w.S.PendingChoice!.Options);
        });

        yield return ("Bench damage that Knocks Out the whole Bench after the Active: nobody is promoted and the game is over", () =>
        {
            var (w, bench) = Blizzard("Frail");
            bench[0].Damage = w.Db.Get(bench[0].DefinitionKey).InPlayPokemon!.Hp - 10;
            int from = w.Events.Count;
            Attack(w, "blizzard");
            Check.Eq(GameStatus.Finished, w.S.Status); Check.Eq("p1", w.S.WinnerId);
            Check.False(w.Events.GetLog().Skip(from).Any(e => e.Type == "ActivePromoted"));
        });

        yield return ("Both Active Pokemon Knocked Out by one attack (recoil): both players promote once it is over, the attacker first, and only then the turn ends", () =>
        {
            var w = new World(db => db.Add(Mon("Bomber", "fire", 50, new() { Hit("boom", 500, E("Damage", "self", amount: 500)) })));
            w.Put("p1", "Bomber", "active"); w.Put("p2", "Fire", "active");
            var a = w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench"); var b = w.Put("p2", "Fire", "bench"); w.Put("p2", "Water", "bench");
            Attack(w, "boom");
            Check.True(w.P1.Active == null && w.P2.Active == null); Check.Eq("p1", w.S.PendingChoice!.PlayerId);
            Answer(w, a);
            Check.Eq("p2", w.S.PendingChoice!.PlayerId); Check.Eq("p1", w.S.ActivePlayerId, "still p1's turn");
            Answer(w, b);
            Check.True(w.S.PendingChoice == null && w.P1.Active == a && w.P2.Active == b); Check.Eq("p2", w.S.ActivePlayerId); Check.Eq(1, w.Log("TurnEnded").Count());
        });

        yield return ("A save made while the attacker picks the Benched target, with the opponent's Active already Knocked Out, plays on the same way", () =>
        {
            string Play(bool viaSave)
            {
                var w = NewWorld();
                Real(w, "p1", "Pheromosa", "active", "grass"); w.Put("p2", "Frail", "active");
                var a = w.Put("p2", "Water", "bench"); var c = w.Put("p2", "Fire", "bench");
                Attack(w, "jump-blues");
                Check.Eq("p1", w.S.PendingChoice!.PlayerId); Check.True(w.P2.Active == null);
                var engine = w.Engine;
                if (viaSave)
                {
                    engine = new RulesEngine(LoadRuleset(), w.Db, new EventBus(), new ScriptedRng()) { VerifyInvariants = true, AllowScenarios = true };
                    engine.Load(w.Engine.Save());
                }
                engine.PerformAction(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(engine.State.PendingChoice!.ContextId, c.InstanceId)));
                Check.Eq("p2", engine.State.PendingChoice!.PlayerId);
                engine.PerformAction(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(engine.State.PendingChoice!.ContextId, a.InstanceId)));
                var p2 = engine.State.Player("p2");
                return $"{p2.Active!.DefinitionKey} {string.Join(",", p2.Bench.Select(m => m.Damage))} {engine.State.ActivePlayerId} {engine.State.TurnNumber}";
            }
            Check.Eq(Play(false), Play(true));
        });

        yield return ("A save from before AttackOverFrame, paused on the promotion inside an attack, still deals the rest of the attack and ends the turn once", () =>
        {
            var (w, bench) = Blizzard("Big", "Water");
            Attack(w, "blizzard");
            // The old shape: the rest of the attack waits as an effects frame whose follow-up ends the turn, and no AttackOverFrame is there.
            foreach (var m in bench) m.Damage = 0;
            var ctx = new ResolutionSnapshot { ActingPlayerId = "p1", SourceInstanceId = w.P1.Active!.InstanceId, DeclaredOrigin = EffectOrigin.Attack };
            w.S.Continuations.Frames.Clear();
            w.S.Continuations.Frames.Add(new EffectsFrame(new EffectListRef(EffectListKind.AttackAfterDamage, w.P1.Active.DefinitionKey, "blizzard"), 0, new FollowUp(FollowUpKind.AttackEndTurn), ctx));
            Answer(w, bench[0]);
            Check.Eq(0, bench[0].Damage); Check.Eq(10, bench[1].Damage); Check.Eq("p2", w.S.ActivePlayerId); Check.Eq(1, w.Log("TurnEnded").Count());
        });
    }
}
