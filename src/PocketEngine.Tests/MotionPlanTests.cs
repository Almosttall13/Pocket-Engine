using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App.Presentation;
using PocketEngine.Client.Core;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>The motion plan (Milestone 7 A1): how the table gets from one published board to the next.</summary>
public static class MotionPlanTests
{
    private const string Bulbasaur = "A1:A1-001", Ivysaur = "A1:A1-002", Charmander = "A1:A1-033", Squirtle = "A1:A1-053", Pikachu = "A1:A1-094", Sabrina = "A1:A1-225",
        Research = "P-A:P-A-007", Potion = "P-A:P-A-001", Cape = "A2:A2-147";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Motion coverage (M7 A1): every visible card change of every released card is in a plan, for both players", CheckReleased);
        yield return ("Motion plan: every event type is either read for the table or listed with the reason it moves nothing, for both players", CheckEveryEvent);
        yield return ("Motion plan: the coverage check notices a lost step, a wrong end, a hidden card, a wrong order and a plan that is too long", CheckJudge);
        yield return ("Motion plan: a Knock Out plays as attack, hit, Knock Out, point, promotion, turn and draw", CheckChain);
        yield return ("Motion plan: Weakness, Bench damage, two Knock Outs, coins, Poison and recovery coins at Checkup and the last point each play in the engine's order, for both players", CheckScenes);
        yield return ("Motion plan: a drawn card is a card back to the opponent", CheckHidden);
        yield return ("Motion plan: a retreat, a switch by a card and an evolution move the cards the boards show", CheckMoves);
        yield return ("Motion plan: of two copies in the hand, the one that was played leaves it, and waits in the middle while its effect asks", CheckCopies);
        yield return ("Motion plan: the deal, the placement and the reveal of a new match, for both players", CheckOpening);
        yield return ("Motion plan: a table that cannot follow shows the published board at once", CheckJumps);
        yield return ("Motion plan: a change no event told is reported, and only the number of a Pokémon's maximum HP is quiet", CheckUntold);
        yield return ("Motion plan: a long chain plays faster and keeps its order", CheckPace);
        yield return ("Motion plan: at Fast speed the player's own drawn cards stay as long as at Normal, and nothing else does", CheckFastest);
        yield return ("Motion plan: an ordinary Knock Out attack takes less than 7 seconds at Normal speed, until the turn banner is over", CheckAttackLength);
        yield return ("Motion data: wrong or missing times and looks are refused", CheckStyles);
        yield return ("Motion plan: every publication of a real match follows the one before it", () => CheckLiveMatch().WaitAsync(TimeSpan.FromSeconds(90)).GetAwaiter().GetResult());
    }

    private static void CheckReleased()
    {
        var swept = GameplayCoverage.Released;
        var wrong = swept.SelectMany(c => c.Motion.Select(m => (Rule: m.Key, Card: c.Key, Detail: m.Value))).ToLookup(x => x.Rule);
        Check.True(wrong.Count == 0, "motion plans are wrong (docs/client/architecture/motion-plan.md):\n" + string.Join("\n", wrong.Select(rule =>
            $"  {rule.Key}, with {rule.Count()} cards: " + string.Join("; ", rule.Take(5).Select(x => x.Card + ": " + x.Detail)))));
        // The check has something to say: each card had plans, and every kind of step came up. Settle is a maximum HP that changes with what is in play (Lilligant's Toughness Aroma).
        Check.Seq([], swept.Where(c => c.Plans == 0).Select(c => c.Key), "cards without a plan");
        Check.Seq([], Enum.GetValues<MotionKind>().Except(swept.SelectMany(c => c.Moved)), "steps that never came up");
    }

    private static void CheckEveryEvent()
    {
        var types = EventReader.Types;
        Check.Seq([], TableEvents.Still.Keys.Except(types.Select(t => t.Name)), "listed, but no event type");
        foreach (var type in types)
        {
            var bus = new EventBus();
            bus.Emit(EventReader.Sample(type));
            foreach (string viewer in new[] { "A", "B" })
            {
                var read = TableEvents.Of(bus.GetLogFor(viewer).Single());
                Check.Eq(TableEvents.Still.ContainsKey(type.Name), read == null, type.Name + ": read for the table, or listed as moving nothing");
                Check.True(read?.Kind != TableEventKind.Unknown, type.Name + " as " + viewer + " sees it has no meaning on the table (TableEvents)");
            }
        }
    }

    // ------------------------------------------------------------------ the check itself

    private static void CheckJudge()
    {
        var table = Fight();
        var before = table.A.Board!;
        table.Attack();
        var after = table.A.Board!; var plan = table.A.Plan!; var styles = MotionWatch.Styles.Value;
        string[] Rules(MotionPlan changed) => [.. MotionJudge.Judge(before, after, changed, styles).Select(x => x.Rule).Distinct()];
        Check.Seq([], Rules(plan), "the plan itself is right");
        foreach (var step in plan.Steps.Where(s => s.Moves.Length + s.Cards.Length > 0 && s.Kind != MotionKind.Attack))
            Check.True(Rules(plan with { Steps = plan.Steps.Remove(step) }).Length > 0, "a plan without its " + step.Kind + " step is noticed");
        Check.True(Rules(plan with { End = MotionBoard.Of(before) }).Contains(MotionJudge.OtherEnd), "an end that is not the published board");
        Check.True(Rules(plan with { Steps = [.. plan.Steps.Reverse()] }).Contains(MotionJudge.OutOfOrder), "steps in another order");
        Check.True(Rules(plan with { Steps = plan.Steps.SetItem(plan.Steps.Length - 1, plan.Steps[^1] with { Time = 50000 }) }).Contains(MotionJudge.TooLong), "a plan that is too long");
        Check.Seq([MotionJudge.Jumped], Rules(plan with { Outcome = MotionOutcome.Jump, Why = "test" }), "a jump in the middle of a match");
        Check.True(Rules(plan with { Unexplained = ["something"] }).Contains(MotionJudge.NotTold), "a change no event told");
        // A card the player may not see: the opponent's draw with the card's name on it.
        var draw = plan.Steps.Single(s => s.Kind == MotionKind.Draw);
        string secret = table.Engine.State.Player("B").Hand[^1].InstanceId;
        var told = plan with { Steps = plan.Steps.Replace(draw, draw with { Moves = [draw.Moves[0] with { Card = new(secret, null) }] }) };
        Check.True(table.A.Hidden(told, table.Engine.State).Any(x => x.Rule == MotionJudge.HiddenCard), "a hidden card");
        Check.Seq([], table.A.Hidden(plan, table.Engine.State).Select(x => x.Rule));
    }

    // ------------------------------------------------------------------ the plan

    private static void CheckChain()
    {
        var table = Fight();
        table.Attack();
        foreach (var watch in new[] { table.A, table.B })
        {
            var plan = watch.Plan!;
            Check.Eq(MotionOutcome.Play, plan.Outcome);
            Check.Seq([MotionKind.Attack, MotionKind.Hit, MotionKind.Knockout, MotionKind.Point, MotionKind.Promote, MotionKind.Turn, MotionKind.Draw], plan.Steps.Select(s => s.Kind));
            // About 7 seconds, since the HP waits for the damage to go (owner, 2026-12-27): nothing in it is played faster to fit.
            Check.True(plan.Length is > 5000 and < 8000, "the chain takes " + plan.Length + " ms");
            Check.True(plan.Steps.All(s => s.Time == MotionWatch.Styles.Value[s.Kind].Of(opponent: s.Player != watch.Board!.Player.PlayerId).For(s.Moves.Length)), "each step takes its own time");
            Check.True(plan.Steps.Zip(plan.Steps.Skip(1)).All(p => p.Second.Start > p.First.Start && p.Second.Start <= p.First.End), "each step starts before the one before it ends");
            var knockout = plan.Steps[2];
            // It leaves with its Tool and its Energy, and the point comes from where it was.
            Check.Seq([(MotionPlaceKind.Discard, 1), (MotionPlaceKind.Discard, 1), (MotionPlaceKind.EnergyDiscard, 1)], knockout.Moves.Select(m => (m.To.Kind, m.Count)));
            Check.True(knockout.After.Side("B")!.Spots[0] == null, "the Active Spot is empty until the promotion");
            Check.Eq(new MotionPlace(MotionPlaceKind.Spot, "B"), plan.Steps[3].Moves.Single().From);
            Check.True(plan.Steps[1].After.Side("B")!.Spots[0]!.Damage > 0, "the hit shows before the Knock Out");
            Check.True(MotionBoard.Differences(plan.Steps[^1].After, MotionBoard.Of(watch.Board!)).IsEmpty, "it ends on the published board");
        }
    }

    private static void CheckScenes()
    {
        MotionKind[] knockOut = [MotionKind.Knockout, MotionKind.Point], next = [MotionKind.Turn, MotionKind.Draw];
        foreach (string viewer in new[] { "A", "B" })
            foreach (string name in MotionScenes.Names)
            {
                var scene = MotionScenes.Play(name, viewer, GameplayCoverage.Db, GameplayCoverage.RulesV4.Value);
                var plan = MotionPlanner.Plan(scene.Before, scene.After, MotionWatch.Styles.Value);
                Check.Seq([], MotionJudge.Judge(scene.Before, scene.After, plan, MotionWatch.Styles.Value).Select(x => x.Rule + ": " + x.Detail), name);
                Check.Seq(name switch
                {
                    "weakness" or "bench-damage" => [MotionKind.Attack, MotionKind.Hit, .. next],
                    "double-knockout" => [MotionKind.Attack, MotionKind.Hit, .. knockOut, MotionKind.Hit, .. knockOut, .. next],
                    "coins" => [MotionKind.Attack, MotionKind.Coins, MotionKind.Hit, .. next],
                    "poison" => [MotionKind.Attack, MotionKind.Hit, MotionKind.Status, MotionKind.Hit, .. next],
                    "confusion" => [MotionKind.Attack, MotionKind.Hit, MotionKind.Status, .. next],
                    "paralysis" => [MotionKind.Attack, MotionKind.Hit, MotionKind.Coins, MotionKind.Status, .. next],
                    "burn" => [MotionKind.Attack, MotionKind.Hit, MotionKind.Status, MotionKind.Hit, MotionKind.Coins, MotionKind.Cure, .. next],
                    "many-coins" => [MotionKind.Attack, MotionKind.Coins, MotionKind.Hit, .. knockOut],
                    "ability-heal" => [MotionKind.Ability, MotionKind.Heal],
                    "ability-hit" => [MotionKind.Ability, MotionKind.Hit],
                    "ability-coin" => [MotionKind.Ability, MotionKind.Coins, MotionKind.Status],
                    "recovery" => [MotionKind.Attack, MotionKind.Hit, MotionKind.Hit, MotionKind.Coins, MotionKind.Cure, MotionKind.Coins, MotionKind.Hit, MotionKind.Coins, .. next],
                    _ => (MotionKind[])[MotionKind.Attack, MotionKind.Hit, .. knockOut],
                }, plan.Steps.Select(s => s.Kind).Where(k => k != MotionKind.Settle), name);
                // The table finds the name of the attack or the Ability on the card by this.
                Check.True(scene.After.Events.Table.Single(e => e.Kind is TableEventKind.Attack or TableEventKind.Ability).RowId is { } row
                    && new[] { scene.Before.Player, scene.Before.Opponent }.Select(p => p.Active.Pokemon!.Face!).Any(f => f.Attacks.Concat(f.Abilities).Any(a => a.Id == row)), name);
                // Many coins take no longer than the data allows, and what a coin says stays when the same card has more to say.
                foreach (var coins in plan.Steps.Where(s => s.Kind == MotionKind.Coins))
                {
                    var style = MotionWatch.Styles.Value[MotionKind.Coins];
                    int flipped = scene.After.Events.Moments.Where(m => coins.Events.Contains(m.EventSequence)).Sum(m => m.Coins.Length);
                    Check.Eq(style.Time.For(flipped) + coins.Rest, coins.Time, name + ": " + flipped + " coins");
                    Check.True(coins.Rest <= style.Rest && (name == "recovery" || coins.Rest == 0), name + " rests " + coins.Rest);
                }
                if (name == "recovery") Check.True(plan.Steps.Any(s => s.Rest > 0), "a recovery coin's result can be read before the next");
            }
    }

    private static void CheckHidden()
    {
        var table = new Table();
        table.Active(Bulbasaur, Charmander);
        for (int i = 0; i < 5; i++) table.Put("A", Pikachu, "deck");
        var card = table.Put("A", Research, "hand");
        table.Start();
        table.Do(new PlayTrainerAction("A", card.InstanceId));
        MotionStep own = table.A.Plan!.Steps.Single(s => s.Kind == MotionKind.Draw), other = table.B.Plan!.Steps.Single(s => s.Kind == MotionKind.Draw);
        Check.True(own.Moves.Length == 2 && own.Moves.All(m => m.Card?.DefinitionKey == Pikachu), "two cards in one step, which their owner sees");
        Check.True(other.Moves.Length == 2 && other.Moves.All(m => m.Card == null), "the opponent sees two card backs");
        Check.True(table.B.Plan.Steps.All(s => s.After.Side("A")!.Hand.IsEmpty), "and never the hand");
        Check.Eq(2, other.After.Side("A")!.HandCount);
        Check.Seq([MotionKind.Trainer, MotionKind.Draw, MotionKind.Discard], table.B.Plan.Steps.Select(s => s.Kind));
    }

    private static void CheckMoves()
    {
        var table = new Table();
        var (old, _) = table.Active(Bulbasaur, Charmander);
        old.AttachedEnergy.AddRange(["grass", "fire"]);
        var bench = table.Put("A", Pikachu, "bench");
        var foe = table.Put("B", Squirtle, "bench"); table.Put("B", Pikachu, "bench");
        var evolution = table.Put("A", Ivysaur, "hand"); var sabrina = table.Put("A", Sabrina, "hand");
        table.Start();
        table.Do(table.Legal<EvolvePokemonAction>("A").First());
        var evolve = table.B.Plan!.Steps.Single();
        Check.Eq((MotionKind.Evolve, evolution.InstanceId, Ivysaur), (evolve.Kind, table.A.Plan!.Steps.Single().Moves.Single().Card!.Id, evolve.After.Side("A")!.Spots[0]!.DefinitionKey));
        table.Do(table.Legal<RetreatAction>("A").First());
        var retreat = table.B.Plan!.Steps.Single();
        Check.Eq(MotionKind.Switch, retreat.Kind);
        Check.Eq(2, retreat.Moves.Count(m => m.Energy != null && m.To.Kind == MotionPlaceKind.EnergyDiscard), "its cost goes to the discarded Energy");
        Check.Eq((bench.InstanceId, old.InstanceId), (retreat.After.Side("A")!.Spots[0]!.Id, retreat.After.Side("A")!.Spots[1]!.Id));
        // The new event says who came in and who went out.
        var out2 = table.Engine.State.Player("B").Active!;
        table.Do(new PlayTrainerAction("A", sabrina.InstanceId));
        table.Do(new SubmitChoiceAction("B", ChoiceResponse.ForInstance(table.Engine.State.PendingChoice!.ContextId, foe.InstanceId)));
        var switched = (ActiveSwitched)table.Events.GetLog().Last(e => e.Data is ActiveSwitched).Data!;
        Check.Eq(new ActiveSwitched("B", foe.InstanceId, out2.InstanceId), switched);
        Check.Seq([MotionKind.Switch, MotionKind.Discard], table.A.Plan!.Steps.Select(s => s.Kind));
        Check.Seq([foe.InstanceId, out2.InstanceId], table.A.Plan.Steps[0].Cards);
        Check.True(table.A.Board!.Events.Recent.Contains("Charmander switched with Squirtle"), "the Battle Log says it: " + table.A.Board.Events.Recent);
    }

    private static void CheckCopies()
    {
        var table = new Table();
        table.Active(Bulbasaur, Charmander).A.Damage = 30; table.Put("A", Pikachu, "bench").Damage = 30;
        var first = table.Put("A", Potion, "hand"); var second = table.Put("A", Potion, "hand"); var sabrina = table.Put("A", Sabrina, "hand");
        table.Put("B", Squirtle, "bench"); table.Put("B", Pikachu, "bench");
        table.Start();
        table.Do(table.Legal<PlayTrainerAction>("A").First(a => a.HandCardInstanceId == second.InstanceId));
        Check.Eq(second.InstanceId, ((TrainerPlayed)table.Events.GetLog().Last(e => e.Data is TrainerPlayed).Data!).InstanceId);
        foreach (var watch in new[] { table.A, table.B })
            Check.Eq((MotionKind.Trainer, second.InstanceId), (watch.Plan!.Steps[0].Kind, watch.Plan.Steps[0].Moves.Single().Card!.Id));
        Check.Seq([first.InstanceId, sabrina.InstanceId], table.A.Plan!.Steps[0].After.Side("A")!.Hand.Select(c => c.Id), "the other copy stays");
        if (table.Engine.State.PendingChoice != null) table.Do(table.Legal<SubmitChoiceAction>("A").First());
        // Sabrina asks the opponent: she is in no pile until they answer.
        table.Do(new PlayTrainerAction("A", sabrina.InstanceId));
        Check.True(table.Engine.State.PendingChoice != null, "Sabrina asks");
        Check.Seq([MotionKind.Trainer], table.B.Plan!.Steps.Select(s => s.Kind));
        Check.Eq(sabrina.InstanceId, table.B.Plan.End.Resolving?.Card.Id);
        table.Do(table.Legal<SubmitChoiceAction>("B").First());
        Check.True(table.B.Plan!.End.Resolving == null, "her effect is over");
        Check.Eq(new MotionPlace(MotionPlaceKind.Middle, "A"), table.B.Plan.Steps.Single(s => s.Kind == MotionKind.Discard).Moves.Single().From);
    }

    private static void CheckOpening()
    {
        var events = new EventBus();
        var engine = new RulesEngine(GameplayCoverage.RulesV4.Value, GameplayCoverage.Db, events, new Rng(5));
        List<DeckListEntry> deck = [new(Bulbasaur, 2), new(Charmander, 2), new(Squirtle, 2), new(Pikachu, 2), new("A1:A1-105", 2), new("A1:A1-046", 2), new(Potion, 2), new(Research, 2), new(Sabrina, 2), new("P-A:P-A-005", 2)];
        engine.StartGameState("opening", [new("A", ["grass"], deck), new("B", ["fire"], deck)], 5);
        MotionWatch[] both = [new("A", GameplayCoverage.Db, GameplayCoverage.RulesV4.Value), new("B", GameplayCoverage.Db, GameplayCoverage.RulesV4.Value)];
        void Publish() { foreach (var w in both) Check.Seq([], w.Publish(engine, events).Select(x => x.Rule + ": " + x.Detail)); }
        Publish();
        foreach (var watch in both)
        {
            Check.Seq([MotionKind.Shuffle, MotionKind.Deal], watch.Plan!.Steps.Take(2).Select(s => s.Kind));
            var deal = watch.Plan.Steps[1];
            string you = watch.Board!.Player.PlayerId;
            Check.True(deal.Moves.Where(m => m.To.PlayerId == you).All(m => m.Card?.DefinitionKey != null) && deal.Moves.Where(m => m.To.PlayerId != you).All(m => m.Card == null), "only your own cards turn up");
            Check.Eq(10, deal.Moves.Sum(m => m.Count));
            // The table draws the full decks first, and the same plan leads from there to the cards that were dealt.
            var undealt = MotionPlanner.BeforeDeal(watch.Board)!;
            Check.True(undealt.Hand.Cards.IsEmpty && undealt is { Decision: null, Player: { DeckCount: 20, HandCount: 0 }, Opponent: { DeckCount: 20, HandCount: 0 } } && undealt.Revision != watch.Board.Revision);
            var plan = MotionPlanner.Plan(undealt, watch.Board, MotionWatch.Styles.Value);
            Check.Eq(MotionOutcome.Play, plan.Outcome); Check.Seq(watch.Plan.Steps.Select(s => (s.Kind, s.Start, s.Time)), plan.Steps.Select(s => (s.Kind, s.Start, s.Time)));
            Check.Seq([], MotionBoard.Differences(watch.Plan.End, plan.End)); Check.Seq([], plan.Unexplained);
        }
        var driver = new GameDriver(engine, GameplayCoverage.Db, GameDriver.AgentRng(5), ["A", "B"]);
        var dealt = both[0].Board!;
        Check.True(driver.SetupStepAsync().AsTask().GetAwaiter().GetResult()); Publish();
        var hidden = both[1].Plan!.Steps.Single();
        Check.True(hidden.Kind == MotionKind.Place && hidden.Moves.All(m => m.Card == null), "the opponent lays cards face down");
        Check.True(both[0].Plan!.Steps.Single().Moves.All(m => m.Card != null), "your own you know");
        // A table that let you place them on the board has them there already: nothing moves, and the plan ends on the same board.
        var placed = both[0].Board!;
        var mine = placed.Player.Bench.Select(b => b.Pokemon).Prepend(placed.Player.Active.Pokemon).OfType<CardPresentation>().ToArray();
        var asked = dealt with { Decision = new(new(dealt.SessionId, 1, dealt.ViewerId), "", [], new([.. mine], placed.Player.Bench.Length), null) };
        var there = MotionPlanner.Plan(OpeningDraft.Placed(asked, new PlaceOpeningIntent(mine[0].InstanceId, [.. mine.Skip(1).Select(c => c.InstanceId)])), placed, MotionWatch.Styles.Value);
        Check.True(there.Steps.IsEmpty && there.Unexplained.IsEmpty && MotionBoard.Differences(there.End, MotionBoard.Of(placed)).IsEmpty, "cards that are on their spots stay there");
        Check.True(driver.SetupStepAsync().AsTask().GetAwaiter().GetResult()); Publish();
        foreach (var watch in both)
        {
            var reveal = watch.Plan!.Steps.Single(s => s.Kind == MotionKind.Reveal);
            Check.True(reveal.Moves.Length > 0 && reveal.Moves.All(m => m.Card?.DefinitionKey != null && m.From == m.To), "the opponent's cards turn over where they lie");
            Check.True(reveal.Moves.All(m => m.To.PlayerId != watch.Board!.Player.PlayerId));
            Check.True(MotionPlanner.BeforeDeal(watch.Board!) == null, "a match is dealt once");
            Check.True(watch.Plan.Steps.Where(s => s.Kind == MotionKind.Turn).All(s => s.Time == 0), "the start of a match has banners of its own");
        }
    }

    private static void CheckJumps()
    {
        var table = Fight(); var styles = MotionWatch.Styles.Value;
        var first = table.A.Board!;
        table.Attack();
        var second = table.A.Board!;
        void Jumps(BattlefieldPresentation? before, BattlefieldPresentation after, string why)
        {
            var plan = MotionPlanner.Plan(before, after, styles);
            Check.Eq((MotionOutcome.Jump, why), (plan.Outcome, plan.Why!));
            Check.True(plan.Steps.IsEmpty && MotionBoard.Differences(plan.End, MotionBoard.Of(after)).IsEmpty, "it shows the published board");
        }
        Jumps(null, second, "a match that was not dealt here");
        Jumps(first with { SessionId = new(99) }, second, "a match that was not dealt here");
        Jumps(first, second with { IsStale = true }, "the board is not live");
        Jumps(first, second with { IsReadOnly = true }, "the board is not live");
        Jumps(first, table.B.Board!, "another view");
        Jumps(first, second with { EventCursor = first.EventCursor }, "the board changed without an event");
        Jumps(first with { EventCursor = first.EventCursor - 1 }, second, "a publication was not shown");
        Jumps(first, second with { Events = second.Events with { Table = second.Events.Table.Add(new(second.EventCursor, TableEventKind.Unknown, null)) } }, "an event the plan does not know");
        // The same board again, in other words or with another draft.
        Check.Eq(MotionOutcome.Nothing, MotionPlanner.Plan(second, second with { Revision = second.Revision + 1 }, styles).Outcome);
    }

    private static void CheckUntold()
    {
        var table = Fight(); var styles = MotionWatch.Styles.Value;
        var before = table.A.Board!;
        var after = before with { EventCursor = before.EventCursor + 1, Events = before.Events with { Table = [], TableFrom = before.EventCursor } };
        BattlefieldPresentation Changed(Func<CardPresentation, CardPresentation> change) =>
            after with { Player = after.Player with { Active = after.Player.Active with { Pokemon = change(after.Player.Active.Pokemon!) } } };
        Check.Eq(MotionOutcome.Nothing, MotionPlanner.Plan(before, after, styles).Outcome);
        var quiet = MotionPlanner.Plan(before, Changed(p => p with { MaxHp = p.MaxHp + 20 }), styles);
        Check.True(quiet.Unexplained.IsEmpty, "maximum HP follows from what is in play");
        Check.Seq(MotionPlanner.Quiet.Keys, quiet.Quiet);
        var untold = MotionPlanner.Plan(before, Changed(p => p with { Damage = p.Damage + 20 }), styles);
        Check.Eq(1, untold.Unexplained.Length);
        Check.Eq(MotionKind.Settle, untold.Steps.Single().Kind);
        Check.True(MotionBoard.Differences(untold.Steps[^1].After, untold.End).IsEmpty, "it ends on the published board all the same");
        var lost = MotionPlanner.Plan(before, after with { Opponent = after.Opponent with { DeckCount = after.Opponent.DeckCount - 1 } }, styles);
        Check.Eq(1, lost.Unexplained.Length);
    }

    private static void CheckPace()
    {
        var table = Fight();
        var before = table.A.Board!;
        table.Attack();
        var data = JsonNode.Parse(File.ReadAllText(MotionWatch.StylesPath))!;
        data["longest"] = 700; data["longestAttack"] = 700;
        foreach (var (_, step) in data["steps"]!.AsObject()) // no step may take longer than a whole plan
            foreach (string time in new[] { "time", "each", "most" }) if (step![time] is { } ms && ms.GetValue<int>() > 700) step[time] = 700;
        var plan = MotionPlanner.Plan(before, table.A.Board!, MotionStyles.Parse(data.ToJsonString()));
        Check.True(plan.Length is > 650 and <= 700, "it takes " + plan.Length + " ms");
        Check.Seq(table.A.Plan!.Steps.Select(s => s.Kind), plan.Steps.Select(s => s.Kind));
        // One value makes all of it faster or slower.
        foreach (double pace in new[] { 0.7, 1.5 })
        {
            var paced = MotionPlanner.Plan(before, table.A.Board!, MotionWatch.Styles.Value.AtPace(pace));
            Check.True(Math.Abs(paced.Length - table.A.Plan.Length * pace) <= 5, $"at {pace} it takes {paced.Length} ms instead of {table.A.Plan.Length}");
            Check.Seq(table.A.Plan.Steps.Select(s => s.Kind), paced.Steps.Select(s => s.Kind));
        }
        // Reduced motion: the same steps in the same order, none longer than a fade or, for a card that is shown and what has to be read, a look at it.
        var reduced = MotionPlanner.Plan(before, table.A.Board!, MotionWatch.Styles.Value.Reduced());
        Check.Seq(table.A.Plan.Steps.Select(s => s.Kind), reduced.Steps.Select(s => s.Kind));
        Check.True(reduced.Steps.All(s => s.Time <= 240 || s.Time <= 900 && (s.Look == MotionLook.Show || s.Kind is MotionKind.Attack or MotionKind.Hit or MotionKind.Turn or MotionKind.Knockout or MotionKind.Point)) && reduced.Length < table.A.Plan.Length);
        Check.Throws<ArgumentOutOfRangeException>(() => MotionWatch.Styles.Value.AtPace(0));
        Check.True(plan.Steps.All(s => s.Time > 0) && plan.Steps.Zip(plan.Steps.Skip(1)).All(p => p.First.Start < p.Second.Start));
    }

    /// <summary>Two large cards in the same second flash more often than three times (docs/client/architecture/motion-plan.md).</summary>
    private static void CheckFastest()
    {
        var styles = MotionWatch.Styles.Value; const double speed = ClientSettings.FastPace; var fast = styles.AtPace(speed); // Fast in Settings
        Check.Eq(styles[MotionKind.Draw].Time, fast[MotionKind.Draw].Time);
        Check.Eq((int)Math.Round(styles[MotionKind.Draw].Opponent!.Value.First * speed), fast[MotionKind.Draw].Opponent!.Value.First);
        Check.Eq((int)Math.Round(styles[MotionKind.Trainer].Time.First * speed), fast[MotionKind.Trainer].Time.First);
        Check.Eq(styles[MotionKind.Draw].Time.First * 2, styles.AtPace(2)[MotionKind.Draw].Time.First, "a slower speed is not held back");
        Check.True(styles.Reduced().AtPace(speed)[MotionKind.Draw].Time.First < styles.Reduced()[MotionKind.Draw].Time.First, "reduced motion has no large cards");
        Check.True(fast.Stretched(.5)[MotionKind.Draw].Time.First == fast[MotionKind.Draw].Time.First / 2, "a check can play all of it faster");
        foreach (string viewer in new[] { "A", "B" })
        {
            var scene = MotionScenes.Play("trainer", viewer, GameplayCoverage.Db, GameplayCoverage.RulesV4.Value);
            var normal = MotionPlanner.Plan(scene.Before, scene.After, styles); var quick = MotionPlanner.Plan(scene.Before, scene.After, fast);
            double Of(MotionPlan plan, MotionKind kind) => plan.Steps.First(s => s.Kind == kind).Time;
            Check.True(Math.Abs(Of(quick, MotionKind.Draw) - Of(normal, MotionKind.Draw) * (viewer == "A" ? 1 : speed)) <= 2, $"{viewer} sees the drawn cards for {Of(quick, MotionKind.Draw)} ms, and {Of(normal, MotionKind.Draw)} at Normal");
            Check.True(Math.Abs(Of(quick, MotionKind.Trainer) - Of(normal, MotionKind.Trainer) * speed) <= 2, $"{viewer} sees the Trainer for {Of(quick, MotionKind.Trainer)} ms, and {Of(normal, MotionKind.Trainer)} at Normal");
        }
    }

    /// <summary>The Milestone 9 plan aims at about 6 seconds, the turn banner included. With its promotion it is 6.6; Milestone 7 had 5.6.</summary>
    private static void CheckAttackLength()
    {
        var table = Fight();
        table.Attack();
        foreach (var plan in new[] { table.A.Plan!, table.B.Plan! })
        {
            var turn = plan.Steps.Single(s => s.Kind == MotionKind.Turn);
            Check.True(turn.End is > 5000 and < 7000, $"the turn banner is over after {turn.End} ms: " + string.Join(", ", plan.Steps.Select(s => $"{s.Kind} {s.Start:0}-{s.End:0}")));
        }
    }

    private static void CheckStyles()
    {
        string file = File.ReadAllText(MotionWatch.StylesPath);
        var styles = MotionStyles.Parse(file);
        void Refused(Action<JsonNode> change) { var data = JsonNode.Parse(file)!; change(data); Check.Throws<InvalidDataException>(() => MotionStyles.Parse(data.ToJsonString())); }
        Refused(d => d["version"] = 2);
        Refused(d => d["overlap"] = 1);
        Refused(d => d["longest"] = 0);
        Refused(d => d["longestAttack"] = 1);
        // Only what has an attack in it, or what follows from one, may take longer than any other chain.
        Check.Eq(styles.Longest, styles.LongestOf([MotionKind.Trainer, MotionKind.Draw, MotionKind.Discard]));
        foreach (var kind in new[] { MotionKind.Attack, MotionKind.Hit, MotionKind.Heal, MotionKind.Status, MotionKind.Knockout, MotionKind.Point }) Check.Eq(styles.LongestAttack, styles.LongestOf([MotionKind.Draw, kind]));
        Refused(d => d.AsObject().Remove("reduced"));
        Refused(d => d["reduced"]!["fade"] = 0);
        Refused(d => d["reduced"]!["show"] = 100);
        Refused(d => d.AsObject().Remove("glides"));
        Refused(d => d["glides"]!.AsObject().Remove("place"));
        Refused(d => d["glides"]!["hand"] = 0);
        Refused(d => d["glides"]!["back"] = 5000);
        Refused(d => d.AsObject().Remove("menus"));
        Refused(d => d["menus"]!.AsObject().Remove("card"));
        Refused(d => d["menus"]!["sheet"] = 201); // menus never make the player wait
        Refused(d => d["menus"]!["pop"] = 3);
        Refused(d => d.AsObject().Remove("result"));
        Refused(d => d["result"]!["count"] = 0);
        Refused(d => d["result"]!["burst"]!["color"] = "gold");
        Refused(d => d["result"]!.AsObject().Remove("burst"));
        Check.True(styles.AtPace(2) is var slow && slow.Menus.Sheet == styles.Menus.Sheet * 2 && slow.Menus.Rise == styles.Menus.Rise && slow.Result.Burst.Time == styles.Result.Burst.Time * 2);
        Check.True(styles.Reduced() is var less && less.Menus.Sheet <= 240 && less.Result.Fade <= 240);
        // What the player does on the table follows Animation speed and reduced motion like the rest.
        Check.Eq(styles.Glides.Place * 2, styles.AtPace(2).Glides.Place);
        Check.True(styles.Reduced().Glides is var fades && fades.Place <= styles.Glides.Place && fades.Place <= 240 && fades.Hand > 0);
        Refused(d => d["steps"]!.AsObject().Remove("draw"));
        Refused(d => d["steps"]!["draw"]!["fastest"] = 1.5);
        Refused(d => d["steps"]!["draw"]!["fastest"] = -1);
        Refused(d => d["steps"]!["teleport"] = new JsonObject { ["time"] = 1, ["look"] = "slide" });
        Refused(d => d["steps"]!["draw"]!["look"] = "explode");
        Refused(d => d["steps"]!["draw"]!["time"] = -1);
        Refused(d => d["steps"]!["draw"]!["time"] = 99999);
        Refused(d => d["steps"]!["draw"]!["each"] = -1);
        Refused(d => d["steps"]!["coins"]!["most"] = 100);
        Refused(d => d["steps"]!["coins"]!["rest"] = -1);
        Refused(d => d["steps"]!["turn"]!["overlap"] = 1);
        Refused(d => d.AsObject().Remove("effects"));
        Refused(d => d["effects"]!["glow"]!["color"] = "yellow");
        Refused(d => d["effects"]!["count"] = 0);
        Refused(d => d["effects"]!["conditions"]!.AsObject().Remove("burned"));
        Refused(d => d["effects"]!["conditions"]!["burned"]!["enter"] = "teleport");
        Refused(d => d["effects"]!["conditions"]!["burned"]!["parts"] = "snow");
        Refused(d => d["effects"]!["conditions"]!["burned"]!["tint"] = 1.5);
        Refused(d => d["effects"]!["conditions"]!["burned"]!["count"] = 0);
        Refused(d => d["effects"]!.AsObject().Remove("energy"));
        Refused(d => d["effects"]!["energy"]!.AsObject().Remove("beam"));
        Refused(d => d["effects"]!["energy"]!["burst"]!.AsObject().Remove("tool"));
        Refused(d => d["effects"]!["energy"]!["land"]!["color"] = "blue");
        Refused(d => d["effects"]!["energy"]!["rush"]!["count"] = 0);
        Refused(d => d["effects"]!["energy"]!["attack"]!["time"] = 5000);
        var coins = styles[MotionKind.Coins].Time;
        Check.Seq([coins.First, coins.First + coins.Each, coins.Most, coins.Most], new[] { 1, 2, 9, 40 }.Select(coins.For));
        Refused(d => d["steps"]!["draw"]!["opponent"]!["time"] = -1);
        // Each further card takes its own time, and the opponent's, which stay face down, take less.
        var draw = styles[MotionKind.Draw];
        Check.Eq(draw.Time.First + 2 * draw.Time.Each, draw.Of(opponent: false).For(3));
        Check.True(draw.Of(opponent: true).For(3) < draw.Of(opponent: false).First, "the opponent's cards are not shown up close");
        Check.Eq(styles[MotionKind.Play].Time, styles[MotionKind.Play].Of(opponent: true));
        // A table that draws only some of the steps does not wait for the others.
        var only = styles.Only(new HashSet<MotionKind> { MotionKind.Draw });
        Check.Eq(draw, only[MotionKind.Draw]); Check.Eq(0, only[MotionKind.Heal].Time.For(4));
    }

    /// <summary>As the client will use it: the boards a real session publishes, each compared with the one before, while the AI plays the other side.</summary>
    private static async Task CheckLiveMatch()
    {
        using var host = new ClientCoreTests.SingleThreadHost();
        long seed = 4100;
        var plans = new ConcurrentQueue<MotionPlan>(); var faults = new ConcurrentQueue<string>();
        var session = await host.On(() =>
        {
            var s = new ClientSession(ClientCoreTests.Catalog(), nextSeed: () => seed++) { AiPacing = TimeSpan.Zero };
            BattlefieldPresentation? shown = null;
            s.Controller.ViewChanged += () =>
            {
                if (s.Project(false) is not { } board || board.IsStale) return;
                var plan = MotionPlanner.Plan(shown, board, MotionWatch.Styles.Value);
                foreach (var (rule, detail) in MotionJudge.Judge(shown, board, plan, MotionWatch.Styles.Value)) faults.Enqueue(rule + ": " + detail);
                shown = board; plans.Enqueue(plan);
            };
            return s;
        });
        long surface = await host.On(session.AttachSurface);
        async Task<DisplayStamp> Shown() => await host.On(() => { var stamp = DisplayStamp.Of(session.Project(false)!); session.Acknowledge(surface, stamp); return stamp; });
        await session.StartNewMatchAsync("pikachu-ex", "honey-gather");
        await Until(host, () => session.Project(false)?.Decision?.Opening != null && !session.Busy);
        var opening = await host.On(() => session.Project(false)!.Decision!.Opening!);
        await session.EditOpeningAsync(await Shown(), new PlaceOpeningIntent(opening.Candidates[0].InstanceId, []));
        Check.True(await session.SubmitOpeningAsync(await Shown()), "Ready is sent");
        for (int turn = 0; turn < 4; turn++)
        {
            await Until(host, () => session.Project(false) is { } m && (m.Result != null || m.Decision?.Actions.Any(a => a.Role == ActionRole.EndTurn) == true) && !session.Busy);
            if (await host.On(() => session.Project(false)!.Result != null)) break;
            var stamp = await Shown();
            var end = await host.On(() => session.Project(false)!.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn).Id);
            Check.True(await session.SubmitAsync(stamp, end), "End Turn is sent");
        }
        await session.CloseAsync();
        Check.Seq([], faults, "every publication is explained by its events");
        var played = plans.SelectMany(p => p.Steps).Select(s => s.Kind).ToHashSet();
        Check.True(played.IsSupersetOf([MotionKind.Deal, MotionKind.Place, MotionKind.Reveal, MotionKind.Turn, MotionKind.Draw]), "the match was played: " + string.Join(", ", played));
        Check.Seq([], plans.Where(p => p.Outcome == MotionOutcome.Jump).Select(p => p.Why!), "nothing jumps");
    }

    private static async Task Until(ClientCoreTests.SingleThreadHost host, Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(60);
        while (!await host.On(condition)) { if (DateTime.UtcNow > limit) throw new TimeoutException("the match did not go on"); await Task.Delay(5); }
    }

    // ------------------------------------------------------------------ tables

    /// <summary>A Bulbasaur that Knocks Out the Charmander before it, which has a Tool, one Energy and one Pokémon to take its place.</summary>
    private static Table Fight()
    {
        var table = new Table();
        var (attacker, target) = table.Active(Bulbasaur, Charmander);
        attacker.AttachedEnergy.AddRange(["grass", "grass"]);
        target.Damage = 50; target.AttachedEnergy.Add("fire"); target.AttachTool(Cape);
        table.Put("B", Squirtle, "bench");
        foreach (string p in new[] { "A", "B" }) for (int i = 0; i < 5; i++) table.Put(p, Pikachu, "deck");
        table.Start();
        return table;
    }

    /// <summary>A board made by hand, published to both players after each action; every plan is judged.</summary>
    private sealed class Table
    {
        public EventBus Events { get; } = new();
        public RulesEngine Engine { get; }
        public MotionWatch A { get; } = new("A", GameplayCoverage.Db, GameplayCoverage.RulesV4.Value);
        public MotionWatch B { get; } = new("B", GameplayCoverage.Db, GameplayCoverage.RulesV4.Value);
        private int _made;

        public Table()
        {
            Engine = new RulesEngine(GameplayCoverage.RulesV4.Value, GameplayCoverage.Db, Events, new Rng(3)) { AllowScenarios = true };
            List<DeckListEntry> deck = [new(Bulbasaur, 20)];
            Engine.StartGameState("motion", [new("A", ["grass"], deck), new("B", ["fire"], deck)], 3, DeckRules.Scenario);
            foreach (var p in Engine.State.Players.Values) { p.Hand.Clear(); p.Deck.Clear(); p.Discard.Clear(); p.Bench.Clear(); p.Active = null; p.SetupReady = true; p.TurnsTaken = 3; }
        }

        public CardInstance Put(string player, string key, string zone)
        {
            var card = CardInstance.Restore("t-" + (++_made).ToString(CultureInfo.InvariantCulture), key, player);
            var p = Engine.State.Player(player);
            card.TurnPlayed = 1;
            switch (zone) { case "hand": p.Hand.Add(card); break; case "deck": p.Deck.Add(card); break; case "bench": p.Bench.Add(card); break; default: p.Active = card; break; }
            return card;
        }
        public (CardInstance A, CardInstance B) Active(string a, string b) => (Put("A", a, "active"), Put("B", b, "active"));

        public void Start()
        {
            var s = Engine.State;
            s.Status = GameStatus.InProgress; s.Phase = TurnPhase.Action; s.TurnNumber = 7; s.ActivePlayerId = "A";
            Engine.RebaselineInvariants();
            Publish();
        }
        public IEnumerable<T> Legal<T>(string player) where T : PlayerAction => Engine.GenerateLegalActions(player).OfType<T>();
        public void Attack() => Do(Legal<AttackAction>("A").First());
        public void Do(PlayerAction action) { Engine.PerformAction(action); Publish(); }
        private void Publish() { foreach (var w in new[] { A, B }) Check.Seq([], w.Publish(Engine, Events).Select(x => x.Rule + ": " + x.Detail)); }
    }
}
