using System.Collections.Immutable;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.App.Presentation;

/// <summary>Copies one seat's snapshot into display data. A full-table view is invalid input.</summary>
public sealed partial class BattlefieldProjector
{
    private readonly CardDatabase cards;
    private readonly int benchSize;
    private readonly MatchText _text;
    private readonly EnglishTextResolver _resolver;
    private readonly int? _pointsToWin;
    private readonly TableShape? _table;
    private readonly int? _weaknessBonus;
    private readonly int? _startingHand;
    public System.Globalization.CultureInfo Culture => _resolver.Culture;
    /// <summary>A projector for the ruleset's table: Bench slots, points target and the rest of <see cref="TableShape"/> come from it.</summary>
    public BattlefieldProjector(CardDatabase cards, Ruleset rules, System.Globalization.CultureInfo? culture = null)
        : this(cards, rules.Board.BenchSize, culture, rules.Win.PointsToWin)
    {
        _table = PresentationAdapter.ToTable(rules);
        _weaknessBonus = rules.Weakness.DefaultValue;
        _startingHand = rules.Deck.StartingHandSize;
    }
    public BattlefieldProjector(CardDatabase cards, int benchSize, System.Globalization.CultureInfo? culture = null, int? pointsToWin = null)
    {
        this.cards = cards; this.benchSize = benchSize;
        _pointsToWin = pointsToWin;
        _resolver = new(culture ?? System.Globalization.CultureInfo.InvariantCulture);
        _text = new(cards, _resolver);
    }

    public BattlefieldPresentation Project(SeatUpdate update, EventCuePresentation? events = null, long? revision = null, long viewGeneration = 0)
    {
        var view = update.View;
        string viewer = RequireViewer(view);
        var player = view.Player(viewer);
        var opponent = view.OpponentOf(viewer);
        return new BattlefieldPresentation(viewer, Board(player, openingHidden: false),
            Board(opponent, openingHidden: view.Status == GameStatus.Setup),
            new HandPresentation(player.Hand.Select(Card).ToImmutableArray()),
            view.Stadium is { } stadium ? new StadiumPresentation(Card(stadium.InstanceId, stadium.DefinitionKey), stadium.OwnerId,
                stadium.AbilityUsedOnTurn.Where(entry => entry.Value == view.TurnNumber).Select(entry => entry.Key).ToImmutableArray()) : null,
            new TurnPresentation(PresentationAdapter.ToView(view.Status), view.TurnNumber, view.ActivePlayerId, view.TurnOrder[0], view.Phase is { } phase ? PresentationAdapter.ToView(phase) : null)
            {
                FirstTurnLimits = view.TurnLimits.Select(TurnLimit).ToImmutableArray(),
            },
            view.Status == GameStatus.Finished ? new ResultPresentation(view.WinnerId, view.WinReason is { } reason ? PresentationAdapter.ToView(reason) : null) : null,
            ProjectDecision(update), Moments(events ?? ProjectEvents(update, revision ?? update.Revision)))
        {
            SessionId = update.SessionId, Revision = revision ?? update.Revision,
            ViewGeneration = viewGeneration, EventCursor = update.NextEventSequence,
            PointsToWin = _pointsToWin, Table = _table,
        };
    }

    /// <summary>
    /// The cards that are not on the table to be looked up: those an effect showed the viewer, and a Knocked Out Pokemon, whose moment carries the card for the
    /// table to show where it was; and the Trainers that were played, for the table to show. All in this projection's language.
    /// </summary>
    private EventCuePresentation Moments(EventCuePresentation events) =>
        Played(events) is { IsEmpty: false } played ? Shown(events) with { Played = played } : Shown(events);
    private ImmutableArray<CardPresentation> Played(EventCuePresentation events) =>
    [
        .. events.Table.Select(e => e.Kind switch { TableEventKind.TrainerPlayed or TableEventKind.StadiumPlayed => e.DefinitionKey, TableEventKind.ToolAttached => e.OtherDefinitionKey, _ => null })
            .OfType<string>().Where(cards.Has).Distinct(StringComparer.Ordinal).Select(key => Card("played:" + key, key)),
    ];
    private EventCuePresentation Shown(EventCuePresentation events) =>
        KnockedOut(events.Reveals.IsEmpty ? events : events with
        {
            Reveals = [.. events.Reveals.Select(r => r with { Cards = [.. r.Shown.Select(shown => Card(shown.InstanceId, shown.DefinitionKey))] })],
        });
    private EventCuePresentation KnockedOut(EventCuePresentation events) =>
        events.Moments.Any(m => m.Kind == CardMomentKind.Knockout && m.DefinitionKey != null && cards.Has(m.DefinitionKey))
            ? events with { Moments = [.. events.Moments.Select(m => m.Kind == CardMomentKind.Knockout && m.DefinitionKey is { } key && cards.Has(key)
                ? m with { Card = Card(m.InstanceId!, key) with { MaxHp = cards.Get(key).InPlayPokemon?.Hp, Damage = cards.Get(key).InPlayPokemon?.Hp ?? 0 } } : m)] }
            : events;

