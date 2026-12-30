using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>Attacking: admission, the attack's effects and damage, weakness, and the end of the attacker's turn.</summary>
internal sealed class AttackResolver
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
    private readonly ITurnFlow _turns;
    private readonly IDamageSink _damage;
    private readonly IPromotions _promotions;
    private readonly IGameEnd _end;

    public AttackResolver(IGameStateSource game, Ruleset ruleset, CardDatabase cardDB, EventBus events, IRandomProvider rng, Legality legality, AdmissionChecks admission,
        IEffectHost host, IWorkScheduler work, ITurnFlow turns, IDamageSink damage, IPromotions promotions, IGameEnd end)
    { _game = game; _ruleset = ruleset; _cardDB = cardDB; _events = events; _rng = rng; _legality = legality; _admission = admission; _host = host; _work = work; _turns = turns; _damage = damage; _promotions = promotions; _end = end; }

    private GameState State => _game.State;

    internal Refusal? AdmitAttack(AttackAction action)
    {
        if (_admission.CheckActing(action.PlayerId) is { } notActing) return notActing;
        var player = State.Player(action.PlayerId);
        if (FirstTurnLimits.BlocksAttack(_ruleset.Turn, State.TurnNumber))
            return new Refusal("The first player cannot attack on turn 1", FirstTurnLimits.NoAttack);
        if (player.Active == null) return new Refusal("No Active Pokemon to attack with");
        if (Legality.IsBlockedFromActing(player.Active)) return new Refusal("Cannot attack: Active Pokemon is Asleep or Paralyzed", "ASLEEP_OR_PARALYZED");
        if (_admission.CheckNotDenied(DenialKinds.Attack, action.PlayerId, "attack", player.Active, action.AttackId) is { } denied) return denied;

        var attackerDef = _cardDB.Get(player.Active.DefinitionKey);
        var usable = _legality.FindUsableAttack(State, player.Active, action.AttackId, action.FromCardKey);
        if (usable == null) return new Refusal("Unknown attack");
        var attack = usable.Value.Attack;
        if (_admission.CheckEnergyCost(player.Active, attack) is { } noEnergy) return noEnergy;
        if (_admission.CheckEffectsSatisfiable(player.Active.InstanceId, player.PlayerId, attack.Effects) is { } unsatisfiable) return unsatisfiable;

        if (State.OpponentOf(action.PlayerId).Active == null) return new Refusal("Opponent has no Active Pokemon");
        return null;
    }

    internal void ApplyAttack(AttackAction action)
    {
        var player = State.Player(action.PlayerId);
        var attackDenial = _legality.DenialFor(State, DenialKinds.Attack, action.PlayerId, player.Active, action.AttackId); // admitted, so not blocked; read again for its gates
        string printedOn = action.FromCardKey ?? player.Active!.DefinitionKey; // the card this attack is printed on (not the Pokemon's own card for a granted attack)
        var attack = _legality.FindUsableAttack(State, player.Active!, action.AttackId, action.FromCardKey)!.Value.Attack;
        var opponent = State.OpponentOf(action.PlayerId);

        State.Phase = TurnPhase.Attack;
        _events.Emit(new AttackDeclared(PlayerId: action.PlayerId, AttackId: action.AttackId, AttackerInstanceId: player.Active!.InstanceId, FromCardKey: action.FromCardKey));

        // Confused: flip a coin before attacking; tails means the attack fails
        // outright (no damage, no effects) but the turn still ends normally.
        if (player.Active.StatusConditions.Contains(StatusCondition.Confused))
        {
            bool succeeds = _rng.Chance(_ruleset.StatusConditions.ConfusionSuccessChance);
            _events.Emit(new ConfusionCheck(PlayerId: action.PlayerId, Succeeded: succeeds));
            if (!succeeds)
            {
                _events.Emit(new AttackFailedConfusion(PlayerId: action.PlayerId));
                _turns.ScheduleEndTurn(action.PlayerId);
                return;
            }
        }

        // Gated denials (Weezing's Smokescreen): the attack may be tried, but a coin is flipped at this moment and tails stops it - outright,
        // like Confusion (no damage, no effects) while the turn still ends. One flip per gate; any tails stops the attack.
        foreach (var gate in attackDenial.Gates)
        {
            bool heads = _rng.Chance(_ruleset.CoinHeadsChance);
            _events.Emit(new AttackGateCheck(PlayerId: action.PlayerId, Gate: gate.Camel(), Succeeded: heads));
            if (heads) continue;
            _events.Emit(new AttackFailedDenial(PlayerId: action.PlayerId));
            _turns.ScheduleEndTurn(action.PlayerId);
            return;
        }

        // The attack HAPPENS: only now is it "used" - for "the first time this Pokemon has used an attack" and "if this Pokemon used <attack> during your last turn".
        // An attack that failed on the Confusion coin or a gate's coin did not happen, so it earns no such bonus next turn.
        player.Active.AttacksUsed++;
        var useKey = attack.Name.English.ToLowerInvariant();
        if (!player.AttackUseTurns.TryGetValue(useKey, out var useTurns)) player.AttackUseTurns[useKey] = useTurns = new();
        useTurns.Add(State.TurnNumber);

        // The attack runs as frames: its BeforeDamage effects (which may pause), then AttackDealDamage, then its AfterDamage effects, then the end of the turn.
        _work.Defer(new EffectsFrame(
            new EffectListRef(EffectListKind.AttackBeforeDamage, printedOn, attack.Id), 0,
            new FollowUp(FollowUpKind.AttackDealDamage), ResolutionSnapshot.Of(AttackContext(player.Active, opponent, attack, action.FromCardKey, action.Choice))));
        // Below all of them: runs once everything the attack set in motion is over. While it waits, a Pokemon that is Knocked Out is not replaced yet.
        _work.Defer(new AttackOverFrame(action.PlayerId));
    }

    /// <summary>What an attack by `attacker` on `opponent`'s Active Pokemon is resolved with: that Pokemon pinned as the Defending Pokemon, and the Weakness it has to the attacker right now.</summary>
    private ResolutionContext AttackContext(CardInstance attacker, PlayerState opponent, AttackDefinition attack, string? fromCardKey, ChoiceData? choice)
    {
        string playerId = attacker.OwnerId;
        var attackerDef = _cardDB.Get(attacker.DefinitionKey);
        var defenderDef = _cardDB.Get(opponent.Active!.DefinitionKey);
        // Weakness is a flat bonus that applies AT MOST ONCE per attack, to whichever mechanism actually
        // deals damage to the opponent's Active - the attack's own base damage below, or (see
        // DamageEffects.Damage) an effect later in this attack that happens to land on that same
        // Pokemon, as with Blitzle's chosen-target hit. Pin the InstanceId now (not "whoever is opponent's
        // Active" later) so a mid-attack switch can't retarget it - same "instance, not slot" idiom
        // DamageModifier's `binding: instance` uses.
        var defenderMon = defenderDef.InPlayPokemon!;
        // "isn't affected by Weakness" (Hitmonchan ex, Ledian line) and "this Pokemon has no Weakness" (Steelix, a denial tag on the defender) both leave no bonus to apply.
        bool weak = defenderMon.Weakness != null && attackerDef.InPlayPokemon!.Types.Contains(defenderMon.Weakness)
            && !attack.IgnoresWeakness && !attack.IgnoresOpposingEffects
            && !Denials.Check(new ResolutionContext { State = State, CardDB = _cardDB, Events = _events, Rng = _rng, Engine = _host, ActingPlayerId = playerId, SourceInstanceId = attacker.InstanceId }, DenialKinds.Weakness, opponent.Active).Blocked;
        var weaknessBonus = weak ? new WeaknessBonus { TargetInstanceId = opponent.Active.InstanceId, Amount = _ruleset.Weakness.DefaultValue } : null;

        var ctx = new ResolutionContext
        {
            State = State,
            CardDB = _cardDB,
            Events = _events,
            Rng = _rng,
            Engine = _host,
            ActingPlayerId = playerId,
            SourceInstanceId = attacker.InstanceId,
            Choice = choice ?? ChoiceData.Empty,
            CurrentAttackCost = attack.Cost,
            CurrentAttackId = attack.Id,
            CurrentAttackCardKey = fromCardKey,
            DeclaredOrigin = EffectOrigin.Attack,
            AttackWeakness = weaknessBonus,
        };
        ctx.Outcome.PinnedDefenderId = opponent.Active.InstanceId;
        ctx.Outcome.PinnedDefenderOwnerId = opponent.PlayerId;

        // How an attack is resolved is decided by each effect's registered PHASE (EffectRegistry), never by its name:
        //   PreDamage   - run first (and, like everything else, may pause for a choice); may change whether damage is dealt at all (Moltres: "if tails,
        //                 this attack does nothing"). By the time an Immediate effect runs, a lethal hit may already have caused a knockout, far too late to undo.
        //                 An effect whose result a DamageBonus reads (`ref`) is pulled forward too - see AttackPlan.
        //   DamageBonus - folded into the attack's damage total, applied as ONE hit (Alakazam's +30/Energy, Blastoise's +60). Applied as
        //                 a second hit, a base that is already lethal would knock the target out before the bonus was ever computed.
        //   Immediate   - everything else, in authored order, after the base damage.
        return ctx;
    }

    /// <summary>
    /// Everything the attack does is over, knockouts included. If it decided the game, that is the end of it; otherwise Knocked Out Active Pokemon are replaced and then the turn ends -
    /// after the second use, for an attack that is used twice in a row.
    /// </summary>
    internal void OnAttackOver(AttackOverFrame frame)
    {
        string playerId = frame.PlayerId;
        if (_end.SettleGameEnd()) return;
        if (_promotions.PromoteAfterAttack(playerId)) { _work.Defer(frame); return; } // someone is choosing: the turn ends after the answer
        // An attack used twice in a row: the second use follows the replacements, if the Pokemon is still in the Active Spot to make it.
        if (frame.Then is { } second && State.Player(playerId).Active?.InstanceId == second.AttackerId && State.OpponentOf(playerId).Active != null)
        {
            _work.Defer(second);
            _work.Defer(new AttackOverFrame(playerId));
            return;
        }
        _turns.ScheduleEndTurn(playerId);
    }

    /// <summary>
    /// The follow-up of the attack's own effects. The turn ends in <see cref="OnAttackOver"/>; only an attack resumed from a save made before that frame existed has none waiting, and ends its turn here.
    /// </summary>
    internal void AttackEnded(ResolutionContext ctx)
    {
        int waiting = State.Continuations.Frames.FindLastIndex(f => f is AttackOverFrame);
        if (waiting >= 0 && ctx.Outcome.RepeatDamage is { } damage)
        {
            string attackId = ctx.Outcome.CopiedAttackId ?? ctx.CurrentAttackId!;
            string? fromCardKey = ctx.Outcome.CopiedFromKey ?? ctx.CurrentAttackCardKey;
            State.Continuations.Frames[waiting] = new AttackOverFrame(ctx.ActingPlayerId, new SecondAttackFrame(ctx.ActingPlayerId, ctx.SourceInstanceId!, attackId, fromCardKey, damage));
        }
        if (waiting >= 0) return;
        if (!_end.SettleGameEnd()) _turns.ScheduleEndTurn(ctx.ActingPlayerId);
    }

    /// <summary>
    /// The second use of an attack that is used twice in a row (RepeatAttack): an attack of its own against the opponent's Active Pokemon of now, so its Weakness, the damage modifiers and that
    /// Pokemon's Reactions all apply again. It costs nothing and flips no Confusion or gate coin: those were settled when the attack was declared.
    /// </summary>
    internal void RunSecondAttack(SecondAttackFrame second)
    {
        var opponent = State.OpponentOf(second.PlayerId);
        if (State.Player(second.PlayerId).Active is not { } attacker || attacker.InstanceId != second.AttackerId || opponent.Active is not { } defender) return;
        var attack = _cardDB.Get(second.FromCardKey ?? attacker.DefinitionKey).InPlayPokemon!.Attacks.First(a => a.Id == second.AttackId);
        _events.Emit(new AttackDeclared(PlayerId: second.PlayerId, AttackId: second.AttackId, AttackerInstanceId: attacker.InstanceId, FromCardKey: second.FromCardKey));
        var (damage, weakness) = AttackDamage.ApplyDetailed(AttackContext(attacker, opponent, attack, second.FromCardKey, null), defender, second.Damage);
        if (damage > 0) _damage.ApplyDamage(opponent.PlayerId, defender.InstanceId, damage, attacker.InstanceId, fromAttack: true, reason: DamageReason.Attack, weaknessBonus: weakness);
    }

    /// <summary>
    /// Runs once everything that must precede the damage has finished - which may be after a pause for a choice. One pipeline for weakness,
    /// outgoing/incoming modifiers (stored, team, or passive) and immunity - the same AttackDamage.Apply an attack's `Damage` effects use. A voided
    /// attack (PreDamage effect) deals nothing: Apply returns 0 without consuming weakness. Then the attack's after-damage effects and the end of the
    /// turn are scheduled. A Pokemon this damage Knocked Out is replaced only when all of that is over (OnAttackOver).
    /// </summary>
    internal void AttackDealDamage(ResolutionContext c, EffectListRef attackRef)
    {
        if (State.Status == GameStatus.Finished) return; // the attack's damage step does not happen after the game was won
        if (c.Outcome.CopiedAttackId != null) attackRef = attackRef with { DefinitionKey = c.Outcome.CopiedFromKey!, Id = c.Outcome.CopiedAttackId }; // "use it as this attack": the copied attack's damage and bonuses
        var attack = attackRef.Attack(_cardDB);
        var plan = attackRef.Plan(_cardDB);
        // The hit lands on the Pokemon that was the Defending Pokemon when the attack was declared, and is credited to the Pokemon that attacked - not on
        // whoever is Active now. A before-damage effect may have moved either (a Switch, a knockout); damage never follows the Active spot.
        var opponent = State.Player(c.Outcome.PinnedDefenderOwnerId ?? State.OpponentOf(c.ActingPlayerId).PlayerId);
        var defender = opponent.OnBoard(c.Outcome.PinnedDefenderId);
        string attackerId = c.SourceInstanceId!;

        int damage = 0;
        bool knockedOut = false;
        if (defender != null)
        {
            damage = attack.Damage ?? 0;
            foreach (var be in plan.DamageBonuses) damage += _cardDB.Registries.Effects.DamageBonusOf(c, be, attack.Cost);
            int weakness;
            (damage, weakness) = AttackDamage.ApplyDetailed(c, defender, damage);
            if (damage > 0) knockedOut = _damage.ApplyDamage(opponent.PlayerId, defender.InstanceId, damage, attackerId, fromAttack: true, reason: DamageReason.Attack, weaknessBonus: weakness);
        }

        // What the damage step did, for the effects that follow: `attackDamage` (Kabutops heals that much) and `defenderKnockedOut` (Rampardos).
        c.Outcome.DamageDealtYet = true; c.Outcome.DamageDealt = damage; c.Outcome.DefenderInstanceId = defender?.InstanceId ?? c.Outcome.PinnedDefenderId; c.Outcome.DefenderKnockedOut = knockedOut;
        c.Results[Reactions.AttackDamageId] = new ResolvedResult { Count = damage };

        // The hit may have won the game on points: nothing else of this attack happens, and the turn does not end.
        if (State.Status == GameStatus.Finished) return;

        _work.Defer(new EffectsFrame(
            attackRef with { Kind = EffectListKind.AttackAfterDamage }, 0,
            new FollowUp(FollowUpKind.AttackEndTurn), ResolutionSnapshot.Of(c)));
    }
}
