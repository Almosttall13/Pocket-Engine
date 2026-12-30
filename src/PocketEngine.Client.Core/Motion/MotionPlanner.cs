using System.Collections.Immutable;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>
/// Writes the <see cref="MotionPlan"/> from the board on screen to the one just published (Milestone 7 A1). It replays the publication's events on the old board,
/// one step for each thing the player should see, and looks at the new board for what an event leaves out: which copy left the hand, which slot, which Energy paid
/// for a retreat. Whatever is still different at the end was not told by any event; it is reported, and the plan ends on the published board all the same.
/// It reads only what the viewer was sent, and keeps nothing from one publication to the next.
/// </summary>
public static class MotionPlanner
{
    /// <summary>What changes on a board without a motion of its own, and why. A change that is neither here nor in a step is <see cref="MotionPlan.Unexplained"/>.</summary>
    public static ImmutableSortedDictionary<string, string> Quiet { get; } = new Dictionary<string, string>
    {
        [MaxHp] = "Follows from an Ability or effect elsewhere on the table. The number on the card changes; nothing moves.",
    }.ToImmutableSortedDictionary(StringComparer.Ordinal);
    private const string MaxHp = "maximum HP";

    /// <param name="before">The board on screen; null when there is none.</param>
    public static MotionPlan Plan(BattlefieldPresentation? before, BattlefieldPresentation after, MotionStyles styles)
    {
        var end = MotionBoard.Of(after);
        MotionPlan Jump(string why) => new(MotionOutcome.Jump, end) { Why = why };
        if (after.IsReadOnly || after.IsStale || after.DisplayFailure != null) return Jump("the board is not live");
        MotionBoard start;
        if (before == null || before.SessionId != after.SessionId)
        {
            // A match that has just been dealt starts from full decks; one that is taken up in the middle has nothing to show.
            if (after.Turn.Status != MatchStatusView.Setup || !after.Events.Table.Any(e => e.Kind == TableEventKind.Dealt)) return Jump("a match that was not dealt here");
            start = Undealt(end);
        }
        else
        {
            if (before.Scope != after.Scope) return Jump("another view");
            start = MotionBoard.Of(before);
            if (before.EventCursor == after.EventCursor) return MotionBoard.Differences(start, end).IsEmpty ? new(MotionOutcome.Nothing, end) : Jump("the board changed without an event");
            if (after.Events.TableFrom != before.EventCursor) return Jump("a publication was not shown");
        }
        if (after.Events.Table.Any(e => e.Kind == TableEventKind.Unknown)) return Jump("an event the plan does not know");
        return new Script(start, end, after.Events.Table, styles,
            after.Events.Table.Any(e => e.Kind == TableEventKind.Revealed) || after.Turn.ActivePlayerId == after.ViewerId && !after.Turn.FirstTurnLimits.IsEmpty).Write();
    }

    /// <summary>
    /// The table before the cards of a match that has just been dealt are: what a table that has shown nothing of it yet draws first, so that the deal can be seen.
    /// Null for any other publication.
    /// </summary>
    public static BattlefieldPresentation? BeforeDeal(BattlefieldPresentation dealt)
    {
        if (dealt.IsReadOnly || dealt.IsStale || dealt.DisplayFailure != null || dealt.Turn.Status != MatchStatusView.Setup || !dealt.Events.Table.Any(e => e.Kind == TableEventKind.Dealt)) return null;
        var undealt = Undealt(MotionBoard.Of(dealt));
        PlayerBoardPresentation Board(PlayerBoardPresentation player) => player with
        {
            HandCount = 0, DeckCount = undealt.Side(player.PlayerId)!.DeckCount, SetupReady = false, HiddenOpeningCount = 0, Points = 0, Discard = [],
            Active = player.Active with { Pokemon = null }, Bench = [.. player.Bench.Select(s => s with { Pokemon = null })],
        };
        return dealt with
        {
            // A publication of its own, which the session never made and so never takes input for.
            Revision = dealt.Revision - 1, EventCursor = dealt.Events.TableFrom, Decision = null, Stadium = null, Hand = new([]),
            Player = Board(dealt.Player), Opponent = Board(dealt.Opponent), Events = dealt.Events with { Moments = [], Table = [], Reveals = [], Resolving = null },
        };
    }

    private static MotionBoard Undealt(MotionBoard board) => board with
    {
        Stadium = null, Resolving = null,
        Sides = [.. board.Sides.Select(s => s with
        {
            DeckCount = s.DeckCount + s.HandCount + s.FaceDown + s.Spots.Count(p => p != null), HandCount = 0, Hand = [], Discard = [], FaceDown = 0, Points = 0,
            Spots = [.. s.Spots.Select(_ => (MotionPokemon?)null)],
        })],
    };

    private sealed class Script(MotionBoard start, MotionBoard goal, ImmutableArray<TableEventPresentation> events, MotionStyles styles, bool opens)
    {
        private readonly List<MotionStep> _steps = [];
        private MotionBoard _now = start;
        private int _at;
        /// <summary>The start of the match, or a first turn, whose own banner says whose turn it is: there is no other beside it.</summary>
        private readonly bool _opens = opens;
        // What the events since the last search or discard already did, which that event counts again.
        private int _benched, _leftBoard;
        private string? _playedTool;
        private MotionPlace? _lastKnockout;

        private IEnumerable<TableEventPresentation> Later => events.Skip(_at + 1);

        public MotionPlan Write()
        {
            for (_at = 0; _at < events.Length; _at++)
            {
                var e = events[_at];
                // A Trainer's effect is over before the turn goes on. No event says that the card is discarded.
                if (e.Kind is TableEventKind.TurnEnded or TableEventKind.MatchEnded or TableEventKind.Attack or TableEventKind.TrainerPlayed or TableEventKind.StadiumPlayed or TableEventKind.ToolPlayed) PutTrainerAway();
                Read(e);
            }
            PutTrainerAway();
            var (unexplained, quiet) = Settle();
            if (_steps.Count == 0) return new(MotionOutcome.Nothing, goal) { Unexplained = unexplained, Quiet = quiet };
            return new(MotionOutcome.Play, goal) { Steps = Timed(), Unexplained = unexplained, Quiet = quiet };
        }

        // ------------------------------------------------------------------ steps

