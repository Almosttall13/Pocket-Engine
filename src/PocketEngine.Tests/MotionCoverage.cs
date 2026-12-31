using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Client.Core;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;

namespace PocketEngine.Tests;

/// <summary>
/// Follows one match as one player's table would (Milestone 7 A1): each time the engine stops, the board is published to that player and a motion plan is made from
/// the board before it. The plan is judged without the planner's help, from the boards and the engine's own state.
/// </summary>
internal sealed class MotionWatch(string viewer, CardDatabase cards, Ruleset rules)
{
    public static string StylesPath => Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia/Assets/Layout/motion.json");
    public static readonly Lazy<MotionStyles> Styles = new(() => MotionStyles.Parse(File.ReadAllText(StylesPath)));

    private readonly BattlefieldProjector _projector = new(cards, rules, CultureInfo.GetCultureInfo("en"));
    private readonly MatchHistory _history = new(cards, CultureInfo.GetCultureInfo("en"));
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private int _cursor, _revision;
    public BattlefieldPresentation? Board { get; private set; }
    public MotionPlan? Plan { get; private set; }

    /// <summary>Publishes the engine's board and returns what is wrong with the plan to it: a rule and one case.</summary>
    public IReadOnlyList<(string Rule, string Detail)> Publish(RulesEngine engine, EventBus events)
    {
        var view = engine.ViewFor(viewer);
        var sent = events.GetLogSince(_cursor).Select(e => e.ProjectFor(viewer)).ToList();
        if (Board != null && sent.Count == 0) return [];
        _cursor = events.Count;
        var update = new SeatUpdate(view, sent, _cursor, null) { SessionId = new(1), Revision = ++_revision };
        _history.Add(update);
        var before = Board;
        Board = _projector.Project(update, _history.Snapshot());
        Plan = MotionPlanner.Plan(before, Board, Styles.Value);
        foreach (var e in sent) Learn(e.Payload.Values);
        foreach (var p in view.Players.Values) foreach (var c in p.AllBoardPokemon().Concat(p.Hand).Concat(p.Discard)) _known.Add(c.InstanceId);
        if (view.Stadium is { } stadium) _known.Add(stadium.InstanceId);
        if (Plan.Outcome == MotionOutcome.Nothing && Plan.Unexplained.IsEmpty) return [];
        string types = string.Join(",", sent.Select(e => e.Type));
        return [.. MotionJudge.Judge(before, Board, Plan, Styles.Value).Concat(Hidden(Plan, engine.State)).Select(x => (x.Rule, x.Detail + " [seen by " + viewer + "; " + types + "]"))];
    }

    private void Learn(object? value)
    {
        switch (value)
        {
            case string text: _known.Add(text); break;
            case IDictionary map: Learn(map.Values); break;
            case IEnumerable list: foreach (var item in list) Learn(item); break;
        }
    }

    /// <summary>The cards in a plan that this player was never shown, and those that are said to be another card than they are.</summary>
    public IEnumerable<(string Rule, string Detail)> Hidden(MotionPlan plan, GameState state)
    {
        var real = state.Players.Values.SelectMany(p => p.Deck.Concat(p.Hand).Concat(p.Discard)).ToDictionary(c => c.InstanceId, c => c.DefinitionKey, StringComparer.Ordinal);
        foreach (var card in MotionJudge.Cards(plan))
            if (card.Id.Length > 0 && !_known.Contains(card.Id)) yield return (MotionJudge.HiddenCard, card.Id + " is " + real.GetValueOrDefault(card.Id));
        foreach (var card in plan.Steps.SelectMany(s => s.After.Sides).SelectMany(s => s.Hand.Concat(s.Discard)).Distinct())
            if (card.DefinitionKey != null && real.TryGetValue(card.Id, out var key) && key != card.DefinitionKey) yield return (MotionJudge.WrongCard, card.Id + " is " + key + ", not " + card.DefinitionKey);
    }
}

/// <summary>What has to be true of every motion plan.</summary>
internal static class MotionJudge
{
    public const string Jumped = "jumps", NotTold = "change not told", OtherEnd = "other end", NoMove = "card changes place without a move", NoCount = "a count changes without a move",
        NoCard = "a card changes without its step", NoStep = "an event without a step", HiddenCard = "hidden card", WrongCard = "wrong card", OutOfOrder = "out of order", TooLong = "too long";

