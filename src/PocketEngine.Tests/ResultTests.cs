using System.Globalization;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Client.Core;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;
using EndReason = PocketEngine.Presentation.WinReason;

namespace PocketEngine.Tests;

/// <summary>
/// The results view's facts (Milestone 6 G3): every way the engine can end a match reaches both players as the right outcome, reason, points, Knock Outs, damage and
/// turns. The smoke harness draws the same endings at every size.
/// </summary>
public static class ResultTests
{
    private static World Duel(Action<Ruleset>? rules = null, bool bench = true, string foe = "Water")
    {
        AttackDefinition Attack(string id, int damage, params EffectData[] effects) => new() { Id = id, Cost = new(), Damage = damage, Effects = [.. effects] };
        var w = new World(db => db.Add(Mon("Fighter", "fire", 100, [Attack("hit", 40), Attack("strike", 500), Attack("crash", 500, E("Damage", "self", amount: 500)), Attack("push", 30, E("Damage", "self", amount: 20))])), rules: rules);
        w.Put("p1", "Fighter", "active"); w.Put("p2", foe, "active");
        if (bench) { w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "bench"); }
        return w;
    }

    private static World Points(World w, int p1, int p2)
    {
        (w.P1.Points, w.P2.Points, w.P1.PointsConceded, w.P2.PointsConceded) = (p1, p2, p2, p1);
        w.Engine.RebaselineInvariants();
        return w;
    }

    private static BattlefieldPresentation Seen(World w, string viewer)
    {
        var update = new SeatUpdate(w.Engine.ViewFor(viewer), w.Events.GetLogFor(viewer), w.Events.Count, null) { SessionId = new(1), Revision = 1 };
        return new BattlefieldProjector(w.Db, World.LoadRuleset(), CultureInfo.GetCultureInfo("en")).Project(update);
    }

    /// <summary>The ending as p1 and p2 see it: each side is points, Knock Outs, damage.</summary>
    private static void Ends(World w, MatchOutcome p1, EndReason reason, int turns, (int, int, int) one, (int, int, int) two)
    {
        static (int, int, int) Side(MatchSide side) => (side.Points, side.KnockOuts, side.DamageDealt);
        var mine = MatchSummary.Of(Seen(w, "p1"), "Deck A", "Deck B")!; var theirs = MatchSummary.Of(Seen(w, "p2"))!;
        Check.Eq(p1, mine.Outcome); Check.Eq(reason, mine.Reason); Check.Eq(turns, mine.Turns);
        Check.Eq(one, Side(mine.You), "p1's side"); Check.Eq(two, Side(mine.Opponent), "p2's side");
        Check.Eq("Deck A/Deck B", mine.You.Deck + "/" + mine.Opponent.Deck);
        Check.Eq(p1 switch { MatchOutcome.Win => MatchOutcome.Loss, MatchOutcome.Loss => MatchOutcome.Win, _ => MatchOutcome.Draw }, theirs.Outcome, "the other player's outcome");
        Check.Eq((reason, turns), (theirs.Reason!.Value, theirs.Turns));
        Check.Eq(two, Side(theirs.You), "p2's own view"); Check.Eq(one, Side(theirs.Opponent), "p2's view of p1");
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Results (M6 G3): a win on points, with the Knock Out and its damage", () =>
        {
            var w = Points(Duel(), 2, 1);
            Check.True(MatchSummary.Of(Seen(w, "p1")) == null, "a running match has no summary");
            w.Engine.Act(new AttackAction("p1", "strike"));
            Ends(w, MatchOutcome.Win, EndReason.Points, 3, (3, 1, 500), (1, 0, 0));
        });
        yield return ("Results (M6 G3): a win because the opponent has no Pokémon left", () =>
        {
            var w = Duel(bench: false);
            w.Engine.Act(new AttackAction("p1", "strike"));
            Ends(w, MatchOutcome.Win, EndReason.NoPokemonToPromote, 3, (1, 1, 500), (0, 0, 0));
        });
        yield return ("Results (M6 G3): a draw on points; a Knock Out by recoil counts for the opponent, its damage for nobody", () =>
        {
            var w = Points(Duel(), 2, 2);
            w.Engine.Act(new AttackAction("p1", "crash"));
            Ends(w, MatchOutcome.Draw, EndReason.Points, 3, (3, 1, 500), (3, 1, 0));
        });
        yield return ("Results (M6 G3): a draw with no Pokémon left on either side", () =>
        {
            var w = Duel(bench: false);
            w.Engine.Act(new AttackAction("p1", "crash"));
            Ends(w, MatchOutcome.Draw, EndReason.NoPokemonToPromote, 3, (1, 1, 500), (1, 1, 0));
        });
        yield return ("Results (M6 G3): a draw at the turn limit keeps the damage of every turn", () =>
        {
            var w = Duel(r => r.Turn.MaxTurns = 5);
            w.Engine.Act(new AttackAction("p1", "hit")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new AttackAction("p1", "push"));
            Ends(w, MatchOutcome.Draw, EndReason.TurnLimit, 5, (0, 0, 70), (0, 0, 0));
        });
        yield return ("Results (M6 G3): an empty deck, under a ruleset where that loses", () =>
        {
            var w = Duel(r => r.Win.DrawingFromEmptyDeckIsLoss = true);
            w.P2.Deck.Clear(); w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Ends(w, MatchOutcome.Win, EndReason.DeckEmpty, 4, (0, 0, 0), (0, 0, 0));
        });
        yield return ("Results (M6 G3): a concede is the conceding player's loss and changes no number", () =>
        {
            var w = Duel();
            w.Engine.Act(new AttackAction("p1", "hit")); w.Engine.Act(new ConcedeAction("p1"));
            Ends(w, MatchOutcome.Loss, EndReason.Concede, 4, (0, 0, 40), (0, 0, 0));
        });
        yield return ("Results (M6 G3): Poison between turns is damage the opponent dealt", () =>
        {
            var w = Duel(bench: false, foe: "Frail");
            w.P2.Active!.StatusConditions.Add(StatusCondition.Poisoned);
            w.Engine.Act(new EndTurnAction("p1"));
            Ends(w, MatchOutcome.Win, EndReason.NoPokemonToPromote, 3, (1, 1, 10), (0, 0, 0));
        });
        yield return ("Results (M6 G3): damage from a player's own Ability or own Stadium counts for nobody, and from the other player's Stadium for its owner", () =>
        {
            AbilityDefinition Scorch() => new() { Id = "scorch", Name = LocalizedText.FromPlainString("Scorch"), Effects = [E("Damage", "activeSelf", amount: 20)] };
            foreach (var (stadiumOwner, uses, dealt) in new[] { (null, "p1", (0, 0)), ("p1", "p1", (0, 0)), ("p2", "p1", (0, 20)), ("p1", "p2", (20, 0)) })
            {
                var w = new World(db =>
                {
                    db.Add(new CardDefinition { Id = "Scorcher", Name = "Scorcher", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Stage = PokemonStage.Basic, Types = ["fire"], Hp = 100, Abilities = [Scorch()] } });
                    db.Add(new CardDefinition { Id = "Furnace", Name = "Furnace", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Stadium, Ability = Scorch() } });
                });
                string source = w.Put("p1", "Scorcher", "active").InstanceId; w.Put("p2", "Water", "active");
                if (stadiumOwner != null) w.S.StadiumInPlay = new StadiumInPlay { InstanceId = source = "ci-furnace", OwnerId = stadiumOwner, DefinitionKey = K("Furnace") };
                w.Engine.RebaselineInvariants();
                if (uses == "p2") w.Engine.Act(new EndTurnAction("p1"));
                w.Engine.Act(new UseAbilityAction(uses, source, "scorch"));
                Check.Eq((20, PocketEngine.Model.DamageReason.Ability), w.Events.GetLogFor("p1").Select(e => e.Data).OfType<DamageApplied>().Select(e => (e.Amount, e.Reason)).Single(), "not recoil");
                foreach (string viewer in new[] { "p1", "p2" })
                {
                    var tallies = Seen(w, viewer).Events.Tallies;
                    int Dealt(string player) => tallies.FirstOrDefault(t => t.PlayerId == player)?.DamageDealt ?? 0;
                    Check.Eq(dealt, (Dealt("p1"), Dealt("p2")), $"{uses} uses {stadiumOwner ?? "no"} Stadium, seen by {viewer}");
                }
            }
        });
        yield return ("Results (M6 G3): a Stadium's end-of-turn damage counts for its owner against the other player only, also when each event is its own update", () =>
        {
            var w = new World(db => db.Add(new CardDefinition { Id = "Volcano", Name = "Volcano", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Stadium, EndOfTurn = [E("Damage", "activeSelf", amount: 20)] } }));
            w.Put("p1", "Water", "active"); w.Put("p2", "Water", "active");
            w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "ci-volcano", OwnerId = "p1", DefinitionKey = K("Volcano") };
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2"));
            var log = w.Events.GetLogFor("p2");
            Check.Seq(["p1", "p2"], log.Select(e => e.Data).OfType<DamageApplied>().Select(e => e.PlayerId), "each player's Active was hit once");
            var history = new MatchHistory(w.Db);
            for (int i = 0; i < log.Count; i++)
            {
                history = history.Fork();
                history.Add(new SeatUpdate(w.Engine.ViewFor("p2"), [log[i]], w.Events.Count, null) { SessionId = new(1), Revision = i + 1 });
            }
            foreach (var tallies in new[] { Seen(w, "p1").Events.Tallies, Seen(w, "p2").Events.Tallies, history.Snapshot().Tallies }) Check.Seq([new PlayerTally("p1", 0, 20)], tallies);
        });
        yield return ("Results (M6 G3): the numbers add up the same over many updates as in one, and in either language", () =>
        {
            var w = Duel();
            var history = new MatchHistory(w.Db); int from = 0;
            void Read()
            {
                var log = w.Events.GetLogFor("p1");
                history = history.Fork(); // as the controller does for every publication
                history.Add(new SeatUpdate(w.Engine.ViewFor("p1"), [.. log.Skip(from)], w.Events.Count, null) { SessionId = new(1), Revision = from + 1 });
                from = log.Count;
            }
            foreach (var action in new PlayerAction[] { new AttackAction("p1", "push"), new EndTurnAction("p2"), new AttackAction("p1", "hit") }) { w.Engine.Act(action); Read(); }
            Check.Seq(Seen(w, "p1").Events.Tallies, history.Snapshot().Tallies);
            Check.Seq([new PlayerTally("p1", 0, 70)], history.Snapshot().Tallies);
            Check.Seq(history.Snapshot().Tallies, MatchHistory.Localize(history.Snapshot(), new EnglishTextResolver(CultureInfo.GetCultureInfo("es"))).Tallies);
        });
        yield return ("Results (M6 G3): the result waits for the last hit to be seen, and not after a concede", () =>
        {
            var clock = new Clock();
            var queue = new FeedbackQueue(new FeedbackLedger(clock));
            ResultPresentation points = new("p1", EndReason.Points), concede = new("p2", EndReason.Concede);
            Check.Eq(0L, queue.ResultRemaining(points), "nothing on the cards");
            queue.Moments(new(1), [new(1, CardMomentKind.Hit, "p2", "c1")], live: true);
            clock.Now += 300;
            Check.Eq(1500L, queue.ResultRemaining(points)); Check.Eq(0L, queue.ResultRemaining(concede));
            clock.Now += 1500;
            Check.Eq(0L, queue.ResultRemaining(points));
        });
    }

    private sealed class Clock : TimeProvider
    {
        public long Now { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
    }
}