        private void Step(MotionKind kind, string? player, MotionBoard after, IEnumerable<MotionMove>? moves = null, params string?[] cards) => Step(kind, player, after, moves, 0, cards);
        /// <param name="count">How many things it shows one after another when they are not in its moves: coins.</param>
        private void Step(MotionKind kind, string? player, MotionBoard after, IEnumerable<MotionMove>? moves, int count, string?[] cards)
        {
            _now = after;
            int[] numbers = _at < events.Length ? [events[_at].EventSequence] : [];
            ImmutableArray<MotionMove> moved = [.. moves ?? []];
            ImmutableArray<string> touched = [.. cards.OfType<string>()];
            // Several of one thing in a row are one step: two cards drawn, damage to the whole Bench. A second hit on the same Pokémon is another.
            bool joins = kind is MotionKind.Draw or MotionKind.Energy or MotionKind.Discard or MotionKind.Return or MotionKind.Hit or MotionKind.Heal or MotionKind.Status or MotionKind.Cure or MotionKind.Shuffle;
            if (joins && _steps.Count > 0 && _steps[^1] is { } last && last.Kind == kind && last.Player == player && (kind != MotionKind.Hit || !touched.Any(last.Cards.Contains)))
            {
                ImmutableArray<MotionMove> all = [.. last.Moves, .. moved];
                _steps[^1] = last with { After = after, Time = TimeOf(kind, player, all), Moves = all, Cards = [.. last.Cards.Union(touched)], Events = [.. last.Events.Union(numbers)] };
                return;
            }
            _steps.Add(new(kind, player, 0, TimeOf(kind, player, moved, count), after) { Look = styles[kind].Look, Moves = moved, Cards = touched, Events = [.. numbers] });
        }

        private int TimeOf(MotionKind kind, string? player, ImmutableArray<MotionMove> moves, int things = 0)
        {
            // A Trainer leaves the middle at the end of its own step, not in one more.
            int count = kind is MotionKind.Discard or MotionKind.Return ? moves.Count(m => m.From.Kind != MotionPlaceKind.Middle)
                : kind == MotionKind.Point ? moves.Sum(m => m.Count) : Math.Max(things, moves.Length); // points that come together are counted one after another
            if (count == 0 && moves.Length > 0) return 0;
            return styles[kind].Of(opponent: player != null && !Now(player).Own).For(count);
        }

        private ImmutableArray<MotionStep> Timed()
        {
            for (int i = 0; i < _steps.Count; i++) if (RestOf(i) is int rest and > 0) _steps[i] = _steps[i] with { Time = _steps[i].Time + rest, Rest = rest };
            var timed = new List<MotionStep>();
            double at = 0, end = 0;
            // What is held back to a slower speed than the rest takes that time on top: it does not make the others, or itself, play faster.
            foreach (var step in _steps) { double time = step.Time / HeldOf(step); end = Math.Max(end, at + time); at += time * styles.Before(step.Kind); }
            int longest = styles.LongestOf(_steps.Select(s => s.Kind));
            double pace = end > longest ? (double)longest / end : 1;
            at = 0;
            foreach (var step in _steps)
            {
                timed.Add(step with { Start = (int)(at * pace), Time = (int)(step.Time * pace), Rest = (int)(step.Rest * pace) });
                at += step.Time * styles.Before(step.Kind);
            }
            return [.. timed];
        }

        private double HeldOf(MotionStep step) => step.Player != null && !Now(step.Player).Own && styles[step.Kind].Opponent != null ? 1 : styles[step.Kind].Held;

        /// <summary>How much longer a step has to stay so that what it says on a card can be read before a later step says something else there.</summary>
        private int RestOf(int index)
        {
            int left = styles[_steps[index].Kind].Rest;
            for (int i = index + 1; i < _steps.Count && left > 0; left -= _steps[i++].Time)
                if (_steps[i].Kind is MotionKind.Coins or MotionKind.Hit or MotionKind.Heal or MotionKind.Knockout && _steps[i].Cards.Any(_steps[index].Cards.Contains)) return left;
            return 0;
        }

        private MotionBoard With(MotionSide side) => _now with { Sides = [.. _now.Sides.Select(s => s.PlayerId == side.PlayerId ? side : s)] };
        private static MotionSide Put(MotionSide side, int spot, MotionPokemon? pokemon) => side with { Spots = side.Spots.SetItem(spot, pokemon) };
        private MotionSide Now(string? player) => _now.Side(player)!;
        private MotionSide Goal(string? player) => goal.Side(player)!;
        private static MotionPlace At(MotionPlaceKind kind, string? player, int spot = 0) => new(kind, player, spot);

        private (MotionSide Side, int Spot, MotionPokemon Pokemon)? Find(string? id, MotionBoard? board = null)
        {
            foreach (var side in (board ?? _now).Sides) if (side.SpotOf(id) is int spot and >= 0) return (side, spot, side.Spots[spot]!);
            return null;
        }
        private MotionPokemon? InGoal(string? id) => Find(id, goal)?.Pokemon;

        /// <summary>The card with this id, with what it is when either board shows it.</summary>
        private MotionCard Card(string id, string? key = null) => new(id, key ?? new[] { goal, _now }.SelectMany(b => b.Sides.SelectMany(s => s.Hand.Concat(s.Discard))
            .Concat(b.Sides.SelectMany(s => s.Spots).OfType<MotionPokemon>().Select(p => new MotionCard(p.Id, p.DefinitionKey)))
            .Concat(new[] { b.Stadium?.Card, b.Resolving?.Card }.OfType<MotionCard>())).FirstOrDefault(c => c.Id == id && c.DefinitionKey != null)?.DefinitionKey);

        private static bool Has(ImmutableArray<MotionCard> cards, string? id) => cards.Any(c => c.Id == id);
        private static MotionSide LeavesHand(MotionSide side, string? id, int count = 1) => side.Own && !Has(side.Hand, id) ? side
            : side with { HandCount = Math.Max(0, side.HandCount - count), Hand = side.Hand.RemoveAll(c => c.Id == id) };
        private static MotionSide EntersHand(MotionSide side, params MotionCard[] cards) => side with { HandCount = side.HandCount + cards.Length, Hand = side.Own ? side.Hand.AddRange(cards) : [] };
        private static MotionSide EntersDiscard(MotionSide side, IEnumerable<MotionCard> cards) => side with { Discard = side.Discard.AddRange(cards) };
        private static MotionSide LeavesDeck(MotionSide side, int count = 1) => side with { DeckCount = Math.Max(0, side.DeckCount - count) };

