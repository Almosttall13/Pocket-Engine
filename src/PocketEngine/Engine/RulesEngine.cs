using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>Per-player deck configuration used to build a starting deck.</summary>
public sealed record DeckListEntry(string Key, int Count);

/// <summary>Per-player setup configuration for RulesEngine.StartGame.</summary>
public sealed record PlayerSetup(string PlayerId, List<string> EnergyTypes, List<DeckListEntry> DeckList);

/// <summary>
/// RulesEngine is the single authority for legal actions and state transitions. It is intentionally headless: it has no idea whether it's being driven by a
/// human via a UI, an AI agent, a network message from an opponent, or a replay file re-feeding a recorded action log. All three just call PerformAction().
///
/// It is the FACADE of a handful of parts that share one <see cref="EngineContext"/>:
///   <see cref="Legality"/> / <see cref="ActionGenerator"/>  what is legal (one set of predicates, used for admission and for offering actions)
///   <see cref="AdmissionChecks"/>                             the Assert* helpers that turn a Legality answer into a refusal
///   <see cref="EffectRuntime"/>                               pausing and resuming: Defer / Suspend / Drain and the frame handlers
///   <see cref="KnockoutResolver"/>                            damage, knockouts, points, promotion
///   <see cref="GameEndResolver"/>                              the end of the game, including a draw and the empty-deck loss
///   <see cref="TurnManager"/>                                 turn start / end and the Pokemon Checkup
///   <see cref="AttackResolver"/>                              attacking
///   <see cref="ChoiceManager"/>                               raising and answering pending choices
/// What stays here: PerformAction (admission, then resolution), the Admit / Resolve dispatch, setup, the hand actions and retreat, invariants and save / load.
/// </summary>
public sealed partial class RulesEngine : IActionGenerator, IEffectHost
{
    private readonly Ruleset _ruleset;

    private readonly CardDatabase _cardDB;

    private readonly EventBus _events;

    private readonly IRandomProvider _rng;

    private readonly Legality _legality;

    private readonly ActionGenerator _generator;

    /// <summary>What the engine's parts share (see <see cref="EngineContext"/>); the current game lives here too.</summary>
    private readonly EngineContext _ctx;

    /// <summary>
    /// The live, mutable game. Deliberately not public: a client holding it could change the game without going through <see cref="PerformAction"/> - past admission,
    /// faults and invariants - and would see every hidden card. The outside world gets <see cref="ViewFor"/>; tests and tools in this assembly's friends use this.
    /// </summary>
    internal GameState State { get => _ctx.State; private set => _ctx.State = value; }

    /// <summary>Every action the generator would consider for this player, before admission filters it (for the parity sweep: generated == candidates that are admitted).</summary>
    internal IEnumerable<PlayerAction> CandidateActions(string playerId) => _generator.Candidates(playerId);

    /// <summary>The engine's parts, for tests that drive one of them directly.</summary>
    internal EngineContext Parts => _ctx;

    /// <summary>
    /// A read-only snapshot of the game as `viewerId` may see it (see <see cref="GameView"/>): their own hand but not the opponent's, no deck contents, an opening board
    /// hidden until both are placed. Pass null for the whole table - for the host, tests and replays, never for a player. Cheap enough to ask for after every action.
    /// </summary>
    public GameView ViewFor(string? viewerId) { RequireGame(); return GameView.Of(State, viewerId, BoardValuesNow()) with { TurnLimits = FirstTurnLimits() }; }

    /// <summary><see cref="ViewFor"/> for the simulated games of a search, whose player reads only some of it: it hides the same things, and leaves out what <see cref="GameView.PlainOf"/> says.</summary>
    internal GameView PlainViewFor(string viewerId) { RequireGame(); return GameView.PlainOf(State, viewerId); }

    /// <summary>True once <see cref="StartGame"/> or <see cref="Load"/> has given the engine a game.</summary>
    public bool HasGame => _ctx.State != null;

    /// <summary>The calls that read or change "the game" mean something only once there is one. Said plainly, instead of as a NullReferenceException from inside the engine.</summary>
    private void RequireGame([System.Runtime.CompilerServices.CallerMemberName] string what = "")
    {
        RequireNotChangedElsewhere(what);
        if (_ctx.State == null) throw new InvalidOperationException("There is no game yet: call StartGame (or Load a save) first.");
    }

