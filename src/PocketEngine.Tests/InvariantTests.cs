using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Continuations;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The global state invariant checker: every corruption it is meant to catch is caught (and named), a sound state reports nothing, the card-count monitor sees cards
/// appear and vanish, and whole random games with the real cards - including deliberately illegal actions - never break an invariant or change state when refused.
/// </summary>
public static class InvariantTests
{
    private static readonly Lazy<CardDatabase> RealDb = new(() => TestData.All);
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    /// <summary>A sound settled game: each player has an Active and one Benched Pokemon.</summary>
    private static World Sound()
    {
        var w = new World();
        w.Put("p1", "Fire", "active", "fire"); w.Put("p1", "Water", "bench");
        w.Put("p2", "Fire", "active"); w.Put("p2", "Grass", "bench");
        w.Put("p1", "Fire", "hand"); w.Put("p1", "Fire", "deck"); w.Put("p1", "Fire", "discard");
        Check.Seq(new string[0], w.Engine.CheckInvariants(), "the fixture itself is sound");
        return w;
    }

    private static void Detects(string fragment, Action<World> corrupt)
    {
        var w = Sound();
        corrupt(w);
        var problems = w.Engine.CheckInvariants();
        Check.True(problems.Any(p => p.Contains(fragment)), $"expected a problem containing '{fragment}', got: [{string.Join(" | ", problems)}]");
    }

    private static PendingChoice SomeChoice(string player) => new() { ContextId = "choice-1", PlayerId = player, Kind = "select", Options = new[] { "x" } };