        /// <summary>The cards that later events name: they are not this one's.</summary>
        private HashSet<string> NamedLater() => [.. Later.SelectMany(e => e.CardIds.Append(e.CardId ?? "").Append(e.OtherCardId ?? "")), _now.Resolving?.Card.Id ?? ""];
        /// <summary>The cards that are in the discard pile at the end and not yet, in the order they came.</summary>
        private List<MotionCard> StillToDiscard(string player, HashSet<string>? not = null) => [.. Goal(player).Discard.Where(c => !Has(Now(player).Discard, c.Id) && not?.Contains(c.Id) != true)];
        /// <summary>The cards that are in the discard pile now and not at the end, and that no later event takes out.</summary>
        private List<MotionCard> StillToRecover(string player) { var later = NamedLater(); return [.. Now(player).Discard.Where(c => !Has(Goal(player).Discard, c.Id) && !later.Contains(c.Id))]; }

        /// <summary>Whether a hidden card came out of the opponent's hand rather than the deck: the hand still has more cards than the end and the later events account for.</summary>
        private bool FromHiddenHand(string player)
        {
            int hand = Now(player).HandCount, deck = Now(player).DeckCount;
            // A search counts the cards it put on the Bench again.
            int benched = _benched + (events[_at] is { Kind: TableEventKind.PokemonPlayed, ByEffect: true } ? 1 : 0);
            foreach (var e in Later.Where(e => e.PlayerId == player))
                switch (e.Kind)
                {
                    case TableEventKind.Drawn: hand++; deck--; break;
                    case TableEventKind.Looked: hand += e.Count; deck -= e.Count; break;
                    case TableEventKind.Found: hand += e.Count - benched; deck -= e.Count - benched; benched = 0; break;
                    case TableEventKind.PokemonPlayed when e.ByEffect: benched++; break;
                    case TableEventKind.Created or TableEventKind.Taken or TableEventKind.TrainerReturned: hand++; break;
                    case TableEventKind.DrawnToDiscard: deck--; break;
                    case TableEventKind.HandIntoDeck or TableEventKind.CardsIntoDeck: hand -= e.Count; deck += e.Count; break;
                    case TableEventKind.TrainerPlayed or TableEventKind.StadiumPlayed or TableEventKind.ToolAttached: hand--; break;
                    case TableEventKind.PokemonPlayed or TableEventKind.Evolved when !e.ByEffect: hand--; break;
                    case TableEventKind.KnockedOut or TableEventKind.PokemonReturned when e.To == TablePile.Hand: hand += e.CardIds.Length; break;
                    case TableEventKind.PokemonReturned: deck += e.CardIds.Length; break;
                    case TableEventKind.Devolved: hand++; break;
                    case TableEventKind.ToolsReturned: hand += e.Count; break;
                }
            return hand > Goal(player).HandCount && deck <= Goal(player).DeckCount;
        }

        /// <summary>What an event does to a Pokémon without saying so: its maximum HP follows its form, Tools and the Stadium, and a move to the Bench ends conditions.</summary>
        private MotionPokemon Follow(MotionPokemon pokemon, bool conditions = false)
        {
            if (InGoal(pokemon.Id) is not { } end) return pokemon;
            if (end.DefinitionKey == pokemon.DefinitionKey && end.Tools.SequenceEqual(pokemon.Tools)) pokemon = pokemon with { MaxHp = end.MaxHp };
            if (conditions && !Later.Any(e => e.CardId == pokemon.Id && e.Kind is TableEventKind.StatusApplied or TableEventKind.StatusRemoved)) pokemon = pokemon with { Statuses = end.Statuses };
            return pokemon;
        }
        private MotionBoard FollowAll(MotionBoard board) => board with { Sides = [.. board.Sides.Select(s => s with { Spots = [.. s.Spots.Select(p => p == null ? null : Follow(p))] })] };

        /// <summary>A Pokémon's picture changes where it is.</summary>
        private void Change(MotionKind kind, TableEventPresentation e, string? id, Func<MotionPokemon, MotionPokemon> change)
        {
            if (Find(id) is not { } found) return;
            Step(kind, e.PlayerId, With(Put(found.Side, found.Spot, change(found.Pokemon))), null, id);
        }

        // ------------------------------------------------------------------ events

