using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Reactions that change the outcome (docs/examples/interception.json): damage cut or prevented before it lands (Bastiodon, Togekiss, Mimikyu ex), a Pokemon that survives a lethal hit
/// (Conkeldurr, Hala), a Knockout that is worth less or more (Dusknoir, Iris) and what an attacker does when it Knocks something Out (Garchomp, Lucky Mittens, Iris). Everything is played through
/// real attacks, with the coin flips scripted both ways.
/// </summary>
public static class InterceptionTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "interception.json")));

    private static CardInstance Make(World w, string owner, string name) => new(w.Db.All().First(d => d.Name == name).Key, owner);
    private static CardInstance Active(World w, string owner, string name) { var c = Make(w, owner, name); w.S.Player(owner).Active = c; w.Engine.RebaselineInvariants(); return c; }
    private static CardInstance Bench(World w, string owner, string name) { var c = Make(w, owner, name); w.S.Player(owner).Bench.Add(c); w.Engine.RebaselineInvariants(); return c; }
    private static CardInstance Hand(World w, string owner, string name) { var c = Make(w, owner, name); w.S.Player(owner).Hand.Add(c); w.Engine.RebaselineInvariants(); return c; }
    private static void Attack(World w, string player, string attack) => w.Engine.Act(new AttackAction(player, attack));
    private static void Hit(World w, string owner, CardInstance victim, CardInstance by, int amount) => ((IEffectHost)w.Engine).ApplyDamage(owner, victim.InstanceId, amount, by.InstanceId, fromAttack: true);

    /// <summary>p1: a Striker (Active). p2: `defender` (Active) and a Benched Striker so that a Knockout has a replacement.</summary>
    private static (World, CardInstance striker, CardInstance foe) Duel(string defender, params bool[] coins)
    {
        var w = Table();
        var striker = Active(w, "p1", "Striker");
        var foe = Active(w, "p2", defender); Bench(w, "p2", "Striker");
        foreach (var c in coins) w.Rng.Coins.Enqueue(c);
        return (w, striker, foe);
    }

    public static void RegisterAll()
    {
        Test("interception: the example file loads", () => { Table(); });

        // ------------------------------------------------------------------ damage cut or prevented before it lands
        Test("interception (Bastiodon): heads takes 100 off the hit; tails leaves it alone", () =>
        {
            var (w, _, foe) = Duel("Shell Bulwark", true);
            Attack(w, "p1", "hit");
            Assert.Equal(0, foe.Damage, "60 - 100 is nothing");
            Assert.Equal(1, w.Log("DamageIntercepted").Count(), "reported");
            Assert.Equal(0, w.Log("DamageApplied").Count(), "nothing landed");
            var (w2, _, foe2) = Duel("Shell Bulwark", false);
            Attack(w2, "p1", "hit");
            Assert.Equal(60, foe2.Damage, "tails: the full hit");
        });

        Test("interception (Togekiss): heads prevents all of the damage, tails takes it", () =>
        {
            var (w, _, foe) = Duel("Halo Wyrm", true); Attack(w, "p1", "nuke");
            Assert.Equal(0, foe.Damage, "prevented"); Assert.True(w.P2.Active == foe, "and it was not Knocked Out");
            var (w2, _, foe2) = Duel("Halo Wyrm", false); Attack(w2, "p1", "hit");
            Assert.Equal(60, foe2.Damage);
        });

        Test("interception: a prevented hit is not damage - nothing reacts to it as a hit", () =>
        {
            var (w, _, foe) = Duel("Halo Wyrm", true);
            Attack(w, "p1", "hit");
            Assert.Equal(0, w.Log("ReactionTriggered").Count(e => e.Payload["event"]?.ToString() == "damaged"), "no `damaged` reaction for a hit that did nothing");
        });

        Test("interception (Mimikyu ex): only the FIRST hit by an attack is prevented; other damage does not use it up", () =>
        {
            var (w, striker, foe) = Duel("Veil Mimic");
            ((IEffectHost)w.Engine).ApplyDamage("p2", foe.InstanceId, 10, striker.InstanceId, fromAttack: false); // an ability's damage: not an attack
            Assert.Equal(10, foe.Damage);
            Hit(w, "p2", foe, striker, 60);
            Assert.Equal(10, foe.Damage, "the first attack's damage is prevented");
            Hit(w, "p2", foe, striker, 60);
            Assert.Equal(70, foe.Damage, "the second one lands");
        });

        Test("interception (Mimikyu ex): the used-up Disguise survives a save and load, and comes back when it leaves play and is played again", () =>
        {
            var (w, striker, foe) = Duel("Veil Mimic");
            Hit(w, "p2", foe, striker, 60);
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            var foe2 = w2.P2.Active!;
            Assert.Equal(1, foe2.AttackHitsTaken, "the count was saved");
            Hit(w2, "p2", foe2, w2.P1.Active!, 60);
            Assert.Equal(60, foe2.Damage, "so the second hit lands after the reload");
            foe2.ResetOnLeavingPlay();
            Assert.Equal(0, foe2.AttackHitsTaken, "a Pokemon that leaves play is new when it comes back");
        });

        // ------------------------------------------------------------------ surviving a lethal hit
        Test("interception (Conkeldurr): heads - not Knocked Out, left with 10 HP, and nobody scores; tails - Knocked Out as usual", () =>
        {
            var (w, _, foe) = Duel("Guts Bruiser", true);
            Attack(w, "p1", "nuke");
            Assert.True(w.P2.Active == foe, "still the Active Pokemon"); Assert.Equal(90, foe.Damage, "10 HP of 100 left");
            Assert.Equal(0, w.P1.Points, "no point"); Assert.Equal(1, w.Log("KnockoutAvoided").Count());
            var (w2, _, foe2) = Duel("Guts Bruiser", false);
            Attack(w2, "p1", "nuke");
            Assert.True(w2.P2.Active != foe2, "tails: Knocked Out and replaced"); Assert.Equal(1, w2.P1.Points);
        });

        Test("interception (Conkeldurr): a hit that does not Knock it Out never asks for the coin", () =>
        {
            var (w, _, foe) = Duel("Guts Bruiser");
            Attack(w, "p1", "hit");
            Assert.Equal(60, foe.Damage); Assert.Equal(0, w.Log("CoinsFlipped").Count(), "no coin was flipped");
        });

        Test("interception (Hala): the Supporter protects every Pokemon it names, for the opponent's next turn only", () =>
        {
            var w = Table();
            var sumo = Active(w, "p1", "Sumo Wrestler"); var crab = Bench(w, "p1", "Crab Wrestler"); var other = Bench(w, "p1", "Striker");
            var foe = Active(w, "p2", "Striker");
            var hala = Hand(w, "p1", "Rally Call");
            w.Engine.Act(new PlayTrainerAction("p1", hala.InstanceId));
            Assert.Equal(1, sumo.Reactions.Count, "the Active one is protected"); Assert.Equal(1, crab.Reactions.Count, "and so is the Benched one"); Assert.Equal(0, other.Reactions.Count, "a Pokemon it does not name is not");
            w.Engine.Act(new EndTurnAction("p1"));
            Attack(w, "p2", "nuke");
            Assert.True(w.P1.Active == sumo, "not Knocked Out"); Assert.Equal(90, sumo.Damage, "left with 10 HP");
            Assert.Equal(0, w.P2.Points, "no point");
        });

        Test("interception (Hala): without the Supporter the same hit Knocks it Out", () =>
        {
            var w = Table();
            var sumo = Active(w, "p1", "Sumo Wrestler"); Bench(w, "p1", "Striker"); Active(w, "p2", "Striker");
            w.Engine.Act(new EndTurnAction("p1"));
            Attack(w, "p2", "nuke");
            Assert.True(w.P1.Active != sumo, "Knocked Out"); Assert.Equal(1, w.P2.Points);
        });

        // ------------------------------------------------------------------ what a Knockout is worth
        Test("interception (Dusknoir): heads - the opponent gets no point for it; tails - they do", () =>
        {
            var (w, _, _) = Duel("Fade Ghost", true); Attack(w, "p1", "nuke");
            Assert.Equal(0, w.P1.Points, "no point"); Assert.Equal(1, w.Log("KnockoutPointsChanged").Count());
            var (w2, _, _) = Duel("Fade Ghost", false); Attack(w2, "p1", "nuke");
            Assert.Equal(1, w2.P1.Points);
        });

        Test("interception (Iris): one more point when the named Pokemon Knocks the Active Pokemon Out, this turn only", () =>
        {
            var w = Table();
            var axe = Active(w, "p1", "Axe Drake"); Active(w, "p2", "Striker"); Bench(w, "p2", "Striker"); Bench(w, "p2", "Striker");
            var iris = Hand(w, "p1", "Rival Coach");
            w.Engine.Act(new PlayTrainerAction("p1", iris.InstanceId));
            Attack(w, "p1", "nuke");
            Assert.Equal(2, w.P1.Points, "1 for the Knockout and 1 more");
        });

        Test("interception (Iris): a Knocked Out BENCHED Pokemon is not 'the Active Pokemon': no extra point", () =>
        {
            var w = Table();
            var axe = Active(w, "p1", "Axe Drake"); Active(w, "p2", "Striker"); var benched = Bench(w, "p2", "Striker");
            var iris = Hand(w, "p1", "Rival Coach");
            w.Engine.Act(new PlayTrainerAction("p1", iris.InstanceId));
            Hit(w, "p2", benched, axe, 500);
            Assert.Equal(1, w.P1.Points, "just the point for the Knockout");
        });

        Test("interception: Dusknoir's 'no points' wins over Iris's extra point", () =>
        {
            var w = Table();
            Active(w, "p1", "Axe Drake"); Active(w, "p2", "Fade Ghost"); Bench(w, "p2", "Striker"); w.Rng.Coins.Enqueue(true);
            w.Engine.Act(new PlayTrainerAction("p1", Hand(w, "p1", "Rival Coach").InstanceId));
            Attack(w, "p1", "nuke");
            Assert.Equal(0, w.P1.Points);
        });

        // ------------------------------------------------------------------ what the attacker does about it
        Test("interception (Garchomp): Knocking an opponent's Pokemon Out makes it immune to damage and effects of attacks next turn; a hit that does not Knock Out does not", () =>
        {
            var w = Table();
            var drake = Active(w, "p1", "Fang Drake"); Active(w, "p2", "Striker"); Bench(w, "p2", "Striker");
            Attack(w, "p1", "hit");
            Assert.Equal(0, drake.IncomingDamageImmunities.Count + drake.IncomingEffectImmunities.Count, "no Knockout, no protection");
            var w2 = Table();
            var drake2 = Active(w2, "p1", "Fang Drake"); Active(w2, "p2", "Striker"); Bench(w2, "p2", "Striker");
            Attack(w2, "p1", "nuke");
            Assert.Equal(1, drake2.IncomingDamageImmunities.Count, "immune to damage"); Assert.Equal(1, drake2.IncomingEffectImmunities.Count, "and to effects");
        });

        Test("interception (Lucky Mittens): the Tool's holder Knocking something Out draws its owner a card", () =>
        {
            var w = Table();
            var striker = Active(w, "p1", "Striker"); striker.AttachTool(w.Db.All().First(d => d.Name == "Lucky Glove").Key);
            Active(w, "p2", "Striker"); Bench(w, "p2", "Striker");
            int before = w.P1.Hand.Count;
            Attack(w, "p1", "nuke");
            Assert.Equal(before + 1, w.P1.Hand.Count, "drew a card");
            var w2 = Table(); var s2 = Active(w2, "p1", "Striker"); s2.AttachTool(w2.Db.All().First(d => d.Name == "Lucky Glove").Key); Active(w2, "p2", "Striker"); Bench(w2, "p2", "Striker");
            int before2 = w2.P1.Hand.Count;
            Attack(w2, "p1", "hit");
            Assert.Equal(before2, w2.P1.Hand.Count, "no Knockout, no card");
        });

        // ------------------------------------------------------------------ the loader
        Test("interception: the loader refuses the edit effects outside a Reaction, on the wrong event, and without their amount", () =>
        {
            string Load(string effects)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "weakness": "water", "retreatCost": 1, "attacks": [], "abilities": [ { "id": "go", "name": { "en": "Go" }, "usage": "passive", "effects": [ {{effects}} ], "text": { "en": "x" } } ] } } ] }""");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            Assert.Equal("", Load("""{ "type": "Reaction", "on": "damageIncoming", "then": [ { "type": "ReduceDamage", "amount": 20 } ] }"""));
            Assert.True(Load("""{ "type": "ReduceDamage", "amount": 20 }""").Contains("only works inside a Reaction"), "outside a Reaction");
            Assert.True(Load("""{ "type": "Reaction", "on": "damaged", "then": [ { "type": "ReduceDamage", "amount": 20 } ] }""").Contains("damageIncoming"), "wrong event");
            Assert.True(Load("""{ "type": "Reaction", "on": "damageIncoming", "then": [ { "type": "SurviveKnockout", "amount": 10 } ] }""").Contains("wouldBeKnockedOut"), "SurviveKnockout needs its own event");
            Assert.True(Load("""{ "type": "Reaction", "on": "damageIncoming", "then": [ { "type": "ReduceDamage" } ] }""").Contains("needs an `amount`"), "no amount");
            Assert.True(Load("""{ "type": "Reaction", "on": "knockedOut", "then": [ { "type": "KnockoutPoints", "amount": 0 } ] }""").Contains("KnockoutPoints needs"), "zero points");
            Assert.Equal("", Load("""{ "type": "Reaction", "on": "knockedOut", "then": [ { "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "KnockoutPoints", "amount": "all" } ] } ] }"""));
            Assert.True(Load("""{ "type": "Reaction", "on": "damaged", "then": [ { "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "ReduceDamage", "amount": 20 } ] } ] }""").Contains("damageIncoming"), "the rule reaches inside a coin flip");
        });
    }
}