    public RulesEngine(Ruleset ruleset, CardDatabase cardDB, EventBus events, IRandomProvider rng)
    {
        _ruleset = ruleset;
        _cardDB = cardDB;
        _events = events;
        _rng = rng;
        _ctx = new EngineContext(this, ruleset, cardDB, events, rng);
                _legality = _ctx.Legality;
        _generator = new ActionGenerator(_ctx.Game, ruleset, cardDB, _legality, Admit);
    }

    // ---- What the effect code asks of the engine (IEffectHost, explicit so the engine's public surface is the action boundary). Each is the same-named member of the part that does the work. ----

    int IEffectHost.ToolsPerPokemon => _ruleset.Board.EffectiveToolsPerPokemon;
    void IEffectHost.EvolveInPlace(CardInstance target, CardInstance evolution, bool fromEffect)
    {
        var previous = _cardDB.Get(target.DefinitionKey);
        // The evolution card replaces the pre-evolution's definition in place; the pre-evolution form is not discarded, it's simply "underneath" the new card.
        target.Evolve(evolution);
        target.TurnEvolved = State.TurnNumber;
        if (_ruleset.StatusConditions.ClearOnEvolve) target.ClearStatuses();
        _events.Emit(new PokemonEvolved(PlayerId: target.OwnerId, InstanceId: target.InstanceId, PreviousDefinitionKey: previous.Key, NewDefinitionKey: evolution.DefinitionKey, FromEffect: fromEffect ? true : null));
        // The evolved Pokemon starts free of every effect that was on it ("can't attack during your next turn", "takes +30 damage", "retreats for 1 less", ...).
        // Only its own: effects on any other Pokemon, the opponent's included, stay.
        Announce(target, target.EndEffects(State.TurnNumber));
    }

    private void Announce(CardInstance pokemon, int effectsEnded)
    {
        if (effectsEnded > 0) _events.Emit(new EffectsEnded(PlayerId: pokemon.OwnerId, InstanceId: pokemon.InstanceId, Count: effectsEnded));
    }
    bool IEffectHost.CanEvolveNow(CardInstance target, PlayerState owner) => _legality.CanEvolveNow(target, owner, State.TurnNumber, State);
    int IEffectHost.BenchCapacity => _ruleset.Board.BenchSize;
    int? IEffectHost.HandLimit => _ruleset.HandLimit;
    bool IEffectHost.RentalsLeaveHandToDiscard => _ruleset.RentalsLeaveHandToDiscard;
    bool IEffectHost.EnergyPreviewEnabled => _ruleset.Turn.EnergyPreview;
    int IEffectHost.PointsToWin => _ruleset.Win.PointsToWin;
    double IEffectHost.CoinHeadsChance => _ruleset.CoinHeadsChance;
    bool IEffectHost.ApplyDamage(string playerId, string instanceId, int amount, string? sourceInstanceId, bool fromAttack, DamageReason reason, int weaknessBonus) => _ctx.Knockouts.ApplyDamage(playerId, instanceId, amount, sourceInstanceId, fromAttack, reason, weaknessBonus);
    bool IEffectHost.InNestedEffects => _ctx.Knockouts.InNestedEffects;
    void IEffectHost.BeginNestedEffects() => _ctx.Knockouts.BeginNestedEffects();
    void IEffectHost.EndNestedEffects(bool completed) => _ctx.Knockouts.EndNestedEffects(completed);
    void IEffectHost.RecheckKnockout(string playerId, string instanceId) => _ctx.Knockouts.RecheckKnockout(playerId, instanceId);
    void IEffectHost.RecheckAllKnockouts() => _ctx.Knockouts.RecheckAllKnockouts();
    void IEffectHost.DrawCard(string playerId) => _ctx.Turns.DrawCard(playerId);

    /// <summary>Next deterministic PendingChoice.ContextId ("choice-1", ...). The counter lives on the GameState.</summary>
    string IEffectHost.NextChoiceContextId() => _ctx.Choices.NextChoiceContextId();
    bool IEffectHost.ReturnPokemonFromBoard(string playerId, string instanceId, bool toDeck) => _ctx.Knockouts.ReturnPokemonFromBoard(playerId, instanceId, toDeck);
    void IEffectHost.RemovePokemonFromBoard(string playerId, string instanceId, bool awardPointToOpponent) => _ctx.Knockouts.RemovePokemonFromBoard(playerId, instanceId, awardPointToOpponent);

