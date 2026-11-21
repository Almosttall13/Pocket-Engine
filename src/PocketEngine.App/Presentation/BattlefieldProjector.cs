using System.Collections.Immutable;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.App.Presentation;

/// <summary>Copies one seat's snapshot into display data. A full-table view is invalid input.</summary>
public sealed class BattlefieldProjector(CardDatabase cards, int benchSize, int toolsPerPokemon = 1)
{
    private readonly MatchText _text = new(cards);

    public BattlefieldPresentation Project(SeatUpdate update, EventCuePresentation? events = null)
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
            new TurnPresentation(view.Status, view.TurnNumber, view.ActivePlayerId, view.TurnOrder[0], view.Phase?.ToString()),
            view.Status == GameStatus.Finished ? new ResultPresentation(view.WinnerId, view.WinReason?.ToString()) : null,
            ProjectDecision(update), events ?? ProjectEvents(update));
    }

    private EventCuePresentation ProjectEvents(SeatUpdate update)
    {
        if (update.Events.Count == 0) return EventCuePresentation.Empty;
        var history = new MatchHistory(cards);
        history.Add(update);
        return history.Snapshot();
    }

    private DecisionPresentation? ProjectDecision(SeatUpdate update)
    {
        var view = update.View;
        string viewer = RequireViewer(view);
        if (update.Decision is not { } decision || decision.Request.View.ViewerId != viewer
            || decision.Request.View.GameId != view.GameId || view.Status == GameStatus.Finished) return null;

        if (decision.Opening is { } placement)
            return new DecisionPresentation(viewer, decision.Id, $"Choose your Active and up to {placement.BenchLimit} on the Bench.", [],
                new OpeningPresentation(placement.Candidates.Select(Card).ToImmutableArray(), placement.BenchLimit), null);

        if (decision.Request.Kind == DecisionKind.PendingChoice)
        {
            if (ProjectChoice(view) is not { } choice || decision.Request.View.PendingChoice?.ContextId != choice.ContextId) return null;
            string prompt = string.IsNullOrWhiteSpace(choice.Prompt) ? "Choose an answer." : choice.Prompt;
            return new DecisionPresentation(viewer, decision.Id, prompt, [], null, choice);
        }

        var actions = decision.Request.Legal.Select((action, index) => (action, index))
            .Where(entry => entry.action.PlayerId == viewer)
            .Select(entry => Action(view, entry.action, entry.index))
            .ToImmutableArray();
        return new DecisionPresentation(viewer, decision.Id, "Select an action to play.", actions, null, null);
    }

    public ChoicePresentation? ProjectChoice(GameView view)
    {
        string viewer = RequireViewer(view);
        if (view.PendingChoice is not { Options: not null } pending || pending.PlayerId != viewer) return null;
        var allocation = pending.Cardinality as DistributeCardinality;
        return new ChoicePresentation(pending.ContextId, pending.Kind, pending.Prompt, pending.MinCount, pending.MaxCount,
            pending.Options.Select((id, index) => pending.Kind == ChoiceKind.Mode
                ? new ChoiceOptionPresentation(id, pending.OptionLabels?.ElementAtOrDefault(index) ?? id, null)
                : new ChoiceOptionPresentation(id, ChoiceLabel(pending.Kind, view, id), VisibleCardId(view, id))).ToImmutableArray(),
            (pending.Candidates ?? []).Select(candidate => new ChoiceCandidatePresentation(candidate.Id,
                _text.CandidateName(view, candidate.Id), allocation == null
                    ? candidate.Count : Math.Min(allocation.Total, Multisets.Capacity(candidate, allocation)),
                VisibleCardId(view, candidate.Id), ChoiceArtwork(view, candidate.Id))).ToImmutableArray(),
            allocation);
    }

    private string ChoiceLabel(ChoiceKind kind, GameView view, string id) => kind switch
    {
        ChoiceKind.EnergyType => MatchText.EnergyName(id),
        ChoiceKind.Confirm when id == "yes" => "Yes",
        ChoiceKind.Confirm when id == "no" => "No",
        ChoiceKind.Attack => AttackChoiceLabel(view, id),
        _ => _text.VisibleName(view, id),
    };

    private string? ChoiceArtwork(GameView view, string id)
    {
        if (!CandidateIds.TryCard(id, out string instanceId) && !CandidateIds.TryPokemon(id, out instanceId)) return null;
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
            if (attack != null) return $"{attack.Name.English} · {source.Name}";
        }
        var defender = view.OpponentOf(view.ViewerId!).Active;
        if (defender != null && cards.Get(defender.DefinitionKey).InPlayPokemon?.Attacks.FirstOrDefault(move => move.Id == id) is { } printed)
            return printed.Name.English;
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
            .Select(slot => new PokemonSlotPresentation(slot, slot <= player.Bench.Count ? Card(player.Bench[slot - 1]) : null))
            .ToImmutableArray();
        return new PlayerBoardPresentation(player.PlayerId, player.Points, player.HandCount, player.DeckCount, player.SetupReady,
            openingHidden, active, bench,
            new EnergyZonePresentation(player.NextEnergy?.ToString(), Names(player.QueuedEnergy), Names(player.EnergyDiscard)),
            player.Discard.Select(Card).ToImmutableArray(), player.StandingEffects.Select(MatchText.Effect).ToImmutableArray());
    }

    private CardPresentation Card(CardView card) => new(card.InstanceId, card.DefinitionKey, _text.Name(card.DefinitionKey), card.DefinitionKey,
        _text.Describe(card.DefinitionKey, card), card.MaxHp, card.Damage, Names(card.AttachedEnergy), Names(card.StatusConditions),
        card.AttachedTools.Select(_text.Name).ToImmutableArray(), card.StandingEffects.Select(MatchText.Effect).ToImmutableArray());

    private CardPresentation Card(string instance, string key) =>
        new(instance, key, _text.Name(key), key, _text.Describe(key, null), null, 0, [], [], [], []);

    private static ImmutableArray<string> Names<T>(IEnumerable<T> values) => values.Select(value => value!.ToString()!).ToImmutableArray();

    private static string? VisibleCardId(GameView view, string id)
    {
        string card = CandidateIds.TryAttachedEnergy(id, out string host, out _) || CandidateIds.TryTool(id, out host)
            || CandidateIds.TryEnergyAssign(id, out host, out _)
            ? host : CandidateIds.ToRaw(id);
        return view.Players.Values.Any(player => player.Find(card) != null) ? card : null;
    }

    private ActionPresentation Action(GameView view, PlayerAction action, int index)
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
            if (printed != null) cost = printed.Cost.Count == 0 ? "Free" : MatchText.Join(printed.Cost);
        }
        string? visibleTarget = target == null ? null : VisibleCardId(view, target);
        string label = _text.Action(view, action);
        if (visibleTarget != null && action is PlayTrainerAction or UseAbilityAction or AttackAction)
            label += $" → {_text.VisibleName(view, visibleTarget)}";
        var trainer = action is PlayTrainerAction && player.Find(hand) is { } handCard ? cards.Get(handCard.DefinitionKey).Trainer : null;
        return new ActionPresentation(index, label, hand, source, visibleTarget,
            action is PlayBasicPokemonAction || trainer?.PlayAsPokemon != null, cost,
            ConfirmsEndTurn: action is EndTurnAction, IsEnergyAttachment: action is AttachEnergyAction)
        {
            IsRetreat = action is RetreatAction,
            IsAttack = action is AttackAction,
            PlaysToTrainerZone = trainer is { Kind: not TrainerKind.Tool, PlayAsPokemon: null },
            ToolTargets = trainer?.Kind == TrainerKind.Tool
                ? player.AllBoardPokemon().Where(card => card.AttachedTools.Count < toolsPerPokemon)
                    .Select(card => card.InstanceId).ToImmutableArray()
                : [],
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
