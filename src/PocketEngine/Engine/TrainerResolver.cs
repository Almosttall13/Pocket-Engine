using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// Playing Trainer cards: Items, Supporters, Tools, Stadiums and Fossils (a Trainer played as a Pokemon). This family has its own rules - one Supporter and one Stadium a turn, a Tool
/// lands on a Pokemon with room for it, a Stadium replaces the one in play, a resolved Trainer is discarded once its effects are done - so it has its own owner. Each action is an
/// Admit / Apply pair, like every other: admission only reads, and the Apply may assume it passed.
/// </summary>
internal sealed class TrainerResolver
{
    private readonly IGameStateSource _game;
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _cardDB;
    private readonly EventBus _events;
    private readonly IRandomProvider _rng;
    private readonly Legality _legality;
    private readonly AdmissionChecks _admission;
    private readonly IEffectHost _host;
    private readonly IWorkScheduler _work;

    public TrainerResolver(IGameStateSource game, Ruleset ruleset, CardDatabase cardDB, EventBus events, IRandomProvider rng, Legality legality, AdmissionChecks admission,
        IEffectHost host, IWorkScheduler work)
    { _game = game; _ruleset = ruleset; _cardDB = cardDB; _events = events; _rng = rng; _legality = legality; _admission = admission; _host = host; _work = work; }

    private GameState State => _game.State;

    internal Refusal? AdmitPlayTrainer(PlayTrainerAction action)
    {
        if (_admission.CheckActing(action.PlayerId) is { } notActing) return notActing;
        var player = State.Player(action.PlayerId);
        int idx = player.Hand.FindIndex(c => c.InstanceId == action.HandCardInstanceId);
        if (idx == -1) return new Refusal("Trainer card not in hand");
        var instance = player.Hand[idx];
        var def = _cardDB.Get(instance.DefinitionKey);
        if (def.CardType != CardType.Trainer) return new Refusal("Not a Trainer card");
        var kind = def.Trainer!.Kind;
        var kindName = kind.Wire(); // Denials name Trainer kinds exactly as the card files do
        if (_cardDB.Registries.Denials.TryGet(kindName, out _)) if (_admission.CheckNotDenied(kindName, action.PlayerId, $"play a {kindName} card from hand") is { } denied) return denied;
        var asPokemon = def.Trainer.PlayAsPokemon;
        if (asPokemon != null && player.Bench.Count >= _ruleset.Board.BenchSize) return new Refusal("Bench is full");
        // A Pokemon Tool is played by ATTACHING it to one of your Pokemon (one Tool each); the card's own `effects` are the Tool's standing effects, not
        // what playing it does. Everything else is judged by what its effects can do right now.
        bool isTool = kind == TrainerKind.Tool;
        if (isTool)
        {
            if (!player.AllBoardPokemon().Any(p => p.AttachedTools.Count < _ruleset.Board.EffectiveToolsPerPokemon))
                return new Refusal("No Pokemon with room for a Tool to attach it to", "NO_VALID_TARGET");
        }
        else if (kind != TrainerKind.Stadium && _admission.CheckEffectsSatisfiable(instance.InstanceId, player.PlayerId, def.Trainer.Effects, feasibility: true) is { } unsatisfiable) return unsatisfiable; // a Stadium's effects are standing, not something playing it does

        if (kind == TrainerKind.Supporter && player.SupportersPlayedThisTurn >= _ruleset.Turn.SupportersPerTurn)
            return new Refusal("Already played a Supporter this turn");
        if (kind == TrainerKind.Stadium && player.StadiumsPlayedThisTurn >= _ruleset.Turn.StadiumsPerTurn)
            return new Refusal("Already played a Stadium this turn");
        if (kind == TrainerKind.Stadium && _legality.SameNameStadiumInPlay(State, def))
            return new Refusal("A Stadium with the same name is already in play");
        return null;
    }

