using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>What a real match brings only now and then: several moves of one card in a publication, and frames and pictures that come late.</summary>
public static partial class MotionChecks
{
    private static void Late(PreparedScenes scenes, string? part = null)
    {
        foreach (var (name, check) in new (string, Action<PreparedScenes>)[] { ("shared", SharedPublication), ("frame", LateFrame), ("artwork", LateArtwork), ("card", LateBake) })
            if (part == null || part == name) check(scenes);
    }

    /// <summary>The prepared turn with a Pokémon on the Bench, the Active one, and a card for it to become.</summary>
    private static (BattlefieldPresentation Shown, CardPresentation Old, CardPresentation Evolution, CardPresentation Other) ReadyToEvolve(Table table)
    {
        table.Host.MotionPace = 0;
        table.Start(() => table.Session.StartAsync("01-card-energy"));
        BattlefieldPresentation Model() => table.View.Presentation!;
        if (Model().Player.Bench.All(s => s.Pokemon == null)) { table.Submit(Model().Decision!.Actions.First(a => a.Role == ActionRole.Bench).Id); table.Settle(); }
        table.Host.MotionPace = 1;
        // No card of this hand evolves one in play. The table does not judge that, so any Pokémon in the hand will do.
        var shown = Model(); var bench = shown.Player.Bench.Select(s => s.Pokemon).OfType<CardPresentation>().First();
        return (shown, shown.Player.Active.Pokemon!, shown.Hand.Cards.First(c => shown.Decision!.Actions.All(a => a.HandCardId != c.InstanceId) && c.Name == "Vespiquen"), bench);
    }

    private static int _published;
    /// <summary>The board after these events, as the engine would publish it.</summary>
    private static BattlefieldPresentation After(BattlefieldPresentation shown, params TableEventPresentation[] events) => shown with
    {
        EventCursor = shown.EventCursor + events.Length, Revision = shown.Revision + ++_published, Decision = null,
        Events = shown.Events with { Moments = [], TableFrom = shown.EventCursor, Table = [.. events.Select((e, i) => e with { EventSequence = shown.EventCursor + i })] },
    };

    private static void SharedPublication(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 1, pace: 1);
        var view = table.View;
        var (shown, old, evolution, other) = ReadyToEvolve(table);
        string me = shown.Player.PlayerId;
        var evolved = evolution with { InstanceId = old.InstanceId };
        CardPresentation? Swapped(CardPresentation? c) => c?.InstanceId == old.InstanceId ? other : c?.InstanceId == other.InstanceId ? evolved : c;
        var player = shown.Player with
        {
            Active = shown.Player.Active with { Pokemon = Swapped(shown.Player.Active.Pokemon) },
            Bench = [.. shown.Player.Bench.Select(s => s with { Pokemon = Swapped(s.Pokemon) })], HandCount = shown.Player.HandCount - 1,
        };
        var hand = shown.Hand with { Cards = shown.Hand.Cards.Remove(evolution) };
        var evolves = new TableEventPresentation(0, TableEventKind.Evolved, me) { CardId = old.InstanceId, DefinitionKey = evolution.DefinitionKey };
        var switches = new TableEventPresentation(0, TableEventKind.Switched, me) { CardId = other.InstanceId, OtherCardId = old.InstanceId };
        foreach (var events in new[] { new[] { evolves, switches }, [switches, evolves] })
        {
            string what = string.Join(" then ", events.Select(e => e.Kind));
            Require(view.Motion.Takes(After(shown with { Player = player, Hand = hand }, events), fresh: false), "It does not move: " + what);
            table.Until(() => view.Motion.Synchronized, what: what);
            var script = view.Motion.Script!; var steps = script.Plan.Steps;
            Require(steps.Count(s => s.Kind is MotionKind.Evolve or MotionKind.Switch) == 2, "Expected both steps: " + string.Join(", ", steps.Select(s => s.Kind)));
            var tile = view.Stage!.ControlOf(old.InstanceId)!;
            // Once the first step is over, the table's own picture of the old Pokémon is gone for good.
            table.Until(() => !view.Moving || view.Motion.Elapsed > steps[0].End, what: what);
            for (int looks = 0; view.Moving; looks++)
            {
                Require(tile.Opacity == 0, "The Pokémon that evolved is still on the table: " + what);
                if (view.Motion.Elapsed > steps[1].End - 60)
                    Require(script.Movers.Count(m => m.Content.GetVisualDescendants().OfType<CardTile>().Any(t => t.Card.InstanceId == old.InstanceId) && m.SeenAt(view.Motion.Elapsed)) == 1, "The Pokémon that evolved is seen twice, or not at all: " + what);
                Table.Wait(15);
            }
            table.RequireBoard(what);
        }