        private void Read(TableEventPresentation e)
        {
            string player = e.PlayerId ?? "";
            switch (e.Kind)
            {
                case TableEventKind.Dealt: Deal(); break;
                case TableEventKind.Placed: Place(e, player); break;
                case TableEventKind.Revealed: Reveal(); break;
                case TableEventKind.TurnStarted: Step(MotionKind.Turn, player, _now); if (_opens) _steps[^1] = _steps[^1] with { Time = 0 }; break;
                case TableEventKind.TurnEnded or TableEventKind.MatchEnded: break;
                case TableEventKind.Point:
                    int gained = e.Count - Now(player).Points;
                    if (gained != 0) Step(MotionKind.Point, player, With(Now(player) with { Points = e.Count }), [new(_lastKnockout ?? At(MotionPlaceKind.Middle, player), At(MotionPlaceKind.Score, player), null, gained)]);
                    break;
                case TableEventKind.Shuffled: Step(MotionKind.Shuffle, player, _now); break;
                case TableEventKind.Drawn:
                    var drawn = e.CardId is { } drawnId && Now(player).Own ? Card(drawnId) : null;
                    Step(MotionKind.Draw, player, With(EntersHand(LeavesDeck(Now(player)), drawn ?? Hidden)), [new(At(MotionPlaceKind.Deck, player), At(MotionPlaceKind.Hand, player), drawn)]);
                    break;
                case TableEventKind.DrawnToDiscard:
                    var over = Card(e.CardId!, e.DefinitionKey);
                    Step(MotionKind.Discard, player, With(EntersDiscard(LeavesDeck(Now(player)), [over])), [new(At(MotionPlaceKind.Deck, player), At(MotionPlaceKind.Discard, player), over)]);
                    break;
                case TableEventKind.Created:
                    var made = Now(player).Own && e.CardId is { } madeId ? Card(madeId, e.DefinitionKey) : null;
                    Step(MotionKind.Draw, player, With(EntersHand(Now(player), made ?? Hidden)), [new(At(MotionPlaceKind.Outside, player), At(MotionPlaceKind.Hand, player), made)]);
                    break;
                case TableEventKind.Taken: Take(e, player); break;
                case TableEventKind.Found: Fetch(e, player, e.Count - _benched); _benched = 0; break;
                case TableEventKind.Looked: Fetch(e, player, e.Count); break;
                case TableEventKind.HandIntoDeck: HandIntoDeck(e, player); break;
                case TableEventKind.CardsIntoDeck: CardsIntoDeck(e, player); break;
                case TableEventKind.CardsDiscarded: DiscardCards(e); break;
                case TableEventKind.TrainerPlayed:
                    var trainer = Card(e.CardId ?? "", e.DefinitionKey);
                    Step(MotionKind.Trainer, player, With(LeavesHand(Now(player), trainer.Id)) with { Resolving = new(trainer, player) }, [new(At(MotionPlaceKind.Hand, player), At(MotionPlaceKind.Middle, player), trainer)]);
                    break;
                case TableEventKind.ToolPlayed: _playedTool = e.CardId; break; // it leaves the hand when it lands on a Pokémon
                case TableEventKind.StadiumPlayed: PlayStadium(e, player); break;
                case TableEventKind.StadiumReplaced: break; // went with the Stadium that replaced it
                case TableEventKind.TrainerReturned:
                    var back = Card(e.CardId!, e.DefinitionKey);
                    Step(MotionKind.Return, player, With(EntersHand(Now(player), back)) with { Resolving = null }, [new(At(MotionPlaceKind.Middle, player), At(MotionPlaceKind.Hand, player), back)]);
                    break;
                case TableEventKind.ToolAttached: AttachTool(e, player); break;
                case TableEventKind.ToolsReturned: ReturnTools(e, player); break;
                case TableEventKind.PokemonPlayed: Play(e, player); break;
                case TableEventKind.Evolved: Evolve(e, player); break;
                case TableEventKind.Devolved: Devolve(e, player); break;
                case TableEventKind.Retreated or TableEventKind.Switched: Switch(e, player); break;
                case TableEventKind.Promoted: Promote(e, player); break;
                case TableEventKind.KnockedOut or TableEventKind.PokemonDiscarded or TableEventKind.PokemonReturned: Leave(e); break;
                case TableEventKind.EnergyAttached:
                    if (Find(e.CardId) is { } host && e.Energy is { } type)
                        Step(MotionKind.Energy, player, With(Put(host.Side, host.Spot, Gains(host.Pokemon, type))),
                            [new(At(e.From == TablePile.EnergyDiscard ? MotionPlaceKind.EnergyDiscard : MotionPlaceKind.EnergyZone, player), At(MotionPlaceKind.Spot, host.Side.PlayerId, host.Spot), Energy: type)], e.CardId);
                    break;
                case TableEventKind.EnergyDiscarded: DiscardEnergy(e); break;
                case TableEventKind.EnergyMoved: MoveEnergy(e); break;
                case TableEventKind.EnergyChanged:
                    if (e is { Energy: { } to, EnergyBefore: { } from }) Change(MotionKind.Energy, e, e.CardId, p => Gains(Loses(p, from), to));
                    break;
                case TableEventKind.Attack: Step(MotionKind.Attack, player, _now, null, e.CardId); break;
                case TableEventKind.Hit: Change(MotionKind.Hit, e, e.CardId, p => p with { Damage = p.Damage + e.Amount }); break;
                case TableEventKind.KnockoutAvoided: Survive(e); break;
                case TableEventKind.Healed: Change(MotionKind.Heal, e, e.CardId, p => p with { Damage = Math.Max(0, p.Damage - e.Amount) }); break;
                case TableEventKind.DamageMoved:
                    Change(MotionKind.Heal, e, e.OtherCardId, p => p with { Damage = Math.Max(0, p.Damage - e.Amount) });
                    Change(MotionKind.Hit, e, e.CardId, p => p with { Damage = p.Damage + e.Amount });
                    break;
                case TableEventKind.Coins: Step(MotionKind.Coins, player, _now, null, e.Count, [e.CardId]); break;
                case TableEventKind.Ability: Step(MotionKind.Ability, player, _now, null, e.CardId); break;
                case TableEventKind.StatusApplied: Change(MotionKind.Status, e, e.CardId, p => Follow(p with { Statuses = Applied(p.Statuses, e.Statuses) }, conditions: true)); break;
                case TableEventKind.StatusRemoved: Change(MotionKind.Cure, e, e.CardId, p => p with { Statuses = p.Statuses.RemoveRange(e.Statuses) }); break;
            }
        }

        private static readonly MotionCard Hidden = new("", null);

        private void Deal()
        {
            var moves = new List<MotionMove>();
            var sides = new List<MotionSide>();
            foreach (var side in _now.Sides)
            {
                var end = Goal(side.PlayerId);
                // Everything that is not in the deck once the match is dealt was dealt, also what the player has placed since.
                int dealt = side.DeckCount - end.DeckCount;
                MotionCard[] cards = side.Own ? [.. end.Hand, .. end.Spots.OfType<MotionPokemon>().Select(p => new MotionCard(p.Id, p.DefinitionKey))] : [.. Enumerable.Repeat(Hidden, dealt)];
                sides.Add(EntersHand(LeavesDeck(side, dealt), cards));
                if (side.Own) moves.AddRange(cards.Select(c => new MotionMove(At(MotionPlaceKind.Deck, side.PlayerId), At(MotionPlaceKind.Hand, side.PlayerId), c)));
                else if (dealt > 0) moves.Add(new(At(MotionPlaceKind.Deck, side.PlayerId), At(MotionPlaceKind.Hand, side.PlayerId), null, dealt));
            }
            Step(MotionKind.Shuffle, null, _now);
            Step(MotionKind.Deal, null, _now with { Sides = [.. sides] }, moves);
        }