    /// <summary>What is legal for `playerId` in `state` right now (see <see cref="ActionGenerator"/>). Reads only; everything it returns passes admission.</summary>
    public IReadOnlyList<PlayerAction> GenerateLegalActions(string playerId)
    {
        RequireGame();
        return _fault != null ? Array.Empty<PlayerAction>() : _generator.GenerateLegalActions(playerId);
    }

    /// <summary>What `playerId` might do on their turn, before admission: everything legal is in it, in the order <see cref="GenerateLegalActions(string)"/> lists it, among things that are not. For a playout,
    /// which tries the action it likes best and only goes on to the next when the engine refuses it, instead of asking about every one first. Empty when it is not their turn to act.</summary>
    internal IReadOnlyList<PlayerAction> TurnCandidates(string playerId)
    {
        RequireGame();
        return _fault != null || State.Status != GameStatus.InProgress || State.PendingChoice != null || State.ActivePlayerId != playerId || State.Phase != TurnPhase.Action
            ? Array.Empty<PlayerAction>() : _generator.Candidates(playerId).ToList();
    }

    /// <summary>For code in this assembly's friends (tests) that holds the game it is asking about: it must be the engine's current one - the generator reads no other.</summary>
    internal IReadOnlyList<PlayerAction> GenerateLegalActions(GameState state, string playerId) =>
        ReferenceEquals(state, State) ? GenerateLegalActions(playerId) : throw new ArgumentException("The legal actions of a game other than the engine's current one cannot be generated", nameof(state));

    /// <summary>
    /// Switches the engine's DIAGNOSTICS on: after setup and after EVERY action the state is checked against <see cref="GameInvariants"/> (and the card-count
    /// history), a refused action is audited to prove admission changed nothing (<see cref="RefusalAudit"/>), and an <see cref="InvariantViolation"/> is thrown
    /// the moment something is wrong - at the action that broke it, not many turns later. Off by default; tests, the CLI and the harnesses turn it on.
    /// <para>
    /// It is NOT a correctness setting. Turning it off removes only these after-the-fact checks. It never changes which actions are legal, what an action does, the
    /// events or the random numbers, and it does not weaken any check on outside data: StartGame still validates decks and setup, Load still vets a save (compatibility,
    /// soundness, card register) and refuses an unsound one, and the refusal / fault contract (<see cref="RuleViolation"/> only before anything changes, anything
    /// later an <see cref="EngineFault"/>) is enforced either way. A game played with it on and with it off is identical, move for move.
    /// </para>
    /// </summary>
    public bool VerifyInvariants { get; set; }

    private InvariantMonitor _monitor = new();

    /// <summary>
    /// Whether <see cref="DeckRules.Scenario"/> games may be started or loaded. Off by default: scenarios are hand-built situations for tests and tools, and a
    /// production engine (the CLI, a server) must never be talked into one.
    /// </summary>
    public bool AllowScenarios { get; set; }

    /// <summary>Starts the card-count history afresh from the current state AND re-reads every player's card register from the cards on the table (so conjured cards are legitimate from here on). Call it after changing the game from OUTSIDE the engine (a test conjuring a card into a hand); the engine itself never needs it.</summary>
    public void RebaselineInvariants()
    {
        RequireGame();
        if (!State.Scenario) throw new InvalidOperationException("RebaselineInvariants re-reads the card register from the table, which only a scenario game (DeckRules.Scenario) may do: in a real game the register is what the decks said, and the table must match it.");
        _monitor.Reset();
        // The cards on the table become the game's cards: each player's register is re-read from what they have (a test conjured, removed or replaced some).
        // (a rental made in the game is not one of the cards they brought; neither is a card they took from the opponent, and a card they gave away still is: the opponent's `TakenCards` has its CardRef)
        foreach (var p in State.Players.Values)
        {
            var takenIds = (p.TakenCards ?? new()).Select(t => t.InstanceId).ToHashSet(StringComparer.Ordinal);
            var gave = State.OpponentOf(p.PlayerId).TakenCards?.Where(t => p.GivenAwayCardIds?.Contains(t.InstanceId) == true) ?? Enumerable.Empty<CardRef>();
            p.CardRegister = GameInvariants.CardsOf(State, p.PlayerId).Where(c => !p.IsRental(c.InstanceId) && !takenIds.Contains(c.InstanceId)).Concat(gave).ToList();
        }
        // ... and so are the points: whatever a scenario's author set is what the opponents were given.
        foreach (var p in State.Players.Values) p.PointsConceded = State.OpponentOf(p.PlayerId).Points;
    }