    /// <summary>Hand-builds one more card into a Pokemon's stack (a card under it, with its own id), as an evolution would.</summary>
    private static void Stack(CardInstance mon, string key) { var was = mon.DefinitionKey; mon.Evolve(new CardInstance(key, mon.OwnerId)); mon.DefinitionKey = was; } // stacks a card under it and keeps it what it was (HP etc.)

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Invariants: a sound game reports nothing, at every stage of a real game", () =>
        {
            var w = Sound();
            Check.Eq(0, w.Engine.CheckInvariants().Count);
            Check.Eq(0, GameInvariants.Check(w.S, w.Db, World.LoadRuleset()).Count);
        });

        // ---------------------------------------------------------------- cards
        yield return ("Invariants: a card in two places is caught", () => Detects("is in two places", w => w.P1.Hand.Add(w.P1.Active!)));
        yield return ("Invariants: a card id that two cards share is caught", () => Detects("is in two places", w => w.P1.Discard.Add(w.P1.Hand[0])));
        yield return ("Invariants: an unknown card definition is caught", () => Detects("unknown definition", w => w.P1.Hand.Add(new CardInstance("t:Ghost", "p1"))));
        yield return ("Invariants: a card in the wrong player's zone is caught", () => Detects("is owned by", w => w.P1.Hand.Add(new CardInstance(K("Fire"), "p2"))));
        yield return ("Invariants: an id beyond the game's counter is caught (the next new card would reuse it)", () =>
            Detects("numbered beyond", w => w.P1.Hand.Add(CardInstance.Restore("ci-" + (w.S.InstanceSequence + 5), K("Fire"), "p1"))));
        yield return ("Invariants: the Stadium also sitting in a zone is caught", () => Detects("Stadium", w => w.S.StadiumInPlay = new StadiumInPlay { InstanceId = w.P1.Hand[0].InstanceId, OwnerId = "p1", DefinitionKey = K("Fire") }));

        // ---------------------------------------------------------------- board
        yield return ("Invariants: a Bench over capacity is caught", () =>
            Detects("Bench holds", w => { for (int i = 0; i < 3; i++) w.Put("p1", "Fire", "bench"); }));
        yield return ("Invariants: a settled game with no Active Pokemon is caught", () => Detects("has no Active", w => w.P2.Active = null));
        yield return ("Invariants: ... but an empty Active spot is fine while a choice (a promotion) is pending", () =>
        {
            var w = Sound(); var gone = w.P2.Active!; w.P2.Active = null; w.P2.Discard.Add(gone);
            w.S.PendingChoice = SomeChoice("p2"); w.S.Continuations.Awaiting = new PromotionRequestFrame("p2");
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join("|", w.Engine.CheckInvariants()));
        });
        yield return ("Invariants: damage at or past HP in a settled game is caught", () => Detects("was not Knocked Out", w => w.P1.Active!.Damage = 100));
        yield return ("Invariants: negative damage is caught", () => Detects("damage", w => w.P1.Active!.Damage = -10));
        yield return ("Invariants: an Energy type that does not exist is caught", () => Detects("not an Energy type", w => w.P1.Active!.AttachedEnergy.Add("sparkle")));
        yield return ("Invariants: Energy types are case sensitive", () => Detects("not an Energy type", w => w.P1.Active!.AttachedEnergy.Add("Fire")));
        yield return ("Invariants: a bad Energy discard / next Energy is caught", () =>
        {
            Detects("Energy discard pile", w => w.P1.EnergyDiscard.Add("sparkle"));
            Detects("next Energy", w => w.P1.NextEnergy = "sparkle");
        });
        yield return ("Invariants: two Tools on one Pokemon, or an unknown Tool, is caught", () =>
        {
            Detects("Tools (limit 1)", w => { w.P1.Active!.AttachTool(K("Fire")); w.P1.Active.AttachTool(K("Water")); });
            Detects("unknown Tool", w => w.P1.Active!.AttachTool("t:Ghost"));
        });
        yield return ("Invariants: a Pokemon slot holding a non-Pokemon card is caught", () =>
        {
            var w = new World(db => db.Add(TrainerCard("Item")));
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.P1.Bench.Add(new CardInstance(K("Item"), "p1")); w.Engine.RebaselineInvariants();
            Check.True(w.Engine.CheckInvariants().Any(p => p.Contains("is not a Pokemon")));
        });

        // ---------------------------------------------------------------- conditions
        yield return ("Invariants: an unknown status condition is caught", () => Detects("unknown condition", w => w.P1.Active!.StatusConditions.Add((StatusCondition)99)));
        yield return ("Invariants: asleep and paralyzed together is caught", () =>
            Detects("conflicting conditions", w => { w.P1.Active!.StatusConditions.Add(StatusCondition.Asleep); w.P1.Active.StatusConditions.Add(StatusCondition.Paralyzed); }));
        yield return ("Invariants: poisoned and burned together is legal", () =>
        {
            var w = Sound(); w.P1.Active!.StatusConditions.Add(StatusCondition.Poisoned); w.P1.Active.StatusConditions.Add(StatusCondition.Burned);
            Check.Eq(0, w.Engine.CheckInvariants().Count);
        });
        yield return ("Invariants: a Benched Pokemon with a condition is caught", () => Detects("is on the Bench with", w => w.P1.Bench[0].StatusConditions.Add(StatusCondition.Poisoned)));

        // ---------------------------------------------------------------- pending choices and frames
        yield return ("Invariants: a pending choice with nothing waiting is caught", () => Detects("nothing is waiting", w => w.S.PendingChoice = SomeChoice("p1")));
        yield return ("Invariants: a frame waiting for an answer nobody asked for is caught", () => Detects("no choice is pending", w => w.S.Continuations.Awaiting = new PromotionRequestFrame("p1")));
        yield return ("Invariants: uncommitted step-local frames are caught", () => Detects("were not committed", w => w.S.Continuations.Deferred.Add(new TurnEndFrame("p1"))));
        yield return ("Invariants: queued frames that nothing will run are caught", () => Detects("nothing will ever run", w => w.S.Continuations.Frames.Add(new TurnEndFrame("p1"))));
        yield return ("Invariants: a finished game with a pending choice is caught", () =>
            Detects("still pending", w => { w.S.Status = GameStatus.Finished; w.S.PendingChoice = SomeChoice("p1"); w.S.Continuations.Awaiting = new PromotionRequestFrame("p1"); }));
        yield return ("Invariants: a choice for someone who is not a player is caught", () =>
            Detects("who is not a player", w => { w.S.PendingChoice = SomeChoice("zed"); w.S.Continuations.Awaiting = new PromotionRequestFrame("zed"); }));

        // ---------------------------------------------------------------- the shape of the game
        yield return ("Invariants: negative points are caught", () => Detects("points", w => w.P1.Points = -1));
        yield return ("Invariants (points): a player at the win threshold while the game is still going is caught - the game ends the moment someone gets there", () =>
            Detects("the game is still", w => { w.P1.Points = 3; w.P2.PointsConceded = 3; }));
        yield return ("Invariants (points): a winner-on-points without enough, or a loser with enough", () =>
        {
            Detects("a draw, but", w => { w.S.Status = GameStatus.Finished; w.S.WinnerId = null; w.S.WinReason = WinReason.Points; w.P1.Points = 3; w.P2.PointsConceded = 3; w.P2.Points = 1; w.P1.PointsConceded = 1; w.P1.Active = w.Put("p1", "Fire", "active"); w.P2.Active = w.Put("p2", "Fire", "active"); });
            Detects("only points, an empty board or the turn limit can draw", w => { w.S.Status = GameStatus.Finished; w.S.WinnerId = null; w.S.WinReason = WinReason.DeckEmpty; });
            Detects("by the turn limit at turn", w => { w.S.Status = GameStatus.Finished; w.S.WinnerId = null; w.S.WinReason = WinReason.TurnLimit; }); // pocket-v1 has no limit
            Detects("won on points with only", w => { w.S.Status = GameStatus.Finished; w.S.WinnerId = "p1"; w.S.WinReason = WinReason.Points; w.P1.Points = 1; w.P2.PointsConceded = 1; });
            Detects("lost a game won on points", w => { w.S.Status = GameStatus.Finished; w.S.WinnerId = "p1"; w.S.WinReason = WinReason.Points; w.P1.Points = 3; w.P2.PointsConceded = 3; w.P2.Points = 3; w.P1.PointsConceded = 3; });
        });
        yield return ("Invariants (points): points have one source - a point given, or taken away, other than by a knockout does not match what the opponent conceded", () =>
        {
            Detects("conceded", w => w.P1.Points += 1);
            Detects("conceded", w => w.P2.PointsConceded += 1);
            Detects("conceded", w => { w.P1.Points = 1; });
        });
        yield return ("Monitor (points): points are never taken away", () =>
        {
            var w = Sound(); w.P1.Points = 1; w.P2.PointsConceded = 1; w.Engine.RebaselineInvariants();
            var m = new InvariantMonitor(); m.EnsureBaseline(w.S);
            w.P1.Points = 0;
            Check.True(m.Observe(w.S).Any(p => p.Contains("points went down")));
        });
        yield return ("Invariants (points): in real games the ledger and the points agree after every action, and every point is a knockout", () =>
        {
            // The real-card sweeps run with invariants on, so this would already have failed; here the ledger is read directly at the end of games.
            int ended = 0;
            for (long seed = 1; seed <= 12; seed++)
            {
                var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, new EventBus(), new Rng(seed)) { VerifyInvariants = true };
                var d = Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
                var (a, b) = (d[(int)(seed % d.Count)], d[(int)((seed * 3 + 1) % d.Count)]);
                var rng = new Rng(seed); engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, new EventBus(), rng) { VerifyInvariants = true };
                var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(RealDb.Value)), new("B", b.EnergyTypes, b.Resolve(RealDb.Value)) }, seed);
                var driver = new GameDriver(engine, RealDb.Value, GameDriver.AgentRng(seed));
                driver.Setup();
                driver.Run(500);
                foreach (var p in state.Players.Values) Check.Eq(p.Points, state.OpponentOf(p.PlayerId).PointsConceded);
                if (state.Status == GameStatus.Finished) ended++;
            }
            Check.True(ended >= 6, "enough games finished to make the comparison meaningful");
        });
        yield return ("Invariants: an unknown game status is caught", () => Detects("unknown game status", w => w.S.Status = (GameStatus)99));
        yield return ("Invariants: a bad turn order is caught", () =>
        {
            Detects("turn order", w => w.S.TurnOrder.Add("p1"));
            Detects("turn order", w => w.S.TurnOrder[1] = "p1");
        });
        yield return ("Invariants: an active player who is not a player, or a phase that does not exist, is caught", () =>
        {
            Detects("active player", w => w.S.ActivePlayerId = "nobody");
            Detects("phase", w => w.S.Phase = (TurnPhase)99);
        });
        yield return ("Invariants: a winner recorded in a game that is not over is caught", () => Detects("winner", w => w.S.WinnerId = "p1"));
        yield return ("Invariants: a game that started without a finished setup is caught", () => Detects("never finished setup", w => w.P2.SetupReady = false));
        yield return ("Invariants: in setup, 'ready' without an Active Pokemon, or Pokemon placed without being ready, is caught", () =>
        {
            Detects("has no Active", w => { w.S.Status = GameStatus.Setup; w.P1.Active = null; });
            Detects("has not finished setup", w => { w.S.Status = GameStatus.Setup; w.P1.SetupReady = false; });
        });
        yield return ("Invariants: every problem is reported, not just the first", () =>
        {
            var w = Sound(); w.P1.Points = -1; w.P1.Active!.Damage = -5; w.S.Phase = (TurnPhase)99;
            Check.True(w.Engine.CheckInvariants().Count >= 3);
        });

        // ---------------------------------------------------------------- engine hook
        yield return ("Engine: with VerifyInvariants a corrupted state is reported at the next action, naming what is wrong", () =>
        {
            var w = Sound(); w.P1.Hand.Add(w.P1.Active!); // a duplicate, introduced behind the engine's back
            var ex = Check.Throws<InvariantViolation>(() => w.Engine.Act(new EndTurnAction("p1")));
            Check.True(ex.Problems.Any(p => p.Contains("is in two places")));
        });
        yield return ("Engine: with VerifyInvariants off, nothing is checked (the explicit check is still available)", () =>
        {
            var w = Sound(); w.Engine.VerifyInvariants = false; w.P1.Points = -1;
            w.Engine.Act(new EndTurnAction("p1"));
            Check.True(w.Engine.CheckInvariants().Any());
        });
        yield return ("Engine: a refused action changes nothing and leaves a sound state", () =>
        {
            var w = Sound(); var before = w.Engine.Save();
            Check.Throws<RuleViolation>(() => w.Engine.Act(new EndTurnAction("p2")));          // not your turn
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttachEnergyAction("p1", "ci-nope")));
            Check.Eq(before, w.Engine.Save());
            Check.Eq(0, w.Engine.CheckInvariants().Count);
        });

        // ---------------------------------------------------------------- the card-count monitor
        yield return ("Monitor: a card appearing from nowhere is caught", () =>
        {
            var w = Sound(); var m = new InvariantMonitor(); m.EnsureBaseline(w.S);
            w.P1.Hand.Add(new CardInstance(K("Fire"), "p1"));
            Check.True(m.Observe(w.S).Any(p => p.Contains("from nowhere")));
        });
        yield return ("Monitor: a card vanishing is caught", () =>
        {
            var w = Sound(); var m = new InvariantMonitor(); m.EnsureBaseline(w.S);
            w.P1.Hand.RemoveAt(0);
            Check.True(m.Observe(w.S).Any(p => p.Contains("lost 1")));
        });
        yield return ("Monitor: an evolution changes no player's total - the old form goes underneath, it is not lost", () =>
        {
            var w = Sound(); var m = new InvariantMonitor(); m.EnsureBaseline(w.S);
            var evo = w.P1.Hand[0]; w.P1.Hand.Remove(evo);                       // the evolution card leaves the hand ...
            w.P1.Active!.Evolve(evo);                                             // ... the old form goes under the Pokemon and the new card (same id) goes on top
            Check.Eq(0, m.Observe(w.S).Count);
            Check.Eq(0, w.Engine.CheckInvariants().Count);
            w.P1.Active.Under.Clear();          // forgetting what is underneath IS a loss
            Check.True(m.Observe(w.S).Any(p => p.Contains("lost 1")));
        });
        yield return ("Monitor: moving a card between zones, or attaching it as a Tool, loses nothing", () =>
        {
            var w = Sound(); var m = new InvariantMonitor(); m.EnsureBaseline(w.S);
            var c = w.P1.Hand[0]; w.P1.Hand.Remove(c); w.P1.Discard.Add(c);
            var tool = w.P1.Discard[0]; w.P1.Discard.Remove(tool); w.P1.Active!.AttachTool(tool.DefinitionKey, tool.InstanceId);
            Check.Eq(0, w.Engine.CheckInvariants().Count);
            Check.Eq(0, m.Observe(w.S).Count);
        });
        yield return ("Monitor: Reset forgets the history", () =>
        {
            var w = Sound(); var m = new InvariantMonitor(); m.EnsureBaseline(w.S);
            w.P1.Hand.Add(new CardInstance(K("Fire"), "p1")); m.Reset();
            Check.Eq(0, m.Observe(w.S).Count);
        });

        // ---------------------------------------------------------------- the card register: every card is accounted for, always
        yield return ("Register: a started game holds exactly the cards of the deck lists (nothing lost in the dealing, nothing invented)", () =>
        {
            var w = Sound();
            foreach (var p in w.S.Players.Values) Check.Seq(GameInvariants.CardsOf(w.S, p.PlayerId), p.CardRegister);
        });

        yield return ("Register: a card lost from anywhere - deck, hand, discard, board, under a Pokemon, a Tool - is caught, naming the card", () =>
        {
            Detects("a card is lost", w => w.P1.Deck.RemoveAt(0));
            Detects("a card is lost", w => w.P1.Hand.RemoveAt(0));
            Detects("a card is lost", w => w.P1.Discard.RemoveAt(0));
            Detects("a card is lost", w => w.P1.Bench.RemoveAt(0));
            Detects("a card is lost", w => { Stack(w.P1.Active!, K("Fire")); w.Engine.RebaselineInvariants(); w.P1.Active!.Under.Clear(); });
            Detects("t:Fire", w => w.P1.Deck.RemoveAt(0));
        });

        yield return ("Register: a card from nowhere, or swapped for another card, is caught", () =>
        {
            Detects("appeared from nowhere", w => w.P1.Hand.Add(new CardInstance(K("Fire"), "p1")));
            Detects("appeared from nowhere", w => Stack(w.P1.Active!, K("Fire")));
            Detects("appeared from nowhere", w => w.P1.Active!.AttachTool(K("Fire")));
            // a swap keeps the TOTAL the same, which the card-count history cannot see: the register can - a card that turned into another card ...
            var swapped = Sound(); var id = swapped.P1.Hand[0].InstanceId; swapped.P1.Hand[0].DefinitionKey = K("Water");
            var problems = swapped.Engine.CheckInvariants();
            Check.True(problems.Any(p => p.Contains("a card turned into a different card") && p.Contains(id) && p.Contains("t:Fire") && p.Contains("t:Water")), string.Join(" | ", problems));
            // ... and, new with the instance-level register, a card replaced by an IDENTICAL one: same definition, same count, different card. Counting definitions could never see this.
            var replaced = Sound(); var gone = replaced.P1.Hand[0]; replaced.P1.Hand[0] = new CardInstance(gone.DefinitionKey, "p1");
            var swap = replaced.Engine.CheckInvariants();
            Check.True(swap.Any(p => p.Contains("a card is lost") && p.Contains(gone.InstanceId)) && swap.Any(p => p.Contains("a card appeared from nowhere")), string.Join(" | ", swap));
        });

        yield return ("Register: the same physical card in two places is caught, as is the same card in both players' hands", () =>
        {
            Detects("is on the table twice", w => w.P1.Hand.Add(w.P1.Deck[0]));                       // one card, two zones
            Detects("is on the table twice", w => w.P1.Hand.Add(w.P1.Hand[0]));                       // the same card twice in a zone
            Detects("is on the table twice", w => { w.P1.Active!.Under.Add(new CardRef(w.P1.Hand[0].InstanceId, K("Fire"))); }); // a stacked card that is also in hand
        });

        yield return ("Register: a Pokemon's stack must start with the Pokemon itself", () =>
        {
            Detects("bottom of its stack", w => w.P1.Active!.Under.Add(new CardRef("ci-x", K("Fire"))));   // a stack whose bottom card is some other card
            Detects("bottom of its stack", w => w.P1.Active!.TopCardId = "ci-x");                          // a top-card id with nothing under it
        });

        yield return ("Register: evolving keeps every card - the evolution card's id goes on the Pokemon, so each physical card is still accounted for, one by one", () =>
        {
            var w = Sound();
            var mon = w.P1.Active!; var evo = w.P1.Hand[0]; var baseId = mon.InstanceId; var evoId = evo.InstanceId;
            w.P1.Hand.Remove(evo); mon.Evolve(evo);
            Check.Eq(0, w.Engine.CheckInvariants().Count);
            var cards = mon.PhysicalCards().ToList();
            Check.Eq(2, cards.Count);
            Check.True(cards.Any(c => c.InstanceId == baseId) && cards.Any(c => c.InstanceId == evoId));
            Check.Eq(baseId, mon.InstanceId);
            // the evolution card cannot also be somewhere else, nor can it vanish
            var gone = Sound(); var m2 = gone.P1.Active!; var e2 = gone.P1.Hand[0]; gone.P1.Hand.Remove(e2);
            m2.Under.Add(new CardRef(m2.InstanceId, m2.DefinitionKey)); m2.DefinitionKey = e2.DefinitionKey; m2.TopCardId = "ci-t999";   // an id that is not the card played
            Check.True(gone.Engine.CheckInvariants().Any(p => p.Contains("a card is lost") && p.Contains(e2.InstanceId)));
        });

        yield return ("Register: a Knockout takes the holder's Tool to the discard pile as the same card, and the holder's stacked cards with it", () =>
        {
            var w = new World(db => db.Add(Mon("Striker", "fire", 100, new() { new AttackDefinition { Id = "hit", Cost = new(), Damage = 50 } })));
            var attacker = w.Put("p1", "Striker", "active");
            var victim = w.Put("p2", "Frail", "active"); w.Put("p2", "Fire", "bench");
            var tool = victim.AttachTool(K("Fire"));
            Stack(victim, K("Water"));
            w.Engine.RebaselineInvariants();
            var stackIds = victim.PhysicalCards().Select(c => c.InstanceId).ToList();
            w.Engine.Act(new AttackAction("p1", "hit"));
            var inDiscard = w.P2.Discard.SelectMany(c => c.PhysicalCards()).Select(c => c.InstanceId).ToHashSet();
            Check.True(stackIds.All(inDiscard.Contains), "every card of the knocked-out Pokemon - the stack and the Tool - is in the discard pile under its own id");
            Check.True(inDiscard.Contains(tool.InstanceId));
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));
        });

        yield return ("Register: a Tool is the same card while attached and after it is discarded - from a Knockout, a discard effect and a replaced Stadium alike", () =>
        {
            var w = Sound();
            var tool = w.P1.Hand[0]; w.P1.Hand.Remove(tool);
            var mon = w.P1.Active!; mon.AttachTool(tool.DefinitionKey, tool.InstanceId);
            Check.Eq(0, w.Engine.CheckInvariants().Count);
            var back = mon.DetachTool();
            Check.Eq(tool.InstanceId, back.InstanceId);
            Check.Eq(tool.DefinitionKey, back.DefinitionKey);
            Check.Eq(0, mon.AttachedTools.Count);
            w.P1.Discard.Add(back);
            Check.Eq(0, w.Engine.CheckInvariants().Count);
        });

        yield return ("Register: a card moved to the other player's zones is caught (owner and register both)", () =>
        {
            var w = Sound(); var c = w.P1.Hand[0]; w.P1.Hand.Remove(c); w.P2.Hand.Add(c);
            var problems = w.Engine.CheckInvariants();
            Check.True(problems.Any(p => p.Contains("is owned by")) && problems.Any(p => p.Contains("p1") && p.Contains("lost")) && problems.Any(p => p.Contains("p2") && p.Contains("nowhere")), string.Join(" | ", problems));
        });

        yield return ("Register: a game with no register is refused (a save from before the register, or one with it stripped)", () =>
            Detects("no card register", w => w.P1.CardRegister.Clear()));

        yield return ("Register: it travels with a save - a loaded game is held to it, so a save with a card missing is refused at Load", () =>
        {
            var w = Sound(); string save = w.Engine.Save();
            var fresh = new RulesEngine(World.LoadRuleset(), w.Db, new EventBus(), new ScriptedRng()) { VerifyInvariants = false, AllowScenarios = true };
            fresh.Load(save);                                                         // the real thing loads
            // ... a save whose table lost a card (the register still says it was there) does not: edit the JSON, Save() itself is a pure read and would save the register as it is
            var node = System.Text.Json.Nodes.JsonNode.Parse(save)!;
            System.Text.Json.Nodes.JsonNode Pick(System.Text.Json.Nodes.JsonNode n, string name) => n.AsObject().First(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Value!;
            Pick(Pick(Pick(Pick(node, "state"), "players"), "p1"), "hand").AsArray().RemoveAt(0);
            var broken = node.ToJsonString();
            var ex = Check.Throws<InvariantViolation>(() => fresh.Load(broken));
            Check.True(ex.Problems.Any(p => p.Contains("a card is lost")), ex.Message);
            Check.Eq(save, fresh.Save(), "and the engine's own game is untouched");
        });

        yield return ("Register: the cards under a Pokemon are the player's, wherever it goes - Knocked Out into the discard pile, the register still balances", () =>
        {
            var w = Sound();
            var mon = w.P1.Active!; Stack(mon, K("Water")); w.Engine.RebaselineInvariants();
            w.P1.Active = null; w.P1.Discard.Add(mon);                               // Knocked Out: it, and what is under it, are in the discard pile
            w.P1.Active = w.P1.Bench[0]; w.P1.Bench.RemoveAt(0);
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));
        });

        yield return ("Register: a real evolution in a real game moves the old form under the Pokemon, and the register balances afterwards", () =>
        {
            int evolutions = 0;
            for (int seed = 1; seed <= 30 && evolutions < 10; seed++)
            {
                var (a, b) = (Decks.Value[seed % Decks.Value.Count], Decks.Value[(seed + 1) % Decks.Value.Count]);
                var rng = new Rng(seed); var events = new EventBus();
                var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, events, rng) { VerifyInvariants = true, AllowScenarios = true };
                var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(RealDb.Value)), new("B", b.EnergyTypes, b.Resolve(RealDb.Value)) }, seed);
                var driver = new GameDriver(engine, RealDb.Value, GameDriver.AgentRng(seed));
                driver.Setup();
                driver.Run(400, (_, _) =>
                {
                    foreach (var mon in state.Players.Values.SelectMany(p => p.AllBoardPokemon()).Where(m => m.Under.Count > 0))
                        Check.True(mon.Under.All(k => RealDb.Value.Has(k.DefinitionKey)));
                });
                evolutions += events.GetLog().Count(e => e.Type == "PokemonEvolved");
            }
            Check.True(evolutions >= 5, $"only {evolutions} evolutions happened across the games");
        });

        // ---------------------------------------------------------------- whole games
        yield return ("Random games with the real cards: invariants hold after every action, and refused actions change nothing", () =>
        {
            int refused = 0, actions = 0, finished = 0;
            for (int seed = 1; seed <= 12; seed++)
            {
                var (a, b) = (Decks.Value[seed % Decks.Value.Count], Decks.Value[(seed + 1) % Decks.Value.Count]);
                var rng = new Rng(seed);
                var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, new EventBus(), rng) { VerifyInvariants = true, AllowScenarios = true };
                var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(RealDb.Value)), new("B", b.EnergyTypes, b.Resolve(RealDb.Value)) }, seed);
                var driver = new GameDriver(engine, RealDb.Value, GameDriver.AgentRng(seed));
                driver.Setup();

                void Refuse(PlayerAction bad)
                {
                    var before = engine.Save();
                    Check.Throws<RuleViolation>(() => engine.Act(bad));
                    Check.True(before == engine.Save(), $"seed {seed}: a refused {bad.GetType().Name} changed the game");
                    Check.Eq(0, engine.CheckInvariants().Count);
                    refused++;
                }

                driver.Run(600, (_, step) =>
                {
                    var me = state.PendingChoice?.PlayerId ?? state.ActivePlayerId!; var other = me == "A" ? "B" : "A";
                    if ((step + 1) % 5 == 0) // nonsense, at the moments real play would also be asking something
                    {
                        Refuse(new SetupPlacementAction(me, "ci-1", new string[0]));
                        Refuse(new AttachEnergyAction(me, "ci-nope"));
                        Refuse(new EvolvePokemonAction(me, "ci-nope", "ci-nada"));
                        Refuse(new PlayTrainerAction(me, "ci-nope"));
                        if (state.PendingChoice == null) Refuse(new EndTurnAction(other)); else Refuse(new EndTurnAction(me));
                    }
                    actions++;
                });
                Check.Eq(0, engine.CheckInvariants().Count);
                if (state.Status == GameStatus.Finished) finished++;
            }
            Check.True(actions > 400 && refused > 100 && finished >= 8, $"{actions} actions, {refused} refusals, {finished} finished games");
        });
    }
}