        private void Place(TableEventPresentation e, string player)
        {
            var side = Now(player);
            if (e.CardId == null)
            {
                Step(MotionKind.Place, player, With(side with { HandCount = side.HandCount - e.Count, FaceDown = side.FaceDown + e.Count }),
                    [new(At(MotionPlaceKind.Hand, player), At(MotionPlaceKind.Spot, player), null, e.Count)]);
                return;
            }
            var moves = new List<MotionMove>();
            int spot = 0;
            foreach (string id in e.CardIds.Prepend(e.CardId))
            {
                var card = Card(id);
                bool there = side.Spots[spot]?.Id == id; // the player put it there, and the table has shown it since
                side = Put(LeavesHand(side, id), spot, Follow(new(id, card.DefinitionKey ?? "", null, 0, [], [], [], 0)));
                if (!there) moves.Add(new(At(MotionPlaceKind.Hand, player), At(MotionPlaceKind.Spot, player, spot), card));
                spot++;
            }
            if (moves.Count > 0) Step(MotionKind.Place, player, With(side), moves); else _now = With(side);
        }

        /// <summary>Both boards turn face up: each card of the opponent's where it lies.</summary>
        private void Reveal()
        {
            var board = _now; var moves = new List<MotionMove>();
            foreach (var side in _now.Sides.Where(s => s.FaceDown > 0))
            {
                var shown = side with { FaceDown = 0 };
                var end = Goal(side.PlayerId);
                for (int spot = 0; spot < end.Spots.Length; spot++)
                {
                    if (end.Spots[spot] is not { } p) continue;
                    // As they were placed: a Pokémon shows nothing yet that the first turn did to it.
                    shown = Put(shown, spot, p with { Damage = 0, Energy = [], Tools = [], Statuses = [] });
                    moves.Add(new(At(MotionPlaceKind.Spot, side.PlayerId, spot), At(MotionPlaceKind.Spot, side.PlayerId, spot), new(p.Id, p.DefinitionKey)));
                }
                board = board with { Sides = [.. board.Sides.Select(s => s.PlayerId == side.PlayerId ? shown : s)] };
            }
            Step(MotionKind.Reveal, null, board, moves);
        }

        private void Take(TableEventPresentation e, string player)
        {
            var card = Card(e.CardId!, e.DefinitionKey); string from = e.OtherPlayerId ?? player;
            var board = With(Now(from) with { Discard = Now(from).Discard.RemoveAll(c => c.Id == card.Id) });
            _now = board;
            Step(MotionKind.Return, player, With(EntersHand(Now(player), card)), [new(At(MotionPlaceKind.Discard, from), At(MotionPlaceKind.Hand, player), card)]);
        }

        /// <summary>Cards a search or a look put into the hand, out of the deck or the discard pile. The event does not say which pile; the discard pile is public.</summary>
        private void Fetch(TableEventPresentation e, string player, int count)
        {
            var side = Now(player);
            var recovered = StillToRecover(player);
            var moves = new List<MotionMove>();
            var known = side.Own ? e.CardIds.Where(id => !Has(side.Hand, id) && side.SpotOf(id) < 0 && (e.Kind == TableEventKind.Found || Has(Goal(player).Hand, id))).ToList() : [];
            for (int i = 0; i < count; i++)
            {
                var card = i < known.Count ? Card(known[i]) : null;
                // The opponent's search of a public pile: the cards that went are seen to go.
                if (!side.Own && e.Kind == TableEventKind.Found && recovered.Count > 0) { card = recovered[0]; recovered.RemoveAt(0); }
                bool discard = card != null && Has(side.Discard, card.Id);
                side = discard ? side with { Discard = side.Discard.RemoveAll(c => c.Id == card!.Id) } : LeavesDeck(side);
                side = EntersHand(side, card ?? Hidden);
                moves.Add(new(At(discard ? MotionPlaceKind.Discard : MotionPlaceKind.Deck, player), At(MotionPlaceKind.Hand, player), card));
            }
            if (moves.Count > 0) Step(MotionKind.Draw, player, With(side), moves);
        }

        private void HandIntoDeck(TableEventPresentation e, string player)
        {
            var side = Now(player);
            var after = side with { Hand = [], HandCount = side.HandCount - e.Count, DeckCount = side.DeckCount + e.Count };
            IEnumerable<MotionMove> moves = side.Own ? side.Hand.Select(c => new MotionMove(At(MotionPlaceKind.Hand, player), At(MotionPlaceKind.Deck, player), c))
                : e.Count > 0 ? [new(At(MotionPlaceKind.Hand, player), At(MotionPlaceKind.Deck, player), null, e.Count)] : [];
            if (e.Count > 0) Step(MotionKind.Return, player, With(after), moves);
        }

        private void CardsIntoDeck(TableEventPresentation e, string player)
        {
            var side = Now(player);
            var fromDiscard = e.CardIds.IsEmpty ? StillToRecover(player).Select(c => c.Id).ToList() : [];
            var moves = new List<MotionMove>();
            for (int i = 0; i < e.Count; i++)
            {
                string? id = i < e.CardIds.Length ? e.CardIds[i] : i < fromDiscard.Count ? fromDiscard[i] : null;
                string? key = i < e.DefinitionKeys.Length ? e.DefinitionKeys[i] : null;
                var card = id == null ? null : Card(id, key);
                bool discard = Has(side.Discard, id);
                MotionPlace from;
                if (discard) { from = At(MotionPlaceKind.Discard, player); side = side with { Discard = side.Discard.RemoveAll(c => c.Id == id) }; }
                // A Tool off a Pokémon (Hoopa): it was face up, so the event says which it is.
                else if (!Has(side.Hand, id) && ToolHost(side, key) is int spot and >= 0)
                {
                    from = At(MotionPlaceKind.Spot, player, spot);
                    side = Put(side, spot, Follow(side.Spots[spot]! with { Tools = side.Spots[spot]!.Tools.Remove(key!) }));
                }
                else { from = At(MotionPlaceKind.Hand, player); side = LeavesHand(side, id ?? ""); }
                side = side with { DeckCount = side.DeckCount + 1 };
                moves.Add(new(from, At(MotionPlaceKind.Deck, player), card));
            }
            if (moves.Count > 0) Step(MotionKind.Return, player, With(side), moves);
        }