    /// <summary>The problems with the current state, empty when it is sound. Always available, whatever <see cref="VerifyInvariants"/> says.</summary>
    public IReadOnlyList<string> CheckInvariants() { RequireGame(); return GameInvariants.Check(State, _cardDB, _ruleset, MaxHpOf); }

    private int MaxHpOf(CardInstance mon) => Modifiers.MaxHp(_ctx.Contexts.Read(State, mon.OwnerId, mon.InstanceId), mon);

    /// <summary>
    /// What a view shows about each Pokemon in play: its maximum HP, Retreat Cost and each printed attack's cost and damage, asked of the same code the rules use
    /// (<see cref="Modifiers.MaxHp"/>, <see cref="Modifiers.EffectiveRetreatCost"/>, <see cref="EnergyAccounting.AttackCosts"/>, the attacker's outgoing-damage channel), so a card face
    /// cannot disagree with what retreating or attacking would do. A view is built after every action, so a channel nothing on the board (or the Stadium) can feed, and no stored
    /// tag touches, is read as printed without scanning the board for it.
    /// </summary>
    private Func<CardInstance, BoardValues> BoardValuesNow()
    {
        ulong fed = 0;
        foreach (var player in State.Players.Values)
            foreach (var holder in player.AllBoardPokemon())
            {
                fed |= _cardDB.StandingChannels(holder.DefinitionKey);
                foreach (var tool in holder.AttachedTools) if (_cardDB.Has(tool.DefinitionKey)) fed |= _cardDB.StandingChannels(tool.DefinitionKey);
            }
        if (State.StadiumInPlay is { } stadium && _cardDB.Has(stadium.DefinitionKey)) fed |= _cardDB.StandingChannels(stadium.DefinitionKey);
        bool Fed(ModifierChannel channel) => (fed & (1UL << (int)channel)) != 0;
        bool retreatFed = Fed(ModifierChannel.RetreatCost), costFed = Fed(ModifierChannel.AttackCost), damageFed = Fed(ModifierChannel.OutgoingDamage);

        return mon =>
        {
            var read = _ctx.Contexts.Read(State, mon.OwnerId, mon.InstanceId);
            var printed = _cardDB.Get(mon.DefinitionKey).InPlayPokemon;
            if (printed == null) return new(Modifiers.MaxHp(read, mon), 0, Array.Empty<AttackValuesView>());
            var owner = State.Player(mon.OwnerId);
            bool costTagged = costFed || mon.AttackCostModifiers.Count > 0 || owner.TeamAttackCostModifiers.Count > 0;
            bool damageTagged = damageFed || mon.OutgoingDamageModifiers.Count > 0 || owner.TeamOutgoingDamageModifiers.Count > 0;
            // Its own attacks, then those a standing effect lets it use from the cards it evolved from (the same list admission and the generator read).
            var usable = mon.Under.Count == 0 ? printed.Attacks.Select(a => new Legality.UsableAttack(mon.DefinitionKey, a, false)).ToList() : _legality.UsableAttacks(State, mon);
            var attacks = new AttackValuesView[usable.Count];
            for (int i = 0; i < attacks.Length; i++)
            {
                var attack = usable[i].Attack;
                // Several ways to pay (an alternate cost whose condition holds): the cheapest, the first of equals, which is the printed cost when nothing changes it.
                var cost = costTagged || attack.AlternateCosts != null ? EnergyAccounting.AttackCosts(read, mon, attack).MinBy(option => option.Count) ?? attack.Cost : attack.Cost;
                int? damage = attack.Damage;
                // As AttackDamage.Apply: the attacker's own bonuses apply only to an attack that really does damage, read with this attack in progress so a tag naming it counts.
                if (damage is > 0 && damageTagged)
                    damage = Math.Max(0, damage.Value + Modifiers.Sum(read with { CurrentAttackId = attack.Id, CurrentAttackCardKey = usable[i].Granted ? usable[i].CardKey : null, CurrentAttackCost = attack.Cost }, mon, ModifierChannel.OutgoingDamage));
                attacks[i] = new AttackValuesView(attack.Id, cost.Select(EnergyTypes.Parse).ToArray(), damage) { FromCardKey = usable[i].Granted ? usable[i].CardKey : null };
            }
            int retreat = retreatFed || mon.RetreatCostModifiers.Count > 0 ? Modifiers.EffectiveRetreatCost(read, mon, printed) : Math.Max(0, printed.RetreatCost);
            return new(Modifiers.MaxHp(read, mon), retreat, attacks);
        };
    }