    private EventCuePresentation ProjectEvents(SeatUpdate update, long revision)
    {
        if (update.Events.Count == 0) return EventCuePresentation.Empty with { TableFrom = update.NextEventSequence };
        var history = new MatchHistory(cards, Culture);
        history.Add(update, revision);
        return history.Snapshot();
    }

    private DecisionPresentation? ProjectDecision(SeatUpdate update)
    {
        var view = update.View;
        string viewer = RequireViewer(view);
        if (update.Decision is not { } decision || decision.Request.View.ViewerId != viewer
            || decision.Request.View.GameId != view.GameId || decision.Token.ViewerId != viewer || view.Status == GameStatus.Finished) return null;

        if (decision.Opening is { } placement)
            return OpeningDecision(decision.Token, placement);

        if (decision.Request.Kind == DecisionKind.PendingChoice)
        {
            if (ProjectChoice(view) is not { } choice || decision.Request.View.PendingChoice?.ContextId != choice.ContextId) return null;
            var prompt = PromptMessage(view.PendingChoice!) ?? MessageRef.Create("decision.answer");
            return new DecisionPresentation(decision.Token, _resolver.Resolve(prompt), [], null, choice) { PromptMessage = prompt };
        }

        var actions = decision.Request.Legal.Where(action => action.PlayerId == viewer)
            .Select(action => Action(view, action))
            .ToImmutableArray();
        var unavailable = decision.Unavailable.Select(move =>
        {
            var message = EnglishTextResolver.Templates.ContainsKey("unavailable." + move.Code) ? MessageRef.Create("unavailable." + move.Code)
                : MessageRef.Create("unavailable.other", new TextArgument("reason", move.Message));
            return new UnavailableRowPresentation(move.SourceInstanceId, move.Kind switch
            {
                PocketEngine.Engine.MoveKind.Attack => CardRowPresentation.AttackRowId(move.MoveId!, move.FromCardKey),
                PocketEngine.Engine.MoveKind.Ability => "ability:" + move.MoveId,
                _ => "retreat",
            }, move.Code) { Message = message, Text = _resolver.Resolve(message) };
        }).ToImmutableArray();
        return new DecisionPresentation(decision.Token, _resolver.Text("decision.action"), actions, null, null) { PromptMessage = MessageRef.Create("decision.action"), Unavailable = unavailable };
    }

    private TurnLimitPresentation TurnLimit(TurnLimitView limit)
    {
        var message = EnglishTextResolver.Templates.ContainsKey("turn-limit." + limit.Code) ? MessageRef.Create("turn-limit." + limit.Code)
            : MessageRef.Create("unavailable.other", new TextArgument("reason", limit.Message));
        return new TurnLimitPresentation(limit.Code) { Message = message, Text = _resolver.Resolve(message) };
    }

    private DecisionPresentation OpeningDecision(DecisionToken token, OpeningPlacement placement)
    {
        var message = MessageRef.Create("decision.opening", new NumberArgument("limit", placement.BenchLimit));
        return new(token, _resolver.Resolve(message), [], new(placement.Candidates.Select(Card).ToImmutableArray(), placement.BenchLimit), null) { PromptMessage = message };
    }