        /// <summary>Cards that were discarded, from wherever they were: the event only counts them, and a discard pile is public.</summary>
        private void DiscardCards(TableEventPresentation e)
        {
            int left = e.Count - _leftBoard; _leftBoard = 0;
            var later = NamedLater();
            foreach (string player in e.PlayerId is { } one ? [one] : _now.Sides.Select(s => s.PlayerId).ToArray())
                foreach (var card in StillToDiscard(player, later))
                {
                    if (left-- <= 0) return;
                    var side = Now(player); var board = _now;
                    MotionPlace from;
                    if (board.Stadium?.Card.Id == card.Id) { from = At(MotionPlaceKind.Stadium, player); board = board with { Stadium = null }; }
                    else if (side.Own && Has(side.Hand, card.Id)) { from = At(MotionPlaceKind.Hand, player); side = LeavesHand(side, card.Id); }
                    else if (ToolHost(side, card.DefinitionKey) is int spot and >= 0) { from = At(MotionPlaceKind.Spot, player, spot); side = Put(side, spot, Follow(side.Spots[spot]! with { Tools = side.Spots[spot]!.Tools.Remove(card.DefinitionKey!) })); }
                    else if (!side.Own && FromHiddenHand(player)) { from = At(MotionPlaceKind.Hand, player); side = LeavesHand(side, card.Id); }
                    else { from = At(MotionPlaceKind.Deck, player); side = LeavesDeck(side); }
                    side = EntersDiscard(side, [card]);
                    board = board with { Sides = [.. board.Sides.Select(s => s.PlayerId == player ? side : s)] };
                    Step(MotionKind.Discard, player, from.Kind == MotionPlaceKind.Stadium ? FollowAll(board) : board, [new(from, At(MotionPlaceKind.Discard, player), card)]);
                }
        }

        /// <summary>The Pokémon that has this Tool now and not at the end, or -1.</summary>
        private int ToolHost(MotionSide side, string? key)
        {
            for (int i = 0; i < side.Spots.Length && key != null; i++)
                if (side.Spots[i] is { } p && p.Tools.Count(t => t == key) > (InGoal(p.Id)?.Tools.Count(t => t == key) ?? 0)) return i;
            return -1;
        }

        private void PlayStadium(TableEventPresentation e, string player)
        {
            var card = Card(e.CardId ?? "", e.DefinitionKey);
            var moves = new List<MotionMove>();
            var board = With(LeavesHand(Now(player), card.Id));
            if (board.Stadium is { } old)
            {
                moves.Add(new(At(MotionPlaceKind.Stadium, old.PlayerId), At(MotionPlaceKind.Discard, old.PlayerId), old.Card));
                board = board with { Sides = [.. board.Sides.Select(s => s.PlayerId == old.PlayerId ? EntersDiscard(s, [old.Card]) : s)] };
            }
            moves.Add(new(At(MotionPlaceKind.Hand, player), At(MotionPlaceKind.Stadium, player), card));
            Step(MotionKind.Stadium, player, FollowAll(board with { Stadium = new(card, player) }), moves);
        }

        /// <summary>The Trainer in the middle goes to the discard pile once its effect is over, unless it still waits for an answer.</summary>
        private void PutTrainerAway()
        {
            if (_now.Resolving is not { } trainer || goal.Resolving?.Card.Id == trainer.Card.Id || !Has(Goal(trainer.PlayerId).Discard, trainer.Card.Id)) return;
            Step(MotionKind.Discard, trainer.PlayerId, With(EntersDiscard(Now(trainer.PlayerId), [trainer.Card])) with { Resolving = null },
                [new(At(MotionPlaceKind.Middle, trainer.PlayerId), At(MotionPlaceKind.Discard, trainer.PlayerId), trainer.Card)]);
        }

        private void AttachTool(TableEventPresentation e, string player)
        {
            if (Find(e.CardId) is not { } host || e.OtherDefinitionKey is not { } key) return;
            // Which copy: the one just played, or, when the player was asked for a Pokémon in between, the one that is gone from the hand.
            string? id = _playedTool ?? Now(player).Hand.FirstOrDefault(c => c.DefinitionKey == key && !Has(Goal(player).Hand, c.Id))?.Id;
            _playedTool = null;
            _now = With(LeavesHand(Now(player), id ?? ""));
            var side = Now(host.Side.PlayerId);
            Step(MotionKind.Tool, player, With(Put(side, host.Spot, Follow(host.Pokemon with { Tools = [.. host.Pokemon.Tools.Add(key).Order(StringComparer.Ordinal)] }))),
                [new(At(MotionPlaceKind.Hand, player), At(MotionPlaceKind.Spot, player, host.Spot), new(id ?? "", key))], e.CardId);
        }

        private void ReturnTools(TableEventPresentation e, string player)
        {
            var moves = new List<MotionMove>();
            var side = Now(player);
            foreach (string id in e.CardIds)
            {
                string? known = side.Own ? Card(id).DefinitionKey : null;
                int spot = -1; string? key = null;
                for (int i = 0; i < side.Spots.Length && spot < 0; i++)
                    foreach (string tool in side.Spots[i]?.Tools ?? [])
                        if ((known == null || tool == known) && ToolHost(side, tool) == i) { spot = i; key = tool; break; }
                if (spot < 0) continue;
                var card = new MotionCard(id, key);
                side = EntersHand(Put(side, spot, Follow(side.Spots[spot]! with { Tools = side.Spots[spot]!.Tools.Remove(key!) })), card);
                moves.Add(new(At(MotionPlaceKind.Spot, player, spot), At(MotionPlaceKind.Hand, player), card));
            }
            if (moves.Count > 0) Step(MotionKind.Return, player, With(side), moves);
        }