        // A Trainer that leaves the middle was moved by its own step. The cards from the hand that go with it are not kept waiting for it.
        var trainer = shown.Hand.Cards.First(c => c.InstanceId != evolution.InstanceId);
        var thrown = shown.Hand.Cards.Where(c => c != trainer).Take(3).ToArray();
        var gone = thrown.Prepend(trainer).ToArray();
        Require(view.Motion.Takes(After(shown with
        {
            Hand = shown.Hand with { Cards = shown.Hand.Cards.RemoveRange(gone) },
            Player = shown.Player with { HandCount = shown.Player.HandCount - gone.Length, Discard = [.. shown.Player.Discard, .. gone] },
        }, new(0, TableEventKind.TrainerPlayed, me) { CardId = trainer.InstanceId, DefinitionKey = trainer.DefinitionKey }, new(0, TableEventKind.TurnEnded, me),
            new(0, TableEventKind.CardsDiscarded, me) { Count = thrown.Length }), fresh: false), "The discard does not move.");
        {
            var script = view.Motion.Script!; var step = script.Plan.Steps.Single(s => s.Kind == MotionKind.Discard);
            Require(step.Moves.Length == thrown.Length + 1 && step.Moves[0].From.Kind == MotionPlaceKind.Middle, "The Trainer does not go in the same step as the cards.");
            var spans = thrown.Select(c => script.MoverOf(c.InstanceId)!.Span).ToArray();
            double each = (spans[^1].From - spans[0].From) / (spans.Length - 1);
            Require(Math.Abs(spans[0].From - step.Start) < 1, $"The first card waits for one that is not there: {spans[0].From} instead of {step.Start}");
            Require(Math.Abs(spans[^1].Until - step.End) < 1.5, $"The last card does not end with its step: {spans[^1].Until} instead of {step.End}");
            Require(Math.Abs(each - 80) < 1, $"The cards leave {each} ms apart instead of 80.");
        }
        view.Motion.Finish(); table.Settle();
    }

    private static void LateFrame(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 1, pace: 1);
        var view = table.View; var commit = view.Motion.FirstFrame;
        foreach (int late in new[] { 100, 900 })
        {
            table.Start(() => table.Session.StartAsync("01-card-energy"));
            view.Motion.FirstFrame = async compositor => { await Task.Delay(late); await commit(compositor); };
            var before = view.Motion.Count;
            table.Submit(view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.AttachEnergy).Id);
            table.Until(() => view.Motion.Moving, what: "a late first frame");
            var clock = Stopwatch.StartNew(); double length = view.Motion.Length;
            table.Until(() => !view.Moving, what: "a late first frame");
            if (late < 400)
            {
                Require(view.Motion.Count.Ended == before.Ended + 1, "A first frame that was a little late did not play.");
                Require(clock.ElapsedMilliseconds > late + length - 60, $"The motion ended before its cards were there: {clock.ElapsedMilliseconds} ms for {late} + {length}");
            }
            else
            {
                Require(view.Motion.Count.Ended == before.Ended, "A motion without a frame counts as played.");
                Require(clock.ElapsedMilliseconds < late, "The table waited for a frame that did not come.");
                Require(!view.Motion.Layer.Children.Any(), "Cards are left in the air that no frame has shown.");
            }
            view.Motion.FirstFrame = commit;
            table.Settle(); table.RequireBoard("a first frame " + late + " ms late");
        }
    }

    private static void LateArtwork(PreparedScenes scenes)
    {
        int wait = 0;
        using var artwork = new ArtworkCache(64 * 1024 * 1024, 0, source => { Thread.Sleep(Volatile.Read(ref wait)); return ArtworkFolder.Open(source); });
        using var table = new Table(scenes, 1, pace: 1, artwork);
        Pictures(table, "artwork", ActionRole.PlayTrainer, late => Volatile.Write(ref wait, late));
    }

    private static void LateBake(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 1, pace: 1);
        Timer? release = null;
        try
        {
            Pictures(table, "printed card", ActionRole.Bench, late =>
            {
                release?.Dispose(); PrintedCards.Stalled = late > 0; PrintedCards.Clear();
            }, late => release = new Timer(_ => PrintedCards.Stalled = false, null, late, Timeout.Infinite));
        }
        finally { release?.Dispose(); PrintedCards.Stalled = false; }
    }

    /// <summary>Plays a move whose picture comes late: a little late it is waited for; far too late the board is shown, and no card has been seen without its picture.</summary>
    private static void Pictures(Table table, string what, ActionRole role, Action<int> delay, Action<int>? asked = null)
    {
        var view = table.View;
        foreach (int late in new[] { 150, 1500 })
        {
            delay(0);
            table.Start(() => table.Session.StartAsync("01-card-energy"));
            table.Until(() => PrintedCards.PendingCount == 0);
            delay(late);
            var before = view.Motion.Count; bool seen = false, waited = false;
            var stamp = DisplayStamp.Of(view.Presentation!);
            table.Submit(view.Presentation!.Decision!.Actions.First(a => a.Role == role).Id);
            table.Until(() => view.Moving, what: "a late " + what);
            asked?.Invoke(late);
            var clock = Stopwatch.StartNew();
            table.Until(() =>
            {
                if (!view.Moving) return true;
                if (!view.Motion.Moving) { waited = true; return false; }
                seen = true;
                foreach (var mover in view.Motion.Script!.Movers) Require(mover.Ready(), $"A card moves before its {what} is there ({late} ms late).");
                return false;
            }, what: "a late " + what);
            Require(waited, "The " + what + " was not late.");
            bool expected = late < 500;
            Require(seen == expected, expected ? $"A {what} {late} ms late was not waited for." : $"A card moved though its {what} was {late} ms late.");
            if (!expected)
            {
                Require(clock.ElapsedMilliseconds < late, $"The board came {clock.ElapsedMilliseconds} ms after the move, waiting for a {what}.");
                Require(view.Motion.Count == before, "A motion that was skipped counts as played.");
            }
            Require(DisplayStamp.Of(view.Presentation!) != stamp, "The published board is not shown.");
            delay(0);
            table.Settle(); table.RequireBoard($"a {what} {late} ms late");
        }
    }
}