    /// <summary>
    /// The maximum HP of a Pokemon on the board right now, with every standing effect applied (a Stadium's or Tool's bonus), or null if no such Pokemon is in play.
    /// For a client that shows "HP 40/70": the printed HP alone would be wrong under a Stadium, and a client must not re-derive the modifiers itself.
    /// </summary>
    public int? MaxHpInPlay(string instanceId) =>
        (HasGame ? State : throw new InvalidOperationException("There is no game yet: call StartGame (or Load a save) first.")).OnBoard(instanceId) is { } mon ? MaxHpOf(mon) : null;

    private void VerifyAfter(string what, int eventsBefore, bool history = true)
    {
        if (!VerifyInvariants) return;
        var problems = CheckInvariants().ToList();
        if (history) problems.AddRange(_monitor.Observe(State));
        if (problems.Count > 0) throw Fault(new InvariantViolation(problems, what));
    }

    /// <summary>
    /// A failed invariant check means the game is unsound, so it faults the engine exactly like a failed resolution: the violation is still thrown (callers and
    /// tests see the InvariantViolation), but no further action is accepted until a game is started or a save is loaded.
    /// </summary>
    private InvariantViolation Fault(InvariantViolation violation)
    {
        _fault = new EngineFault($"The game failed an invariant check {violation.Message}; it is unsound, so the engine refuses to continue. Load a save or start a new game.", violation);
        return violation;
    }

    /// <summary>
    /// The engine's one entry point for changing a game. Every action goes through two strictly separated phases (docs/refusal-contract.md):
    /// <list type="number">
    /// <item><b>Admission</b> (<see cref="Admit"/>): decides whether the action is legal. It reads the game and nothing else, and it is the ONLY place a
    /// <see cref="RuleViolation"/> may be raised. A refused action has therefore touched nothing.</item>
    /// <item><b>Resolution</b> (<see cref="Resolve"/>, then the frames it schedules): changes the game. It never refuses. Anything that goes wrong in it - including a
    /// RuleViolation - is a contract failure, not a refusal: it becomes an <see cref="EngineFault"/> and the engine stops accepting actions.</item>
    /// </list>
    /// That separation is enforced here, always. What <see cref="VerifyInvariants"/> adds is a DIAGNOSTIC: it checks that admission really did not change anything
    /// (<see cref="RefusalAudit"/>) and that the game is sound afterwards. Switching it off never changes what is legal or what happens.
    /// </summary>
    public StateTransition PerformAction(PlayerAction action)
    {
        RequireGame();
        RequireNotFaulted();
        Refusal? refused = null;
        StateTransition? transition = null;
        Exclusively(nameof(PerformAction), () => PerformActionNow(action, true, out transition, out refused));
        return transition ?? throw refused!.ToException();
    }

    /// <summary>
    /// <see cref="PerformAction"/> without the exception for a refusal: a refused action is an ordinary answer (<c>false</c> and the <see cref="Refusal"/>), not an error. For a search-based
    /// AI that tries many moves, a UI that wants to show "why not", and a network host that answers a bad message. Exactly the same admission and resolution as <see cref="PerformAction"/>
    /// (a refusal touches nothing; the audit and invariant checks run the same), so the two are interchangeable.
    /// <para>
    /// Only a RULE refusal is returned. Misuse (no game yet, called from an event listener) and a faulted engine still throw, because they are not a move the player can retry: an
    /// <see cref="EngineFault"/> and an <see cref="InvariantViolation"/> mean the game is unsound.
    /// </para>
    /// </summary>
    /// <param name="transition">What the action did (as <see cref="PerformAction"/> returns it) when it was accepted; null when refused.</param>
    /// <param name="refusal">Why it was refused; null when it was accepted.</param>
    public bool TryPerformAction(PlayerAction action, out StateTransition? transition, out Refusal? refusal)
    {
        RequireGame();
        RequireNotFaulted();
        Refusal? refused = null;
        StateTransition? result = null;
        bool accepted = Exclusively(nameof(TryPerformAction), () => PerformActionNow(action, true, out result, out refused));
        transition = result; refusal = refused;
        return accepted;
    }