    public ChoicePresentation? ProjectChoice(GameView view)
    {
        string viewer = RequireViewer(view);
        if (view.PendingChoice is not { Options: not null } pending || pending.PlayerId != viewer) return null;
        var allocation = pending.Cardinality as DistributeCardinality;
        string? prompt = PromptMessage(pending) is { } message ? _resolver.Resolve(message) : pending.Prompt;
        // An ordering takes every card and an exact division its whole total: the engine accepts nothing else, though the bounds it writes on them say less.
        var (min, max) = pending.Kind == ChoiceKind.Order ? (pending.Options.Count, pending.Options.Count)
            : allocation is { Exact: true } ? (allocation.Total, allocation.Total) : (pending.MinCount, pending.MaxCount);
        // "Divide 2 Fire Energy": the candidates are the Pokémon, and the question names the Energy.
        string? divided = allocation == null ? null : pending.PromptMessage?.Args?.FirstOrDefault(arg => arg.Kind == PromptArg.EnergyKind)?.Value;
        return new ChoicePresentation(pending.ContextId, PresentationAdapter.ToView(pending.Kind), prompt, min, max,
            pending.Options.Select((id, index) => (pending.Kind == ChoiceKind.Mode
                ? new ChoiceOptionPresentation(id, _resolver.LocalizedName(pending.LocalizedOptionLabels?.ElementAtOrDefault(index)?.Values,
                    pending.OptionLabels?.ElementAtOrDefault(index) ?? id), null)
                : new ChoiceOptionPresentation(id, ChoiceLabel(pending.Kind, view, id), VisibleCardId(view, id))) with { Card = ChoiceCard(view, id) }).ToImmutableArray(),
            (pending.Candidates ?? []).Select(candidate => Candidate(view, candidate, allocation, divided)).ToImmutableArray(),
            PresentationAdapter.ToView(allocation))
        {
            Source = ChoiceSource(pending.Source),
            AbilityOffer = pending.AbilityOffer is { } offer ? new(offer.InstanceId, "ability:" + offer.AbilityId, [.. offer.Coins]) : null,
        };
    }

    private ChoiceCandidatePresentation Candidate(GameView view, Candidate candidate, DistributeCardinality? allocation, string? divided)
    {
        string id = candidate.Id;
        bool tool = CandidateIds.TryTool(id, out var host);
        string? energy = CandidateIds.TryAttachedEnergy(id, out var holder, out var type) || CandidateIds.TryEnergyAssign(id, out holder, out type)
            || CandidateIds.TryDiscardEnergy(id, out _, out type) ? type : divided;
        if (!tool) host = holder;
        return new ChoiceCandidatePresentation(id, _text.CandidateName(view, id),
            allocation == null ? candidate.Count : Math.Min(allocation.Total, Multisets.Capacity(candidate, allocation)), VisibleCardId(view, id), ChoiceArtwork(view, id))
        {
            Card = ChoiceCard(view, id), IsCardSelection = CandidateIds.TryCard(id, out _) || CandidateIds.TryPokemon(id, out _),
            Energy = energy != null && EnergyTypes.IsKnown(energy) ? PresentationAdapter.ToView(EnergyTypes.Parse(energy)) : null,
            Host = view.Players.Values.Select(player => player.Find(host)).FirstOrDefault(card => card != null) is { } on ? Card(on) : null,
            Place = tool ? _text.VisibleName(view, host) : null,
        };
    }

    /// <summary>The card that asks, with the attack or Ability on it that does.</summary>
    private string? ChoiceSource(ChoiceSourceView? source)
    {
        if (source == null || !cards.Has(source.DefinitionKey)) return null;
        var pokemon = cards.Get(source.DefinitionKey).InPlayPokemon;
        var move = source.AttackId is { } attack ? pokemon?.Attacks.FirstOrDefault(a => a.Id == attack)?.Name
            : source.AbilityId is { } ability ? pokemon?.Abilities.FirstOrDefault(a => a.Id == ability)?.Name : null;
        string card = _text.Shown(source.DefinitionKey), named = _text.Shown(move);
        return named.Length == 0 ? card : _resolver.Text("choice.source", new TextArgument("card", card), new TextArgument("move", named));
    }

    /// <summary>What a pending choice asks, in this projection's language; null when the engine gave no prompt.</summary>
    private MessageRef? PromptMessage(PendingChoiceView pending) => PromptMessages.Message(pending.PromptMessage, pending.Prompt, _resolver);

    private CardPresentation? ChoiceCard(GameView view, string id)
    {
        if (ChoiceArtwork(view, id) is not { } key) return null;
        string instance = CandidateIds.ToRaw(id);
        var visible = view.Players.Values.Select(player => player.Find(instance)).FirstOrDefault(card => card != null);
        return visible != null ? Card(visible) : Card(instance, key);
    }

    private string ChoiceLabel(ChoiceKind kind, GameView view, string id) => kind switch
    {
        ChoiceKind.EnergyType => _text.EnergyName(id),
        ChoiceKind.Confirm when id == "yes" => _resolver.Text("choice.yes"),
        ChoiceKind.Confirm when id == "no" => _resolver.Text("choice.no"),
        ChoiceKind.Attack => AttackChoiceLabel(view, id),
        _ => _text.VisibleName(view, id),
    };