    internal void ApplyPlayTrainer(PlayTrainerAction action)
    {
        var player = State.Player(action.PlayerId);
        int idx = player.Hand.FindIndex(c => c.InstanceId == action.HandCardInstanceId);
        var instance = player.Hand[idx];
        var def = _cardDB.Get(instance.DefinitionKey);
        var kind = def.Trainer!.Kind;
        var asPokemon = def.Trainer.PlayAsPokemon;
        bool isTool = kind == TrainerKind.Tool;

        if (kind == TrainerKind.Supporter) player.SupportersPlayedThisTurn += 1;
        else if (kind == TrainerKind.Stadium) player.StadiumsPlayedThisTurn += 1;

        if (!isTool) player.Hand.RemoveAt(idx); // a Tool leaves the hand when it lands on a Pokemon (AttachTool)
        if (kind == TrainerKind.Stadium)
        {
            // The card is on the table before anything else happens, so the card register never sees it missing. The Stadium it replaces goes to its owner's discard pile.
            PlayStadium(instance, action.PlayerId);
            return;
        }
        if (asPokemon != null)
        {
            // A Trainer played AS A POKEMON (a Fossil) is not resolved and discarded: it goes onto the Bench, where it is an
            // ordinary Pokemon (CardDefinition.InPlayPokemon) - it can be evolved from next turn, knocked out for a point, or
            // discarded via its own ability. It is a Pokemon entering play, so it is logged as one.
            instance.TurnPlayed = State.TurnNumber;
            player.Bench.Add(instance);
            _events.Emit(new PokemonPlayed(PlayerId: action.PlayerId, InstanceId: instance.InstanceId, DefinitionKey: instance.DefinitionKey, FromTrainer: true));
        }
        else _events.Emit(new TrainerPlayed(PlayerId: action.PlayerId, DefinitionKey: instance.DefinitionKey, Kind: kind));

        var ctx = new ResolutionContext
        {
            State = State,
            CardDB = _cardDB,
            Events = _events,
            Rng = _rng,
            Engine = _host,
            ActingPlayerId = action.PlayerId,
            SourceInstanceId = instance.InstanceId,
            Choice = action.Choice ?? ChoiceData.Empty,
            DeclaredOrigin = EffectOrigin.Trainer,
        };
        // A resolved Trainer goes to the discard pile once its effects are done (a Stadium stays in play, a Tool lands on a Pokemon, a Fossil is on the Bench).
        var followUp = kind != TrainerKind.Stadium && !isTool && asPokemon == null
            ? new FollowUp(FollowUpKind.DiscardTrainerCard, instance.InstanceId, instance.DefinitionKey)
            : FollowUp.None;
        var list = new EffectListRef(isTool ? EffectListKind.ToolAttach : EffectListKind.Trainer, instance.DefinitionKey);
        _work.Defer(new EffectsFrame(list, 0, followUp, ResolutionSnapshot.Of(ctx)));
    }

    /// <summary>The follow-up of a resolved Trainer (an Item or a Supporter): once its effects are done - or the copied Supporter's - the card goes to the discard pile.</summary>
    internal void DiscardResolved(FollowUp followUp, ResolutionContext ctx, EffectListRef list) =>
        State.Player(ctx.ActingPlayerId).Discard.Add(CardInstance.Restore(followUp.CardInstanceId!, followUp.DefinitionKey!, ctx.ActingPlayerId));

    /// <summary>
    /// Puts a Stadium into play. There is one Stadium slot for the whole table, so a Stadium already there is discarded - to ITS OWNER's discard pile, as the same
    /// card (it keeps its id) - and the table is then re-read: a Stadium's effects are live (Starting Plains' +20 HP), so one that leaves can leave a Pokemon with
    /// more damage than HP, which is Knocked Out like any other. A Stadium has no effects to run on arrival; its `effects` are standing effects read by Modifiers.
    /// </summary>
    private void PlayStadium(CardInstance card, string playerId)
    {
        var replaced = State.StadiumInPlay;
        State.StadiumInPlay = new StadiumInPlay { InstanceId = card.InstanceId, OwnerId = playerId, DefinitionKey = card.DefinitionKey };
        _events.Emit(new TrainerPlayed(PlayerId: playerId, DefinitionKey: card.DefinitionKey, Kind: TrainerKind.Stadium));
        if (replaced == null) return;

        State.Player(replaced.OwnerId).Discard.Add(CardInstance.Restore(replaced.InstanceId, replaced.DefinitionKey, replaced.OwnerId));
        _events.Emit(new StadiumDiscarded(PlayerId: replaced.OwnerId, InstanceId: replaced.InstanceId, DefinitionKey: replaced.DefinitionKey, ReplacedBy: card.InstanceId));
        _host.RecheckAllKnockouts();
    }
}