    /// <summary><see cref="TryPerformAction"/> without the <see cref="StateTransition"/>, which costs more than most actions do: for the simulated games of a search, which read the state itself.</summary>
    internal bool TryAdvance(PlayerAction action, out Refusal? refusal)
    {
        RequireGame();
        RequireNotFaulted();
        Refusal? refused = null;
        bool accepted = Exclusively(nameof(TryAdvance), () => PerformActionNow(action, false, out _, out refused));
        refusal = refused;
        return accepted;
    }

    private void RequireNotFaulted()
    {
        if (_fault != null)
            throw new EngineFault("The engine faulted during an earlier action and its game may be half-changed; load a save or start a new game before continuing.", _fault);
    }

    /// <summary>
    /// The managed id of the thread that is changing the game (an action, StartGame, Load), 0 when none is. Event listeners run synchronously in the middle of that, so a listener that
    /// called back in would act on a half-changed game: an EndTurn accepted before the turn's draw, a Save that captures an attack half-way with nothing left to finish it. And a
    /// SECOND THREAD would see the same half-changed game: an engine is one game on one thread at a time (to search in parallel, give each thread its own <see cref="Fork"/>).
    /// </summary>
    private int _changingThread;

    /// <summary>
    /// Runs `work` as the one thing changing the game, refusing to start if something already is - on this thread (a listener calling back) or on another. The refusal is an
    /// <see cref="InvalidOperationException"/> - a misuse of the engine, not a rule - thrown at the caller; if a listener lets it escape, the action it interrupted faults, as for any
    /// listener that throws. Read-only calls (<see cref="ViewFor"/>, <see cref="WouldAdmit"/>, <see cref="GenerateLegalActions(string)"/>) stay allowed from a listener, but not from
    /// another thread while the game is changing (<see cref="RequireGame"/>).
    /// </summary>
    private T Exclusively<T>(string what, Func<T> work)
    {
        int me = Environment.CurrentManagedThreadId;
        int owner = Interlocked.CompareExchange(ref _changingThread, me, 0);
        if (owner == me) throw FromListener(what);
        if (owner != 0) throw OnAnotherThread(what);
        try
        {
            // Copies in progress (Fork reads the game without taking it): do not start changing what they are copying. (Fork raises its count BEFORE it looks at _changingThread and we
            // set _changingThread BEFORE we look at the count, both with full fences, so at least one of the two sees the other.)
            if (Interlocked.CompareExchange(ref _forkers, 0, 0) > 0)
                throw new InvalidOperationException($"{what} was called while another thread is copying this engine's game (Fork). A RulesEngine is one game on one thread at a time; for parallel work give each thread its own Fork() made BEFORE the game moves on.");
            return work();
        }
        finally { Volatile.Write(ref _changingThread, 0); }
    }

    /// <summary>How many <see cref="Fork"/>s are copying the game right now. Forks only READ it, so any number may run at once (a search's worker threads each forking the root); a writer waits for none.</summary>
    private int _forkers;

    private static InvalidOperationException FromListener(string what) =>
        new($"{what} was called while the engine is still carrying out an action (from an event listener?). Event listeners may read (ViewFor, WouldAdmit, GenerateLegalActions) but not act, start, save, load or fork: do that after PerformAction has returned.");

    private static InvalidOperationException OnAnotherThread(string what) =>
        new($"{what} was called while another thread is changing this engine's game. A RulesEngine is one game on one thread at a time; for parallel work (a search, rollouts) give each thread its own Fork().");

