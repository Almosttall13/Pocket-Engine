using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>Which of a Pokemon's moves an <see cref="UnavailableMove"/> is about.</summary>
public enum MoveKind { Attack, Ability, Retreat }

/// <summary>
/// One move a player can see on their own cards but cannot make right now, and why. `MoveId` is the attack's or ability's id (null for retreat). `Code` is
/// the refusal's stable code (<see cref="Refusal.Code"/>, such as NOT_ENOUGH_ENERGY or ALREADY_RETREATED), for a client to put in its own words; `Message`
/// is the engine's English diagnostic.
/// </summary>
public sealed record UnavailableMove(string SourceInstanceId, MoveKind Kind, string? MoveId, string Code, string Message)
{
    /// <summary>For an attack printed on a card the Pokemon evolved from (Celebi's Time Recall, Memory Light): that card; null for its own attacks and other moves.</summary>
    public string? FromCardKey { get; init; }
}

/// <summary>Questions a client asks to explain its controls: why a move is unavailable, and every way a retreat can be paid.</summary>
public sealed partial class RulesEngine
{
    /// <summary>
    /// Every attack and ability printed on `playerId`'s own Pokemon in play (and the Stadium's, if it has one), every attack their Active may use from a card it evolved
    /// from (Celebi's Time Recall, Memory Light), and their Active's retreat, that admission refuses
    /// right now, each with the refusal. Reads only: the same admission as <see cref="WouldAdmit"/>, asked with the move as the generator would name it
    /// (a retreat to the first Benched Pokemon, paid in the canonical way). Moves that are admitted are left out. Empty outside an in-progress game, while a choice
    /// is pending and while the engine is faulted, when there is no turn to explain.
    /// </summary>
    public IReadOnlyList<UnavailableMove> UnavailableMoves(string playerId)
    {
        RequireGame();
        var moves = new List<UnavailableMove>();
        if (_fault != null || State.Status != GameStatus.InProgress || State.PendingChoice != null || !State.Players.ContainsKey(playerId)) return moves;
        var player = State.Player(playerId);

        void Ask(PlayerAction probe, string source, MoveKind kind, string? id, Func<Refusal, string>? code = null, string? fromCardKey = null)
        {
            if (Admit(probe) is { } why) moves.Add(new(source, kind, id, code?.Invoke(why) ?? why.Code, why.Message) { FromCardKey = fromCardKey });
        }

        if (player.Active is { } active)
        {
            // Its own attacks and those it may use from the cards it evolved from (Celebi's Time Recall, Memory Light), each named as the generator names it.
            foreach (var usable in _legality.UsableAttacks(State, active))
            {
                string? from = usable.Granted ? usable.CardKey : null;
                Ask(new AttackAction(playerId, usable.Attack.Id, null, from), active.InstanceId, MoveKind.Attack, usable.Attack.Id, fromCardKey: from);
            }

            var read = _ctx.Contexts.Read(State, playerId, active.InstanceId);
            int cost = _legality.EffectiveRetreatCost(read, active);
            var payment = EnergyAccounting.CanonicalPayment(read, active, cost);
            string? bench = player.Bench.FirstOrDefault()?.InstanceId;
            // With no payment the probe pays nothing, so a cost the Pokemon cannot meet is refused as RETREAT_COST; with an empty Bench the target check says why.
            Ask(new RetreatAction(playerId, bench ?? "", payment ?? []), active.InstanceId, MoveKind.Retreat, null,
                why => bench == null && why.Code == "RETREAT_TARGET" ? "RETREAT_NO_BENCH" : why.Code);
        }

        foreach (var pokemon in player.AllBoardPokemon())
            foreach (var ability in _cardDB.Get(pokemon.DefinitionKey).InPlayPokemon?.Abilities ?? new())
                if (ability.Usage != AbilityUsage.Passive && ability.Trigger == null)
                    Ask(new UseAbilityAction(playerId, pokemon.InstanceId, ability.Id), pokemon.InstanceId, MoveKind.Ability, ability.Id);

        if (State.StadiumInPlay is { } stadium && _cardDB.Get(stadium.DefinitionKey).Trainer?.Ability is { } stadiumAbility)
            Ask(new UseAbilityAction(playerId, stadium.InstanceId, stadiumAbility.Id), stadium.InstanceId, MoveKind.Ability, stadiumAbility.Id);
        return moves;
    }

    /// <summary>
    /// What the ruleset does not let the player whose turn it is do on this turn, because it is a first turn (no Energy, no draw, no attack, no evolving: see
    /// <see cref="Engine.FirstTurnLimits"/>), read from the same checks the engine enforces them with. A client shows these instead of working them out from the
    /// ruleset. Empty outside an in-progress game, with no active player, while the engine is faulted, and on any turn that limits nothing.
    /// </summary>
    public IReadOnlyList<TurnLimitView> FirstTurnLimits()
    {
        RequireGame();
        if (_fault != null || State.Status != GameStatus.InProgress || State.ActivePlayerId is not { } active || !State.Players.ContainsKey(active)) return [];
        return Engine.FirstTurnLimits.For(_ruleset.Turn, State.TurnNumber, State.Player(active));
    }

    /// <summary>
    /// Every distinct way `playerId`'s Active Pokemon can pay its retreat cost right now (<see cref="EnergyAccounting.ExactPayments"/>): the canonical payment the
    /// legal-action generator names first, then the others. A client offers these so the player picks which Energy to discard; each is still checked by admission
    /// when submitted. Empty when there is no Active or it cannot pay. It does not say whether a retreat is allowed: ask <see cref="WouldAdmit"/>.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> RetreatPayments(string playerId)
    {
        RequireGame();
        if (_fault != null || !State.Players.ContainsKey(playerId) || State.Player(playerId).Active is not { } active) return [];
        var read = _ctx.Contexts.Read(State, playerId, active.InstanceId);
        return EnergyAccounting.ExactPayments(read, active, _legality.EffectiveRetreatCost(read, active));
    }
}
