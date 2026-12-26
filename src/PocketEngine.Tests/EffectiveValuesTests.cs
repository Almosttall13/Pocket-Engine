using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;
using View = PocketEngine.Presentation;

namespace PocketEngine.Tests;

/// <summary>
/// The values a card face draws for a Pokemon in play come from the engine: Retreat Cost, each attack's cost and damage (and maximum HP, already on the view), with every
/// Tool, Ability, Stadium and timed effect applied - the same numbers retreating and attacking use. The App passes them to the face beside the printed ones, so a client can
/// draw the real value and mark it as changed. Fixtures are docs/cards/examples/cost-modifiers.json, whose rules are checked through admission in CostModifierTests.
/// </summary>
public static class EffectiveValuesTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "cost-modifiers.json")));
    private static CardInstance Place(World w, string owner, string name, string zone, params string[] energy)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner); c.AttachedEnergy.AddRange(energy);
        var p = w.S.Player(owner);
        switch (zone) { case "active": p.Active = c; break; case "bench": p.Bench.Add(c); break; default: p.Hand.Add(c); break; }
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static CardView Seen(World w, CardInstance card, string viewer = "p1") => w.Engine.ViewFor(viewer).Players.Values
        .SelectMany(p => p.AllBoardPokemon().Concat(p.Hand)).Single(c => c.InstanceId == card.InstanceId);
    private static AttackValuesView Attack(CardView card, string id) => card.Attacks.Single(a => a.AttackId == id);
    private static View.CardPresentation Projected(World w, CardInstance card, string viewer = "p1")
    {
        var board = new BattlefieldProjector(w.Db, World.LoadRuleset()).Project(new SeatUpdate(w.Engine.ViewFor(viewer), [], 0, null));
        return new[] { board.Player, board.Opponent }.SelectMany(p => new[] { p.Active }.Concat(p.Bench)).Select(s => s.Pokemon)
            .Concat(board.Hand.Cards).Single(c => c?.InstanceId == card.InstanceId)!;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Effective values: with nothing in play a Pokemon's view carries its printed Retreat Cost, attack costs and damage, and the face says nothing changed", () =>
        {
            var w = Table();
            var me = Place(w, "p1", "Heavy Hitter", "active"); Place(w, "p2", "Water Pup", "active");
            var seen = Seen(w, me);
            Check.Eq(1, seen.RetreatCost);
            Check.Seq(["big", "small"], seen.Attacks.Select(a => a.AttackId));
            Check.Seq([EnergyType.Fire, EnergyType.Colorless, EnergyType.Colorless], Attack(seen, "big").Cost);
            Check.Eq(70, Attack(seen, "big").Damage);
            var face = Projected(w, me).Face!;
            Check.Eq(1, face.ShownRetreatCost); Check.False(face.RetreatCostChanged);
            Check.True(face.Attacks.All(a => !a.CostChanged && !a.DamageChanged));
            Check.Eq(70, face.Attacks[0].ShownDamage);
        });

        yield return ("Effective values: a card in the hand has no in-play values, so its face shows what is printed", () =>
        {
            var w = Table();
            Place(w, "p1", "Water Pup", "active"); Place(w, "p2", "Water Pup", "active");
            var held = Place(w, "p1", "Beldum Pair", "hand");
            var seen = Seen(w, held);
            Check.Eq<int?>(null, seen.RetreatCost); Check.Eq(0, seen.Attacks.Count);
            var face = Projected(w, held).Face!;
            Check.Eq<int?>(null, face.EffectiveRetreatCost); Check.Eq(3, face.ShownRetreatCost); Check.False(face.RetreatCostChanged);
        });

        yield return ("Effective values: Retreat Cost lowered by a Bench Ability (Shaymin) and by an Item this turn (Leaf Run) is the value retreating charges", () =>
        {
            var w = Table();
            var hitter = Place(w, "p1", "Heavy Hitter", "active"); Place(w, "p1", "Shaymin Breeze", "bench"); Place(w, "p2", "Water Pup", "active");
            Check.Eq(0, Seen(w, hitter).RetreatCost, "1 - 1");
            var face = Projected(w, hitter).Face!;
            Check.Eq(1, face.RetreatCost, "printed stays printed"); Check.Eq(0, face.ShownRetreatCost); Check.True(face.RetreatCostChanged);

            var w2 = Table();
            var beldum = Place(w2, "p1", "Beldum Pair", "active", "metal"); Place(w2, "p1", "Water Pup", "bench"); Place(w2, "p2", "Water Pup", "active");
            var leaf = Place(w2, "p1", "Leaf Run", "hand");
            Check.Eq(3, Seen(w2, beldum).RetreatCost);
            w2.Engine.Act(new PlayTrainerAction("p1", leaf.InstanceId));
            Check.Eq(1, Seen(w2, beldum).RetreatCost, "3 - 2 this turn");
            Check.Eq(1, w2.Engine.RetreatPayments("p1").Single().Count, "the face and the retreat agree");
            Check.Eq(1, Seen(w2, beldum, "p2").RetreatCost, "the opponent sees the same value");
        });

        yield return ("Effective values: an opposing passive raises an attack's cost on the face (Goomy: [C] becomes [C][C]), and the opponent's view agrees", () =>
        {
            var w = Table();
            var hitter = Place(w, "p1", "Heavy Hitter", "active"); Place(w, "p2", "Goomy Gum", "active");
            Check.Seq([EnergyType.Colorless, EnergyType.Colorless], Attack(Seen(w, hitter), "small").Cost);
            Check.Seq([EnergyType.Colorless, EnergyType.Colorless], Attack(Seen(w, hitter, "p2"), "small").Cost);
            var row = Projected(w, hitter).Face!.Attacks.Single(a => a.Id == "attack:small");
            Check.Eq(1, row.Cost.Length, "printed stays printed"); Check.Eq(2, row.ShownCost.Length); Check.True(row.CostChanged); Check.False(row.DamageChanged);
        });

        yield return ("Effective values: an alternative cost whose condition holds is drawn as the cost (Boltund: 1 [L] while damaged)", () =>
        {
            var w = Table();
            var boltund = Place(w, "p1", "Boltund Spark", "active"); Place(w, "p2", "Water Pup", "active");
            Check.Eq(3, Attack(Seen(w, boltund), "charge").Cost.Count, "undamaged: the printed cost");
            boltund.Damage = 10;
            Check.Seq([EnergyType.Lightning], Attack(Seen(w, boltund), "charge").Cost);
            Check.True(Projected(w, boltund).Face!.Attacks.Single().CostChanged);
        });

        yield return ("Effective values: the attacker's own bonuses change the damage drawn (Lucario: +20 for Fighting), and only for an attack that prints damage", () =>
        {
            var w = Table();
            var pup = Place(w, "p1", "Fighter Pup", "active"); Place(w, "p1", "Lucario Boost", "bench");
            var foe = Place(w, "p2", "Heavy Hitter", "active");
            Check.Eq(30, Attack(Seen(w, pup), "hit").Damage);
            var row = Projected(w, pup).Face!.Attacks.Single();
            Check.Eq(10, row.PrintedDamage); Check.Eq(30, row.ShownDamage); Check.True(row.DamageChanged);
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(30, foe.Damage, "the face's number is what the attack did (no Weakness here)");

            var w2 = Table();
            var water = Place(w2, "p1", "Water Pup", "active"); Place(w2, "p1", "Lucario Boost", "bench"); Place(w2, "p2", "Heavy Hitter", "active");
            Check.Eq(10, Attack(Seen(w2, water), "hit").Damage, "a Water Pokemon is not helped");
            var oranguru = Place(w2, "p1", "Oranguru Slow", "bench");
            Check.Eq<int?>(null, Attack(Seen(w2, oranguru), "slow").Damage, "no printed damage: nothing to add to");
        });

        yield return ("Counted damage: an attack that prints none shows what it does for each thing it counts (50×), and one that hits a chosen, Benched, every or later target shows nothing", () =>
        {
            var w = new World(db => ReviewedCardTests.LoadRealCards(db));
            w.Put("p1", "Big", "active"); w.Put("p2", "Big", "active");
            var projector = new BattlefieldProjector(w.Db, World.LoadRuleset());
            var rows = new Dictionary<string, View.CardRowPresentation>();
            foreach (var card in w.Db.All().Where(c => c.Pokemon != null && c.SetId != "t"))
            {
                w.S.Player("p1").Bench.Clear(); w.S.Player("p1").Bench.Add(new CardInstance(card.Key, "p1")); w.Engine.RebaselineInvariants();
                var face = projector.Project(new SeatUpdate(w.Engine.ViewFor("p1"), [], 0, null)).Player.Bench.Select(s => s.Pokemon).Single(p => p != null)!.Face!;
                foreach (var row in face.Attacks) rows[card.Key + " " + row.Id["attack:".Length..]] = row;
            }
            // The nine and the seven of issue 113.
            foreach (var (attack, text) in new[]
            {
                ("A1:A1-026 double-horn", "50×"), ("A2:A2-098 double-scratch", "20×"), ("B4:B4-116 slam", "20×"), ("C2:C2-006 double-whip", "30×"), ("C2:C2-028 pin-missile", "40×"),
                ("C2:C2-042 triple-strike", "10×"), ("C2:C2-019 aqua-burst", "30×"), ("C2:C2-049 poltergeist", "40×"), ("P-C:P-C-011 sweets-overload", "40×"),
                ("A1:A1-106 thunder-spear", null), ("A1:A1-154 stretch-kick", null), ("C2:C2-013 alluring-fireball", null), ("B2a:B2a-003 flower-trick", null), ("C2:C2-003 petal-blizzard", null),
                ("C2:C2-047 devilish-hands", null), ("C2:C2-075 dragon-darts", null),
                // One figure counted twice (both Benches), and an attack that prints its damage and adds to it.
                ("A4a:A4a-020 crystal-waltz", "20×"),
            })
            {
                Check.Eq<string?>(text, rows[attack].ShownDamageText, attack); Check.Eq<string?>(text, rows[attack].PrintedDamageText, attack); Check.False(rows[attack].DamageChanged, attack);
            }
            // Every other attack: a printed number stays as it is, and only an attack without one is counted.
            foreach (var (attack, row) in rows)
                Check.True(row.PrintedDamage is > 0 ? row.DamagePer == null && row.PrintedDamageText == row.PrintedDamage.ToString() : row.DamagePer != null || row.PrintedDamageText == null, attack);
            Check.Eq(34, rows.Values.Count(r => r.DamagePer != null), "attacks whose damage is counted; a new card may add one");
        });
    }
}
