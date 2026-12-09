using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The Bench is numbered slots that keep their place (<see cref="BenchSlots"/>): a Pokemon goes into the slot the player picks, a gap stays a gap, a retreat trades
/// places, and the slots survive a save. The legal actions name one play per empty slot, so a client can let the player drop a card on any of them.
/// </summary>
public static class BenchSlotTests
{
    /// <summary>An empty table with p2's Active in place (every play needs the game to stay sound), p1 to act.</summary>
    private static World Table(Action<CardDatabase>? cards = null)
    {
        var w = Cards(cards);
        w.Put("p2", "Fire", "active");
        return w;
    }

    private static World Cards(Action<CardDatabase>? cards) => new(db =>
    {
        db.Add(World.Mon("Hitter", "fire", 100, new() { new AttackDefinition { Id = "hit", Damage = 50 } }));
        db.Add(new CardDefinition
        {
            Id = "Old Amber", Name = "Old Amber", CardType = CardType.Trainer,
            Trainer = new TrainerDefinition { Kind = TrainerKind.Item, PlayAsPokemon = new PokemonDefinition { Hp = 40, Stage = PokemonStage.Basic, Types = new() { "colorless" } } },
        });
        cards?.Invoke(db);
    });

    private static List<int> Slots(PlayerState p) => Enumerable.Range(0, p.Bench.Count).Select(p.Bench.SlotAt).ToList();

    public static void RegisterAll()
    {
        Test("bench slots: a Basic from the hand is offered once for each empty Bench slot, and goes into the slot it names", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active");
            var mon = w.Put("p1", "Water", "hand");
            var offered = w.Engine.GenerateLegalActions("p1").OfType<PlayBasicPokemonAction>().ToList();
            Check.Seq(new int?[] { 0, 1, 2 }, offered.Select(a => a.BenchSlot).ToList(), "one play per empty slot of a 3-slot Bench");
            w.Engine.Act(new PlayBasicPokemonAction("p1", mon.InstanceId, 2));
            Check.Eq(mon, w.P1.Bench.InSlot(2));
            Check.True(w.P1.Bench.InSlot(0) == null && w.P1.Bench.InSlot(1) == null, "the slots before it stay empty");
            var view = w.Engine.ViewFor("p1").Player("p1");
            Check.Seq(new[] { 2 }, view.BenchSlots.ToList(), "the view says which slot it is in");
            Check.Eq(mon.InstanceId, view.InBenchSlot(2)?.InstanceId);
        });