    private string? ChoiceArtwork(GameView view, string id)
    {
        if (view.Stadium is { } stadium && stadium.InstanceId == CandidateIds.ToRaw(id)) return stadium.DefinitionKey;
        // An attached Tool is a card of its own, named by the choice.
        if (CandidateIds.TryTool(id, out _)) return view.PendingChoice?.CardKeys?.GetValueOrDefault(id);
        if (!CandidateIds.TryCard(id, out string instanceId) && !CandidateIds.TryPokemon(id, out instanceId))
        {
            // Instance choices use raw ids. Only the viewer's explicit disclosure may resolve a hidden card.
            if (view.PendingChoice?.CardKeys?.ContainsKey(id) != true) return null;
            instanceId = id;
        }
        return view.Players.Values.Select(player => player.Find(instanceId)?.DefinitionKey).FirstOrDefault(key => key != null)
            ?? (view.PendingChoice?.CardKeys is { } keys
                ? keys.GetValueOrDefault(instanceId) ?? keys.GetValueOrDefault(id)
                : null);
    }

    private string AttackChoiceLabel(GameView view, string id)
    {
        int separator = id.LastIndexOf('|');
        if (separator > 0 && id[..separator] is { } key && cards.Has(key))
        {
            var source = cards.Get(key);
            string attackId = id[(separator + 1)..];
            var attack = source.InPlayPokemon?.Attacks.FirstOrDefault(move => move.Id == attackId);
            if (attack != null) return _resolver.Text("choice.attack.source", new TextArgument("attack", _text.Shown(attack.Name)), new TextArgument("card", _text.Shown(key)));
        }
        var defender = view.OpponentOf(view.ViewerId!).Active;
        if (defender != null && cards.Get(defender.DefinitionKey).InPlayPokemon?.Attacks.FirstOrDefault(move => move.Id == id) is { } printed)
            return _text.Shown(printed.Name);
        return _text.VisibleName(view, id);
    }

    internal static string RequireViewer(GameView view)
    {
        if (view.ViewerId is not { } viewer || !view.Players.ContainsKey(viewer))
            throw new ArgumentException("Presentation requires a view for a player in the match.", nameof(view));
        if (view.Players.Values.Any(player => player.Deck.Count != 0
            || (player.PlayerId != viewer && (player.Hand.Count != 0
                || (view.Status == GameStatus.Setup && (player.Active != null || player.Bench.Count != 0))))))
            throw new ArgumentException("Presentation requires redacted hands, decks, and opening boards.", nameof(view));
        return viewer;
    }

    private PlayerBoardPresentation Board(PlayerView player, bool openingHidden)
    {
        var active = new PokemonSlotPresentation(null, openingHidden || player.Active == null ? null : Card(player.Active));
        ImmutableArray<PokemonSlotPresentation> bench = openingHidden ? [] : Enumerable.Range(1, benchSize)
            .Select(slot => new PokemonSlotPresentation(slot, player.InBenchSlot(slot - 1) is { } benched ? Card(benched) : null))
            .ToImmutableArray();
        var board = new PlayerBoardPresentation(player.PlayerId, player.Points, player.HandCount, player.DeckCount, player.SetupReady,
            openingHidden, active, bench,
            new EnergyZonePresentation(player.NextEnergy is { } next ? PresentationAdapter.ToView(next) : null, player.QueuedEnergy.Select(PresentationAdapter.ToView).ToImmutableArray(), player.EnergyDiscard.Select(PresentationAdapter.ToView).ToImmutableArray())
            {
                Preview = player.EnergyPreview is { } preview ? PresentationAdapter.ToView(preview) : null,
            },
            player.Discard.Select(Card).ToImmutableArray(), player.StandingEffects.Select(effect => MatchText.Effect(effect, _resolver)).ToImmutableArray());
        // A hidden opening board still shows how many cards were placed face down: nothing is drawn or played during setup, so it is the
        // opening hand less the cards left in hand (the hand count is public). One is the Active, the rest the Bench.
        if (openingHidden && player.SetupReady && _startingHand is int dealt)
            board = board with { HiddenOpeningCount = Math.Clamp(dealt - player.HandCount, 0, 1 + benchSize) };
        return board;
    }

    private CardPresentation Card(CardView card) => new(card.InstanceId, card.DefinitionKey, _text.Name(card.DefinitionKey), card.DefinitionKey,
        _text.Describe(card.DefinitionKey, card), card.MaxHp, card.Damage, card.AttachedEnergy.Select(PresentationAdapter.ToView).ToImmutableArray(), card.StatusConditions.Select(PresentationAdapter.ToView).ToImmutableArray(),
        card.AttachedTools.Select(_text.Name).ToImmutableArray(), card.StandingEffects.Select(effect => MatchText.Effect(effect, _resolver)).ToImmutableArray()) { DescriptionMessage = _text.DescribeMessage(card.DefinitionKey, card), Face = Face(card.DefinitionKey, card) };