        private void Play(TableEventPresentation e, string player)
        {
            var side = Now(player); var card = Card(e.CardId!, e.DefinitionKey);
            var from = MotionPlaceKind.Hand;
            if (Has(side.Discard, card.Id)) { from = MotionPlaceKind.Discard; side = side with { Discard = side.Discard.RemoveAll(c => c.Id == card.Id) }; }
            else if (e.ByEffect && !Has(side.Hand, card.Id) && (side.Own || !FromHiddenHand(player))) { from = MotionPlaceKind.Deck; side = LeavesDeck(side); }
            else side = LeavesHand(side, card.Id);
            if (e.ByEffect) _benched++;
            // The slot is on the new board, unless the Pokémon has moved on since: then the one it changed places with is in it.
            var end = Goal(player); int spot = end.SpotOf(card.Id);
            if (spot < 0 || side.Spots[spot] != null) spot = side.Spots[0] is { } active && end.SpotOf(active.Id) is int other and > 0 && side.Spots[other] == null ? other : FirstFree(side);
            if (spot < 0) return;
            side = Put(side, spot, Follow(new(card.Id, card.DefinitionKey ?? "", null, 0, [], [], [], 0)));
            Step(MotionKind.Play, player, With(side), [new(At(from, player), At(MotionPlaceKind.Spot, player, spot), card)], card.Id);
        }
        private static int FirstFree(MotionSide side) { for (int i = 1; i < side.Spots.Length; i++) if (side.Spots[i] == null) return i; return -1; }

        private void Evolve(TableEventPresentation e, string player)
        {
            if (Find(e.CardId) is not { } found || e.DefinitionKey is not { } key) return;
            var side = found.Side;
            // Which copy left the hand is only on the boards.
            var card = side.Hand.FirstOrDefault(c => c.DefinitionKey == key && !Has(Goal(player).Hand, c.Id));
            // An effect takes the card from the deck and then shuffles it, or from the hand (Rare Candy).
            bool deck = e.ByEffect && Later.FirstOrDefault() is { Kind: TableEventKind.Shuffled } shuffled && shuffled.PlayerId == player;
            side = deck ? LeavesDeck(side) : LeavesHand(side, card?.Id ?? "");
            side = Put(side, found.Spot, Follow(found.Pokemon with { DefinitionKey = key, Under = found.Pokemon.Under + 1 }, conditions: true));
            Step(MotionKind.Evolve, player, With(side), [new(At(deck ? MotionPlaceKind.Deck : MotionPlaceKind.Hand, player), At(MotionPlaceKind.Spot, player, found.Spot), deck || card == null ? new("", key) : card)], e.CardId);
        }

        private void Devolve(TableEventPresentation e, string player)
        {
            if (Find(e.CardId) is not { } found || e.DefinitionKey is not { } key || e.OtherCardId is not { } removed) return;
            var card = Card(removed, e.OtherDefinitionKey);
            var side = Put(EntersHand(found.Side, card), found.Spot, Follow(found.Pokemon with { DefinitionKey = key, Under = Math.Max(0, found.Pokemon.Under - 1) }));
            Step(MotionKind.Devolve, player, With(side), [new(At(MotionPlaceKind.Spot, player, found.Spot), At(MotionPlaceKind.Hand, player), card)], e.CardId);
        }

        private void Switch(TableEventPresentation e, string player)
        {
            var side = Now(player); int spot = side.SpotOf(e.CardId);
            if (spot <= 0 || side.Spots[0] is not { } outgoing) return;
            var incoming = side.Spots[spot]!;
            var moves = new List<MotionMove>();
            if (e.Kind == TableEventKind.Retreated && InGoal(outgoing.Id) is { } paid)
                foreach (var type in outgoing.Energy.Distinct())
                    // What it paid is gone at the end. No event says so, and nothing else in a retreat takes Energy.
                    for (int gone = outgoing.Energy.Count(t => t == type) - paid.Energy.Count(t => t == type); gone > 0; gone--)
                    { outgoing = Loses(outgoing, type); moves.Add(new(At(MotionPlaceKind.Spot, player), At(MotionPlaceKind.EnergyDiscard, player), Energy: type)); }
            moves.Add(new(At(MotionPlaceKind.Spot, player, spot), At(MotionPlaceKind.Spot, player), new(incoming.Id, incoming.DefinitionKey)));
            moves.Add(new(At(MotionPlaceKind.Spot, player), At(MotionPlaceKind.Spot, player, spot), new(outgoing.Id, outgoing.DefinitionKey)));
            Step(MotionKind.Switch, player, With(Put(Put(side, spot, Follow(outgoing, conditions: true)), 0, Follow(incoming))), moves, incoming.Id, outgoing.Id);
        }

        private void Promote(TableEventPresentation e, string player)
        {
            var side = Now(player); int spot = side.SpotOf(e.CardId);
            if (spot <= 0) return;
            var incoming = side.Spots[spot]!;
            Step(MotionKind.Promote, player, With(Put(Put(side, spot, null), 0, Follow(incoming))),
                [new(At(MotionPlaceKind.Spot, player, spot), At(MotionPlaceKind.Spot, player), new(incoming.Id, incoming.DefinitionKey))], incoming.Id);
        }

        /// <summary>A Pokémon leaves the board with everything on it: Knocked Out, discarded, or back to the hand or deck.</summary>
        private void Leave(TableEventPresentation e)
        {
            if (Find(e.CardId) is not { } found) return;
            string player = found.Side.PlayerId; var pokemon = found.Pokemon;
            var side = Put(found.Side, found.Spot, null);
            var tools = new List<MotionCard>();
            var arriving = StillToDiscard(player, NamedLater());
            foreach (string key in pokemon.Tools)
                if (arriving.FirstOrDefault(c => c.DefinitionKey == key && !e.CardIds.Contains(c.Id)) is { } tool) { tools.Add(tool); arriving.Remove(tool); }
            side = EntersDiscard(side, tools);
            // The cards it is made of, from the bottom up: named by the event, or the next ones in the pile.
            var cards = e.CardIds.IsEmpty ? arriving.OrderBy(c => c.Id == e.CardId ? 0 : 1).Take(1 + pokemon.Under).ToList() : [.. e.CardIds.Select(id => Card(id))];
            var from = At(MotionPlaceKind.Spot, player, found.Spot);
            var to = e.To switch { TablePile.Hand => MotionPlaceKind.Hand, TablePile.Deck => MotionPlaceKind.Deck, _ => MotionPlaceKind.Discard };
            side = to switch
            {
                MotionPlaceKind.Hand => EntersHand(side, [.. cards]),
                MotionPlaceKind.Deck => side with { DeckCount = side.DeckCount + cards.Count },
                _ => EntersDiscard(side, cards),
            };
            var moves = new List<MotionMove> { new(from, At(to, player), new(pokemon.Id, pokemon.DefinitionKey), cards.Count) };
            moves.AddRange(tools.Select(t => new MotionMove(from, At(MotionPlaceKind.Discard, player), t)));
            moves.AddRange(pokemon.Energy.Select(t => new MotionMove(from, At(MotionPlaceKind.EnergyDiscard, player), Energy: t)));
            if (e.Kind == TableEventKind.PokemonDiscarded) _leftBoard++;
            if (e.Kind == TableEventKind.KnockedOut) _lastKnockout = from;
            Step(e.Kind switch { TableEventKind.KnockedOut => MotionKind.Knockout, TableEventKind.PokemonDiscarded => MotionKind.Discard, _ => MotionKind.Return }, player, With(side), moves, pokemon.Id);
        }