    /// <summary>Every card a plan names, in its moves and in its boards.</summary>
    public static IEnumerable<MotionCard> Cards(MotionPlan plan) => plan.Steps.SelectMany(s => s.Moves).Select(m => m.Card).OfType<MotionCard>()
        .Concat(plan.Steps.Select(s => s.After).Append(plan.End).SelectMany(b => b.Sides.SelectMany(s => s.Hand.Concat(s.Discard).Concat(s.Spots.OfType<MotionPokemon>().Select(p => new MotionCard(p.Id, null))))
            .Concat(new[] { b.Stadium?.Card, b.Resolving?.Card }.OfType<MotionCard>()))).Distinct();

    public static IEnumerable<(string Rule, string Detail)> Judge(BattlefieldPresentation? before, BattlefieldPresentation after, MotionPlan plan, MotionStyles styles)
    {
        if (plan.Outcome == MotionOutcome.Jump) { if (before != null) yield return (Jumped, plan.Why!); yield break; }
        foreach (string change in plan.Unexplained) yield return (NotTold, change);
        foreach (string quiet in plan.Quiet) if (!MotionPlanner.Quiet.ContainsKey(quiet)) yield return (NotTold, quiet + " has no reason");
        var published = MotionBoard.Of(after);
        // A match that is dealt starts with every card in its deck.
        var board = before != null ? MotionBoard.Of(before) : published with
        {
            Stadium = null, Resolving = null,
            Sides = [.. published.Sides.Select(s => new MotionSide(s.PlayerId, s.Own, 0, s.DeckCount + s.HandCount + s.FaceDown + s.Spots.Count(p => p != null), 0) { Spots = [.. s.Spots.Select(_ => (MotionPokemon?)null)] })],
        };
        var start = board;
        int last = -1, at = 0;
        foreach (var step in plan.Steps)
        {
            foreach (var problem in Step(board, step)) yield return problem;
            if (step.Events.Length > 0 && step.Events.Min() < last || step.Start < at || step.Time < 0) yield return (OutOfOrder, step.Kind + " at " + step.Start);
            last = Math.Max(last, step.Events.DefaultIfEmpty(-1).Max()); at = step.Start;
            board = step.After;
        }
        // Also what the end does not show: the hit before a Knock Out, a coin.
        var shown = plan.Steps.SelectMany(s => s.Events).ToHashSet();
        foreach (var e in after.Events.Table) if (!shown.Contains(e.EventSequence) && !NothingToShow(e, after.Events.Table, start)) yield return (NoStep + ": " + e.Kind, $"{e.CardId}, {e.Count} cards, {e.Amount} damage");
        foreach (string difference in MotionBoard.Differences(board, published).Concat(MotionBoard.Differences(plan.End, published))) yield return (OtherEnd, difference);
        if (plan.Length > styles.LongestOf(plan.Steps.Select(s => s.Kind))) yield return (TooLong, plan.Length + " ms");
    }

    private static bool NothingToShow(TableEventPresentation e, ImmutableArray<TableEventPresentation> all, MotionBoard start) => e.Kind switch
    {
        TableEventKind.TurnEnded or TableEventKind.MatchEnded => true,
        TableEventKind.ToolPlayed or TableEventKind.StadiumReplaced => true, // the event beside it has the step
        TableEventKind.Looked or TableEventKind.HandIntoDeck or TableEventKind.CardsIntoDeck or TableEventKind.EnergyDiscarded or TableEventKind.EnergyMoved => e.Count == 0,
        // It counts the Pokémon it put on the Bench, which have steps of their own.
        TableEventKind.Found => e.Count <= all.Count(x => x.Kind == TableEventKind.PokemonPlayed && x.ByEffect && x.EventSequence < e.EventSequence),
        TableEventKind.CardsDiscarded => e.Count <= all.Count(x => x.Kind == TableEventKind.PokemonDiscarded && x.EventSequence < e.EventSequence), // counted again too
        TableEventKind.Hit or TableEventKind.Healed => e.Amount == 0,
        // A Knock Out that gives no points (Dusknoir's Fade into Darkness): the event says the score, and it is the one that was already there.
        TableEventKind.Point => e.Count == (all.LastOrDefault(x => x.Kind == TableEventKind.Point && x.PlayerId == e.PlayerId && x.EventSequence < e.EventSequence)?.Count
            ?? start.Sides.First(s => s.PlayerId == e.PlayerId).Points),
        _ => false,
    };