    private CardPresentation Card(string instance, string key) =>
        new(instance, key, _text.Name(key), key, _text.Describe(key, null), null, 0, [], [], [], []) { DescriptionMessage = _text.DescribeMessage(key, null), Face = Face(key, null) };

    private static string? VisibleCardId(GameView view, string id)
    {
        string card = CandidateIds.TryAttachedEnergy(id, out string host, out _) || CandidateIds.TryTool(id, out host)
            || CandidateIds.TryEnergyAssign(id, out host, out _)
            ? host : CandidateIds.ToRaw(id);
        return view.Players.Values.Any(player => player.Find(card) != null) ? card : null;
    }

    private ActionPresentation Action(GameView view, PlayerAction action)
    {
        var player = view.Player(action.PlayerId);
        string? hand = HandCard(action);
        string? source = action switch
        {
            AttackAction or RetreatAction => player.Active?.InstanceId,
            UseAbilityAction ability => ability.SourceInstanceId,
            _ => hand,
        };
        string? target = action switch
        {
            EvolvePokemonAction evolve => evolve.TargetInstanceId,
            AttachEnergyAction attach => attach.TargetInstanceId,
            RetreatAction retreat => retreat.BenchInstanceId,
            AttackAction declared => declared.Choice?.TargetInstanceId,
            PlayTrainerAction play => play.Choice?.TargetInstanceId,
            UseAbilityAction ability => ability.Choice?.TargetInstanceId,
            _ => null,
        };
        string? cost = null;
        if (action is AttackAction attack && (attack.FromCardKey ?? player.Active?.DefinitionKey) is { } key)
        {
            var printed = cards.Get(key).InPlayPokemon?.Attacks.FirstOrDefault(move => move.Id == attack.AttackId);
            if (printed != null) cost = printed.Cost.Count == 0 ? _resolver.Text("cost.free") : MatchText.Join(printed.Cost);
        }
        string? visibleTarget = target == null ? null : VisibleCardId(view, target);
        MessageRef message = _text.ActionMessage(view, action);
        if (visibleTarget != null && action is PlayTrainerAction or UseAbilityAction or AttackAction)
            message = MessageRef.Create("action.target", new NestedMessageArgument("action", message), new TextArgument("target", _text.VisibleName(view, visibleTarget)));
        var trainer = action is PlayTrainerAction && player.Find(hand) is { } handCard ? cards.Get(handCard.DefinitionKey).Trainer : null;
        return new ActionPresentation(ActionIdentity.For(action), _resolver.Resolve(message), hand, source, visibleTarget,
            action is PlayBasicPokemonAction || trainer?.PlayAsPokemon != null, cost,
            Role: action switch
            {
                EndTurnAction => ActionRole.EndTurn,
                AttachEnergyAction => ActionRole.AttachEnergy,
                AttackAction => ActionRole.Attack,
                RetreatAction => ActionRole.Retreat,
                EvolvePokemonAction => ActionRole.Evolve,
                UseAbilityAction => ActionRole.UseAbility,
                PlayBasicPokemonAction => ActionRole.Bench,
                PlayTrainerAction when trainer?.PlayAsPokemon != null => ActionRole.Bench,
                PlayTrainerAction when trainer?.Kind == TrainerKind.Tool => ActionRole.AttachTool,
                PlayTrainerAction => ActionRole.PlayTrainer,
                _ => ActionRole.Unknown,
            })
        {
            Message = message,
            DisplayRowId = action switch
            {
                AttackAction attackRow => CardRowPresentation.AttackRowId(attackRow.AttackId, attackRow.FromCardKey),
                UseAbilityAction abilityRow => "ability:" + abilityRow.AbilityId,
                _ => null,
            },
            EnergyToDiscard = action is RetreatAction { EnergyToDiscard: { } paid } ? [.. paid.Select(type => PresentationAdapter.ToView(EnergyTypes.Parse(type)))] : [],
            BenchNumber = action switch
            {
                PlayBasicPokemonAction { BenchSlot: int slot } => slot + 1,
                PlayTrainerAction { BenchSlot: int slot } => slot + 1,
                _ => null,
            },
        };
    }

    private static string? HandCard(PlayerAction action) => action switch
    {
        PlayBasicPokemonAction play => play.InstanceId,
        EvolvePokemonAction evolve => evolve.HandCardInstanceId,
        PlayTrainerAction play => play.HandCardInstanceId,
        _ => null,
    };
}