    /// <summary>A read of a game that another thread is in the middle of changing would see it half-done: refused, not allowed to return a torn picture.</summary>
    private void RequireNotChangedElsewhere(string what)
    {
        int owner = Volatile.Read(ref _changingThread);
        if (owner != 0 && owner != Environment.CurrentManagedThreadId) throw OnAnotherThread(what);
    }

    private bool PerformActionNow(PlayerAction action, bool describe, out StateTransition? transition, out Refusal? refused)
    {
        transition = null;
        int eventsBefore = _events.Count;
        // The card-count history starts at the state the FIRST action finds, so a board a test arranged by hand before acting is the baseline, not a violation.
        if (VerifyInvariants) _monitor.EnsureBaseline(State!);
        var before = VerifyInvariants ? RefusalAudit.Capture(State!, _rng, _events) : null;

        // Admission answers with a Refusal (null: legal). Anything else it throws is not a refusal but is handled like one: nothing has changed yet.
        Refusal? refusal = null; Exception? unexpected = null;
        try { refusal = Admit(action); }
        catch (Exception ex) when (ex is not EngineFault) { unexpected = ex; }
        if (refusal != null || unexpected != null)
        {
            // DIAGNOSTIC (VerifyInvariants): admission must have changed nothing, whatever it decided.
            if (before != null)
            {
                var changes = before.Differences(RefusalAudit.Capture(State!, _rng, _events));
                if (changes.Count > 0)
                {
                    var code = refusal?.Code ?? unexpected!.GetType().Name; var message = refusal?.Message ?? unexpected!.Message;
                    throw Fault(new InvariantViolation(changes.Select(c => $"{c} (admission of the action failed: {code}: {message})").ToList(),
                        $"admission of a {action.GetType().Name} by {action.PlayerId} changed the game"));
                }
            }
            if (refusal != null) VerifyAfter($"after a REFUSED {action.GetType().Name} by {action.PlayerId}", eventsBefore);
            if (unexpected != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(unexpected).Throw();
            refused = refusal;
            return false;
        }
        refused = null;

        try
        {
            Resolve(action);
            _ctx.Runtime.Drain(); // run whatever the action scheduled, up to the next pending choice (or to the end)
            if (describe) transition = BuildTransition(action, eventsBefore);
        }
        catch (EngineFault fault) { _fault = fault; throw; }
        catch (Exception ex)
        {
            _fault = new EngineFault(ex is RuleViolation
                ? $"Resolution of a {action.GetType().Name} by {action.PlayerId} raised a RuleViolation, which is only allowed before anything changes (admission): {ex.Message}"
                : $"Resolution of a {action.GetType().Name} by {action.PlayerId} failed after it had begun to change the game: {ex.Message}", ex);
            throw _fault;
        }
        VerifyAfter($"after {action.GetType().Name} by {action.PlayerId}", eventsBefore);
        _recorder?.Actions.Add(action);
        return true;
    }

    /// <summary>Set when resolution fails: the game may be half-changed, so nothing more is accepted until StartGame or Load replaces it.</summary>
    private EngineFault? _fault;

    /// <summary>Whether the engine has stopped accepting actions because resolution failed (see <see cref="EngineFault"/>).</summary>
    public bool IsFaulted => _fault != null;

    /// <summary>
    /// ADMISSION: whether the action is legal in the game as it stands. Reads only, and answers with a <see cref="Refusal"/> (null: legal) instead of throwing - the one
    /// set of checks behind <see cref="PerformAction"/> (which throws the refusal as a <see cref="RuleViolation"/>), <see cref="WouldAdmit"/> and the legal-action generator
    /// (which offers exactly the candidates this accepts). Each <c>Admit*</c> method is the complete legality check of one action; the matching <c>Apply*</c> method may
    /// assume it passed and never refuses.
    /// </summary>
    internal Refusal? Admit(PlayerAction action)
    {
        if (action is SetupPlacementAction setup) return AdmitSetupPlacement(setup);
        if (action is ConcedeAction concede) return _ctx.GameEnd.AdmitConcede(concede); // before the turn and pending-choice gates below: a player may give up at any time
        if (State.Status != GameStatus.InProgress) return new Refusal("Game is not in progress");
        if (State.PendingChoice != null && action is not SubmitChoiceAction)
            return new Refusal("Waiting for a player to answer a pending choice", "PENDING_CHOICE");

        return action switch
        {
            PlayBasicPokemonAction a => AdmitPlayBasicPokemon(a),
            EvolvePokemonAction a => AdmitEvolvePokemon(a),
            AttachEnergyAction a => AdmitAttachEnergy(a),
            PlayTrainerAction a => _ctx.Trainers.AdmitPlayTrainer(a),
            RetreatAction a => AdmitRetreat(a),
            AttackAction a => _ctx.Attacks.AdmitAttack(a),
            UseAbilityAction a => _ctx.Abilities.AdmitUseAbility(a),
            SubmitChoiceAction a => _ctx.Choices.AdmitSubmitChoice(a),
            EndTurnAction a => _ctx.Turns.AdmitEndTurn(a),
            _ => new Refusal($"Unknown action type: {action.GetType().Name}"),
        };
    }

    /// <summary>
    /// Whether the action would be admitted right now, and if not, why. Runs admission only: it reads the game and changes nothing, so asking is free. The
    /// legal-action generator is built on the same admission, so everything it returns passes this by construction.
    /// </summary>
    public bool WouldAdmit(PlayerAction action, out string? refusal)
    {
        RequireGame();
        if (_fault != null) { refusal = "the engine has faulted"; return false; }
        var why = Admit(action);
        refusal = why == null ? null : why.ToString();
        return why == null;
    }

    /// <summary>
    /// Whether `playerId` may concede right now: in setup or in progress, on either player's turn, with or without a choice pending. Concede is deliberately not in
    /// <see cref="GenerateLegalActions"/> (it is not a move an agent should weigh); a client asks this to enable its Concede button, and submits a <see cref="ConcedeAction"/>.
    /// </summary>
    public bool CanConcede(string playerId) => WouldAdmit(new ConcedeAction(playerId), out _);

    /// <summary>
    /// Why this card in `playerId`'s hand cannot be played right now, in words a client can show beside a greyed-out card ("Lana can be used only if its condition holds: You can use this card only if you have
    /// Araquanid in play."); null when it can be played. A read-only question, the same admission the legal-action generator is built on: the card is absent from <see cref="GenerateLegalActions"/> exactly when this says why.
    /// </summary>
    public string? WhyNotPlayable(string playerId, string handCardInstanceId) => WouldAdmit(new PlayTrainerAction(playerId, handCardInstanceId), out var why) ? null : why;

    /// <summary>RESOLUTION: carries out an admitted action. Never refuses (see <see cref="PerformAction"/>).</summary>
    private void Resolve(PlayerAction action)
    {
        switch (action)
        {
            case SetupPlacementAction a: ApplySetupPlacement(a); break;
            case PlayBasicPokemonAction a: ApplyPlayBasicPokemon(a); break;
            case EvolvePokemonAction a: ApplyEvolvePokemon(a); break;
            case AttachEnergyAction a: ApplyAttachEnergy(a); break;
            case PlayTrainerAction a: _ctx.Trainers.ApplyPlayTrainer(a); break;
            case RetreatAction a: ApplyRetreat(a); break;
            case AttackAction a: _ctx.Attacks.ApplyAttack(a); break;
            case UseAbilityAction a: _ctx.Abilities.ApplyUseAbility(a); break;
            case SubmitChoiceAction a: _ctx.Choices.ApplySubmitChoice(a); break;
            case EndTurnAction a: _ctx.Turns.ScheduleEndTurn(a.PlayerId); break;
            case ConcedeAction a: _ctx.GameEnd.Concede(a.PlayerId); break;
            default: throw new InvalidOperationException($"Admitted an action Resolve does not know: {action.GetType().Name}");
        }
    }

    /// <summary>Bundles the just-performed action with the resulting state and the slice of the event log it produced.</summary>
    private StateTransition BuildTransition(PlayerAction action, int eventsBefore) => new()
    {
        Action = action,
        // The acting player's own view of the result and of what it produced: what a server may send back to the submitter as-is. Everyone else's view is ViewFor / GetLogFor.
        ResultingState = GameView.Of(State, action.PlayerId, BoardValuesNow()),
        Events = _events.GetLogSince(eventsBefore).Select(e => e.ProjectFor(action.PlayerId)).ToList(),
        IsPaused = State.PendingChoice != null,
    };
}