    /// <summary>Everything that is not the same after a step has to be in its moves or among its cards.</summary>
    private static IEnumerable<(string Rule, string Detail)> Step(MotionBoard before, MotionStep step)
    {
        Dictionary<string, MotionPlace> was = Places(before), now = Places(step.After);
        int Moved(MotionPlace place, Func<MotionMove, bool> what) => step.Moves.Where(m => m.To == place && what(m)).Sum(m => m.Count) - step.Moves.Where(m => m.From == place && what(m)).Sum(m => m.Count);
        static bool IsCard(MotionMove m) => m.Energy == null && m.To.Kind != MotionPlaceKind.Score;
        foreach (string id in was.Keys.Union(now.Keys))
        {
            MotionPlace? from = was.TryGetValue(id, out var x) ? x : null, to = now.TryGetValue(id, out var y) ? y : null;
            if (from == to) continue;
            // By name, or as one of the cards a Pokémon is made of.
            if (!step.Moves.Any(m => IsCard(m) && (from == null || m.From == from) && (to == null || m.To == to) && (m.Card?.Id == id || from == null && m.Count > 1 && m.From.Kind == MotionPlaceKind.Spot)))
                yield return (NoMove, $"{step.Kind}: {id} from {from} to {to}");
        }
        foreach (var (a, b) in before.Sides.Zip(step.After.Sides))
        {
            foreach (var (kind, change) in new[] { (MotionPlaceKind.Deck, b.DeckCount - a.DeckCount), (MotionPlaceKind.Hand, b.HandCount - a.HandCount), (MotionPlaceKind.Discard, b.Discard.Length - a.Discard.Length) })
                if (Moved(new(kind, a.PlayerId), IsCard) is var moved && moved != change) yield return (NoCount, $"{step.Kind}: {a.PlayerId} {kind} {change}, moves say {moved}");
            if (b.Points != a.Points && Moved(new(MotionPlaceKind.Score, a.PlayerId), _ => true) != b.Points - a.Points) yield return (NoCount, step.Kind + ": points");
            for (int spot = 0; spot < b.Spots.Length; spot++)
            {
                if (b.Spots[spot] is not { } p) continue;
                var old = a.Spots.Concat(before.Sides.Where(s => s != a).SelectMany(s => s.Spots)).FirstOrDefault(o => o?.Id == p.Id);
                if (old == null) { if (p.Energy.Length + p.Tools.Length + p.Damage > 0) yield return (NoCard, $"{step.Kind}: {p.Id} arrives with something on it"); continue; }
                bool named = step.Cards.Contains(p.Id);
                if (!named && (old.Damage != p.Damage || !old.Statuses.SequenceEqual(p.Statuses) || old.DefinitionKey != p.DefinitionKey)) yield return (NoCard, $"{step.Kind}: {p.Id}");
                if (named && step.Kind is not (MotionKind.Evolve or MotionKind.Devolve) && old.DefinitionKey != p.DefinitionKey) yield return (NoCard, $"{step.Kind}: {p.Id} is another card");
                if (!old.Energy.SequenceEqual(p.Energy) && !step.Moves.Any(m => m.Energy != null) && !(step.Kind == MotionKind.Energy && old.Energy.Length == p.Energy.Length)) yield return (NoCard, $"{step.Kind}: Energy of {p.Id}");
                if (!old.Tools.SequenceEqual(p.Tools) && !step.Moves.Any(m => m.Card != null && (m.From.Kind == MotionPlaceKind.Spot || m.To.Kind == MotionPlaceKind.Spot))) yield return (NoCard, $"{step.Kind}: Tools of {p.Id}");
            }
        }
    }

    private static Dictionary<string, MotionPlace> Places(MotionBoard board)
    {
        var places = new Dictionary<string, MotionPlace>(StringComparer.Ordinal);
        foreach (var side in board.Sides)
        {
            foreach (var c in side.Hand) places[c.Id] = new(MotionPlaceKind.Hand, side.PlayerId);
            foreach (var c in side.Discard) places[c.Id] = new(MotionPlaceKind.Discard, side.PlayerId);
            for (int i = 0; i < side.Spots.Length; i++) if (side.Spots[i] is { } p) places[p.Id] = new(MotionPlaceKind.Spot, side.PlayerId, i);
        }
        if (board.Stadium is { } stadium) places[stadium.Card.Id] = new(MotionPlaceKind.Stadium, stadium.PlayerId);
        if (board.Resolving is { } trainer) places[trainer.Card.Id] = new(MotionPlaceKind.Middle, trainer.PlayerId);
        return places;
    }
}