        Test("bench slots: only the empty slots are offered, gaps included, and a full Bench offers none", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active");
            var a = w.Put("p1", "Water", "hand"); var b = w.Put("p1", "Grass", "hand"); var c = w.Put("p1", "Fire", "hand");
            w.Engine.Act(new PlayBasicPokemonAction("p1", a.InstanceId, 1));
            Check.Seq(new int?[] { 0, 2 }, w.Engine.GenerateLegalActions("p1").OfType<PlayBasicPokemonAction>().Where(x => x.InstanceId == b.InstanceId).Select(x => x.BenchSlot).ToList());
            w.Engine.Act(new PlayBasicPokemonAction("p1", b.InstanceId, 2));
            w.Engine.Act(new PlayBasicPokemonAction("p1", c.InstanceId)); // no slot: the first empty one
            Check.Eq(c, w.P1.Bench.InSlot(0));
            Check.Eq(0, w.Engine.GenerateLegalActions("p1").OfType<PlayBasicPokemonAction>().Count(), "the Bench is full");
        });

        Test("bench slots: a taken slot, a slot past the ruleset's Bench and a slot for the empty Active Spot are refused", () =>
        {
            var w = Table();
            var first = w.Put("p1", "Water", "hand");
            Check.False(w.Engine.WouldAdmit(new PlayBasicPokemonAction("p1", first.InstanceId, 0), out var toActive), "the first Pokemon goes to the Active Spot");
            Check.True(toActive!.Contains("Active Spot"), toActive);
            Check.Eq(1, w.Engine.GenerateLegalActions("p1").OfType<PlayBasicPokemonAction>().Count(), "into the Active Spot there is one play, without a slot");
            w.Engine.Act(new PlayBasicPokemonAction("p1", first.InstanceId));
            var benched = w.Put("p1", "Grass", "hand"); var next = w.Put("p1", "Fire", "hand");
            w.Engine.Act(new PlayBasicPokemonAction("p1", benched.InstanceId, 1));
            Check.False(w.Engine.WouldAdmit(new PlayBasicPokemonAction("p1", next.InstanceId, 1), out var taken));
            Check.True(taken!.Contains("taken"), taken);
            Check.False(w.Engine.WouldAdmit(new PlayBasicPokemonAction("p1", next.InstanceId, 3), out var past));
            Check.True(past!.Contains("no Bench slot 3"), past);
            Check.False(w.Engine.WouldAdmit(new PlayBasicPokemonAction("p1", next.InstanceId, -1), out _));
        });

        Test("bench slots: the slots come from the ruleset - a 5-slot Bench offers 5", () =>
        {
            var w = new World(rules: r => r.Board.BenchSize = 5);
            w.Put("p2", "Fire", "active");
            w.Put("p1", "Fire", "active");
            var mon = w.Put("p1", "Water", "hand");
            Check.Seq(new int?[] { 0, 1, 2, 3, 4 }, w.Engine.GenerateLegalActions("p1").OfType<PlayBasicPokemonAction>().Select(a => a.BenchSlot).ToList());
            w.Engine.Act(new PlayBasicPokemonAction("p1", mon.InstanceId, 4));
            Check.Eq(mon, w.P1.Bench.InSlot(4));
        });

        Test("bench slots: a Trainer played as a Pokemon (a Fossil) is offered for each empty slot too, and a slot on any other Trainer is refused", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active");
            w.Engine.Act(new PlayBasicPokemonAction("p1", w.Put("p1", "Water", "hand").InstanceId, 0));
            var amber = w.Put("p1", "Old Amber", "hand");
            var offered = w.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Where(a => a.HandCardInstanceId == amber.InstanceId).ToList();
            Check.Seq(new int?[] { 1, 2 }, offered.Select(a => a.BenchSlot).ToList());
            w.Engine.Act(new PlayTrainerAction("p1", amber.InstanceId, BenchSlot: 2));
            Check.Eq(amber, w.P1.Bench.InSlot(2));
            w.Db.Add(World.TrainerCard("Plain Item", World.E("Draw", amount: 1)));
            var item = w.Put("p1", "Plain Item", "hand");
            Check.False(w.Engine.WouldAdmit(new PlayTrainerAction("p1", item.InstanceId, BenchSlot: 1), out var why));
            Check.True(why!.Contains("played as a Pokemon"), why);
        });

        Test("bench slots: a retreat trades places - the Pokemon leaving the Active Spot takes the slot of the one coming in", () =>
        {
            var w = Table();
            var active = w.Put("p1", "Fire", "active");
            var b0 = w.Put("p1", "Water", "bench"); var b1 = w.Put("p1", "Grass", "bench"); var b2 = w.Put("p1", "Big", "bench");
            w.Engine.Act(new RetreatAction("p1", b1.InstanceId));
            Check.Eq(b1, w.P1.Active);
            Check.Seq(new[] { b0, active, b2 }, w.P1.Bench.ToList());
            Check.Seq(new[] { 0, 1, 2 }, Slots(w.P1));
        });

        Test("bench slots: a Pokemon promoted after a Knock Out leaves a gap, which a later play can fill", () =>
        {
            var w = Table();
            w.Put("p1", "Hitter", "active");
            w.Put("p2", "Frail", "active");
            var b0 = w.Put("p2", "Water", "bench"); var b1 = w.Put("p2", "Grass", "bench"); var b2 = w.Put("p2", "Big", "bench");
            for (int i = 0; i < 3; i++) { w.Put("p1", "Fire", "deck"); w.Put("p2", "Fire", "deck"); }
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq("p2", w.S.PendingChoice?.PlayerId, "p2 picks a new Active");
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b1.InstanceId)));
            Check.Eq(b1, w.P2.Active);
            Check.Eq(b0, w.P2.Bench.InSlot(0)); Check.True(w.P2.Bench.InSlot(1) == null, "slot 1 is empty"); Check.Eq(b2, w.P2.Bench.InSlot(2));
            Check.Eq("p2", w.S.ActivePlayerId);
            var mon = w.Put("p2", "Fire", "hand");
            var offered = w.Engine.GenerateLegalActions("p2").OfType<PlayBasicPokemonAction>().Where(a => a.InstanceId == mon.InstanceId).Select(a => a.BenchSlot).ToList();
            Check.Seq(new int?[] { 1 }, offered, "the gap is the one empty slot");
            w.Engine.Act(new PlayBasicPokemonAction("p2", mon.InstanceId, 1));
            Check.Seq(new[] { b0, mon, b2 }, w.P2.Bench.ToList());
        });

        Test("bench slots: a save keeps the gaps (null for an empty slot) and loads them back", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active");
            var mon = w.Put("p1", "Water", "hand");
            w.Engine.Act(new PlayBasicPokemonAction("p1", mon.InstanceId, 2));
            string save = w.Engine.Save();
            Check.True(save.Contains("\"Bench\":[null,null,{", StringComparison.Ordinal), "the Bench is written by slot");
            var loaded = Cards(null);
            loaded.Engine.Load(save);
            Check.Eq(mon.InstanceId, loaded.P1.Bench.InSlot(2)?.InstanceId);
            Check.Eq(save, loaded.Engine.Save(), "the loaded game saves the same");
        });

        Test("bench slots: the fingerprint ignores which slot a Pokemon is in unless a reaction waits on a Bench spot", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active");
            w.Put("p1", "Water", "bench");
            var moved = w.S.Clone(); var card = moved.Player("p1").Bench[0]; moved.Player("p1").Bench.RemoveAt(0); moved.Player("p1").Bench.Place(card, 2);
            Check.Eq(StateFingerprint.Of(w.S), StateFingerprint.Of(moved), "slot 0 or slot 2: the same position");
            w.P1.SpotReactions.Add(new SpotReactionTag
            {
                Effect = World.E("Heal", amount: 10), Lifetime = new ModifierTag { Amount = 0, ValidAtTurnNumber = w.S.TurnNumber + 1 }, Position = "bench", BenchIndex = 0, SourcePlayerId = "p2",
            });
            moved = w.S.Clone(); card = moved.Player("p1").Bench[0]; moved.Player("p1").Bench.RemoveAt(0); moved.Player("p1").Bench.Place(card, 2);
            Check.True(StateFingerprint.Of(w.S) != StateFingerprint.Of(moved), "with a reaction on Bench slot 0, which Pokemon is in it matters");
        });

        Test("bench slots: a Pokemon past the ruleset's last Bench slot is an invariant violation", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active");
            w.P1.Bench.Place(new CardInstance(World.K("Water"), "p1"), 3);
            var problems = GameInvariants.Check(w.S, w.Db, World.LoadRuleset(), _ => 100);
            Check.True(problems.Any(p => p.Contains("Bench slot 3", StringComparison.Ordinal)), string.Join("; ", problems));
        });

        Test("bench slots: the collection keeps slot order, fills the lowest gap, swaps in place and refuses a taken slot", () =>
        {
            var bench = new BenchSlots();
            CardInstance Card() => new(World.K("Fire"), "p1");
            var a = Card(); var b = Card(); var c = Card(); var d = Card();
            bench.Place(c, 2); bench.Place(a, 0); bench.Add(b);
            Check.Seq(new[] { a, b, c }, bench.ToList());
            bench.Remove(b);
            Check.Eq(1, bench.FirstFreeSlot());
            Check.Seq(new[] { 1 }, bench.FreeSlots(3).ToList());
            Check.Seq(new CardInstance?[] { a, null, c }, bench.Positional().ToList());
            bench[1] = d; // the second Pokemon in slot order (slot 2) is swapped for another
            Check.Eq(d, bench.InSlot(2));
            Check.Throws<InvalidOperationException>(() => bench.Place(b, 0));
            Check.Throws<ArgumentOutOfRangeException>(() => bench.Place(b, -1));
            Check.Eq(2, bench.SlotOf(d.InstanceId)); Check.Eq(-1, bench.SlotOf(b.InstanceId));
        });
    }
}