        private void Survive(TableEventPresentation e)
        {
            if (Find(e.CardId) is not { } found || found.Pokemon.MaxHp is not { } max) return;
            // It belongs to the hit: the Pokémon never shows 0 HP.
            var after = With(Put(found.Side, found.Spot, found.Pokemon with { Damage = Math.Max(0, max - (e.RemainingHp ?? 0)) }));
            int hit = _steps.FindLastIndex(s => s.Kind == MotionKind.Hit && s.Cards.Contains(e.CardId!));
            if (hit >= 0 && hit == _steps.Count - 1) { _now = after; _steps[hit] = _steps[hit] with { After = after, Events = _steps[hit].Events.Add(e.EventSequence) }; }
            else Step(MotionKind.Heal, e.PlayerId, after, null, e.CardId);
        }

        // ------------------------------------------------------------------ Energy

        private static MotionPokemon Gains(MotionPokemon p, EnergyType type) => p with { Energy = [.. p.Energy.Add(type).Order()] };
        private static MotionPokemon Loses(MotionPokemon p, EnergyType type) => p with { Energy = p.Energy.Remove(type) };
        private int Spare(MotionPokemon p, EnergyType type) => p.Energy.Count(t => t == type) - (InGoal(p.Id)?.Energy.Count(t => t == type) ?? 0);

        private void DiscardEnergy(TableEventPresentation e)
        {
            if (Find(e.CardId) is not { } host) return;
            var pokemon = host.Pokemon; var moves = new List<MotionMove>();
            for (int i = 0; i < e.Count && pokemon.Energy.Length > 0; i++)
            {
                // Energy of several types is only counted: the boards say which went.
                var type = e.Energy ?? pokemon.Energy.OrderByDescending(t => Spare(pokemon, t)).First();
                if (!pokemon.Energy.Contains(type)) break;
                pokemon = Loses(pokemon, type);
                moves.Add(new(At(MotionPlaceKind.Spot, host.Side.PlayerId, host.Spot), At(MotionPlaceKind.EnergyDiscard, host.Side.PlayerId), Energy: type));
            }
            if (moves.Count > 0) Step(MotionKind.Energy, e.PlayerId, With(Put(host.Side, host.Spot, pokemon)), moves, e.CardId);
        }

        /// <summary>Energy went to a Pokémon from others: the event names the one that got it.</summary>
        private void MoveEnergy(TableEventPresentation e)
        {
            var moves = new List<MotionMove>(); var cards = new HashSet<string?> { e.CardId }; var board = _now;
            for (int i = 0; i < e.Count; i++)
            {
                if (Find(e.CardId, board) is not { } to) break;
                var source = board.Sides.OrderBy(s => s.PlayerId == to.Side.PlayerId ? 0 : 1).SelectMany(s => s.Spots.OfType<MotionPokemon>().Where(p => p.Id != e.CardId).SelectMany(p => p.Energy.Distinct()
                    .Where(t => e.Energy == null || t == e.Energy).Select(t => (Pokemon: p, Type: t, Spare: Spare(p, t))))).OrderByDescending(x => x.Spare).FirstOrDefault();
                if (source.Pokemon == null) break;
                var from = Find(source.Pokemon.Id, board)!.Value;
                MotionBoard Set(MotionSide side, int spot, MotionPokemon p) => board with { Sides = [.. board.Sides.Select(s => s.PlayerId == side.PlayerId ? Put(s, spot, p) : s)] };
                board = Set(from.Side, from.Spot, Loses(from.Pokemon, source.Type));
                board = Set(to.Side, to.Spot, Gains(to.Pokemon, source.Type));
                cards.Add(from.Pokemon.Id);
                moves.Add(new(At(MotionPlaceKind.Spot, from.Side.PlayerId, from.Spot), At(MotionPlaceKind.Spot, to.Side.PlayerId, to.Spot), Energy: source.Type));
            }
            if (moves.Count > 0) Step(MotionKind.Energy, e.PlayerId, board, moves, [.. cards]);
        }

        /// <summary>Asleep, Paralyzed and Confused replace each other; Poisoned and Burned stay.</summary>
        private static ImmutableArray<StatusCondition> Applied(ImmutableArray<StatusCondition> has, ImmutableArray<StatusCondition> gets)
        {
            static bool Turned(StatusCondition s) => s is StatusCondition.Asleep or StatusCondition.Paralyzed or StatusCondition.Confused;
            return [.. has.Where(s => !(Turned(s) && gets.Any(Turned))).Union(gets).Order()];
        }

        // ------------------------------------------------------------------ the end

        /// <summary>The last step ends on the published board, whatever the events left out.</summary>
        private (ImmutableArray<string> Unexplained, ImmutableArray<string> Quiet) Settle()
        {
            var quiet = ImmutableArray.CreateBuilder<string>();
            // The number on a card may follow from anything in play.
            var board = _now with { Sides = [.. _now.Sides.Select(s => s with { Spots = [.. s.Spots.Select(p =>
            {
                if (p == null || InGoal(p.Id) is not { } end || end.DefinitionKey != p.DefinitionKey || end.MaxHp == p.MaxHp) return p;
                quiet.Add(MaxHp);
                return p with { MaxHp = end.MaxHp };
            })] })] };
            var unexplained = MotionBoard.Differences(board, goal);
            if (quiet.Count > 0 || !unexplained.IsEmpty) Step(MotionKind.Settle, null, goal);
            return (unexplained, quiet.ToImmutable());
        }
    }
}
