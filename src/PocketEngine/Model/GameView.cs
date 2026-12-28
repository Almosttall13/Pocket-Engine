using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Targeting;

namespace PocketEngine.Model;

// A READ-ONLY, point-in-time picture of a game, built for one viewer. This is what the engine shows the outside world: the live GameState is never handed out
// (it is mutable, and anything holding it could change the game without going through PerformAction, its faults and its invariants). A view is a snapshot - later
// moves do not change it - and it contains only what its viewer may know: a player's own hand, but only the SIZE of the opponent's; no deck contents or order for
// anyone; an opening board stays hidden from the opponent until both players have placed it. Ask for one with RulesEngine.ViewFor.

/// <summary>A card as it can be seen: what it is, who owns it, and what is on it. Cards face down (an opponent's hand, a deck) are never shown as one of these.</summary>
public sealed record CardView(
    string InstanceId, string DefinitionKey, string OwnerId, int Damage,
    IReadOnlyList<EnergyType> AttachedEnergy, IReadOnlyList<string> AttachedTools, IReadOnlyList<StatusCondition> StatusConditions,
    IReadOnlyList<string> Under)
{
    public int? MaxHp { get; init; }
    /// <summary>For a Pokemon in play: the Retreat Cost the rules would charge right now, with Tools, Abilities, Stadiums and timed effects applied (X Speed, Leaf Cape); null off the board.</summary>
    public int? RetreatCost { get; init; }
    /// <summary>
    /// For a Pokemon in play: each attack it may declare as the rules see it right now (see <see cref="AttackValuesView"/>): those printed on its card in printed
    /// order, then any it may use from the cards it evolved from (Celebi's Time Recall, Memory Light), each with <see cref="AttackValuesView.FromCardKey"/> set; empty off the board.
    /// </summary>
    public IReadOnlyList<AttackValuesView> Attacks { get; init; } = Array.Empty<AttackValuesView>();
    public IReadOnlyList<StandingEffectView> StandingEffects { get; init; } = Array.Empty<StandingEffectView>();
}

/// <summary>
/// One printed attack of a Pokemon in play, with the values the rules would use right now. `Cost` is the Energy it asks for after every cost change (Abomasnow's "1 less [C]",
/// Barry, a condition that lets it be paid another way - the cheapest way it may be paid). `Damage` is its printed damage plus what the attacker's own side adds to it (Giovanni,
/// a Tool, a Stadium, "+X during your next turn"), before anything about the defender (Weakness, reductions); null when the card prints no damage (damage computed by effects).
/// </summary>
public sealed record AttackValuesView(string AttackId, IReadOnlyList<EnergyType> Cost, int? Damage)
{
    /// <summary>
    /// The card the attack is printed on when it is not the Pokemon's own: a form it evolved from, whose attacks a standing effect lets it use (Celebi's Time Recall,
    /// Memory Light). Declare it with this key as <see cref="Actions.AttackAction.FromCardKey"/>. Null for an attack printed on the Pokemon's own card.
    /// </summary>
    public string? FromCardKey { get; init; }
}

/// <summary>What the rules say about a Pokemon in play right now, for a view: computed by the engine, so a client never re-derives modifiers.</summary>
internal sealed record BoardValues(int MaxHp, int RetreatCost, IReadOnlyList<AttackValuesView> Attacks);

/// <summary>A public summary of an effect in force or scheduled for a later turn.</summary>
public sealed record StandingEffectView(string Name, int? Amount, int? Turn, bool Conditional = false, string? Detail = null);

/// <summary>One player as a viewer sees them. <see cref="Hand"/> is the cards themselves for the player's own view and empty for anyone else's (see <see cref="HandCount"/>); <see cref="Deck"/> is empty in every player's view - only the whole-table view (viewer null) lists it.</summary>
public sealed record PlayerView(
    string PlayerId, IReadOnlyList<EnergyType> EnergyTypes, int Points,
    CardView? Active, IReadOnlyList<CardView> Bench,
    IReadOnlyList<CardView> Hand, int HandCount, int DeckCount,
    IReadOnlyList<CardView> Discard, IReadOnlyList<EnergyType> EnergyDiscard,
    EnergyType? NextEnergy, bool SetupReady,
    IReadOnlyList<CardView> Deck)
{
    public IReadOnlyList<EnergyType> QueuedEnergy { get; init; } = Array.Empty<EnergyType>();
    /// <summary>The type this player's Energy Zone will generate at the start of their next turn (ruleset `turn.energyPreview`); null when the rule is off. Public: both players see both.</summary>
    public EnergyType? EnergyPreview { get; init; }
    public IReadOnlyList<StandingEffectView> StandingEffects { get; init; } = Array.Empty<StandingEffectView>();

    private readonly IReadOnlyList<int>? _benchSlots;
    /// <summary>
    /// The Bench slot of each card in <see cref="Bench"/>, in the same order and counted from 0 (see <see cref="BenchSlots"/>): the Bench keeps its gaps, so the third
    /// Pokemon may be in slot 4. A view built without them, or whose <see cref="Bench"/> was replaced without them (a hand-made one, a `with` copy), reads its
    /// Bench as slots 0, 1, 2 ...
    /// </summary>
    public IReadOnlyList<int> BenchSlots
    {
        get => _benchSlots != null && _benchSlots.Count == Bench.Count ? _benchSlots : Enumerable.Range(0, Bench.Count).ToArray();
        init => _benchSlots = value;
    }

    /// <summary>The Benched Pokemon in `slot`, or null when the slot is empty.</summary>
    public CardView? InBenchSlot(int slot)
    {
        var slots = BenchSlots;
        for (int i = 0; i < slots.Count && i < Bench.Count; i++) if (slots[i] == slot) return Bench[i];
        return null;
    }

    /// <summary>The card with this id wherever the viewer can see it: the board, the hand (their own), the discard pile, and - in the whole-table view only - the deck.</summary>
    public CardView? Find(string? instanceId) => instanceId == null ? null
        : AllBoardPokemon().Concat(Hand).Concat(Discard).Concat(Deck).FirstOrDefault(c => c.InstanceId == instanceId);

    /// <summary>The Active Pokemon, then the Bench.</summary>
    public IReadOnlyList<CardView> AllBoardPokemon() => Active == null ? Bench : new[] { Active }.Concat(Bench).ToList();
}

/// <summary>
/// The question the game is waiting on. <see cref="Options"/> and <see cref="Candidates"/> are null to a viewer who may not see them (deck contents offered to the chooser alone).
/// To such a viewer the bounds are hidden too (<see cref="MinCount"/> and <see cref="MaxCount"/> read 0, <see cref="Cardinality"/> is null): they are clamped to how many cards matched,
/// so they would say how many Basics a hand or deck holds. <see cref="CardKeys"/> names the offered cards by instance id (or canonical candidate id for attached Tools) for a viewer who may see them, because a card in a
/// deck, or in a hand that is not the viewer's, is not in the viewer's <see cref="GameView"/> to look up.
/// <see cref="Candidates"/> and <see cref="Cardinality"/> are the canonical form of a "select" / "distribute" choice (targeting-schema §14.1): everything a client needs to build a
/// valid answer, including how many units of an Energy candidate there are. Both are null for the legacy kinds, which are answered from <see cref="Options"/>.
/// </summary>
public sealed record PendingChoiceView(string PlayerId, string ContextId, ChoiceKind Kind, string? Prompt, IReadOnlyList<string>? Options, int MinCount, int MaxCount,
    IReadOnlyList<Candidate>? Candidates = null, Cardinality? Cardinality = null, IReadOnlyDictionary<string, string>? CardKeys = null, IReadOnlyList<string>? OptionLabels = null)
{
    /// <summary><see cref="Prompt"/> as a message key and arguments, for a client's own language; null when the engine gave none.</summary>
    public ChoicePrompt? PromptMessage { get; init; }
    /// <summary>For a "mode" choice: <see cref="OptionLabels"/> in every locale the card data wrote them in; null when hidden or not a mode choice.</summary>
    public IReadOnlyList<LocalizedText>? LocalizedOptionLabels { get; init; }
    /// <summary>The card whose effect asks; null when the rules ask (a new Active Pokemon after a Knock Out).</summary>
    public ChoiceSourceView? Source { get; init; }
    /// <summary>The Ability in play that "yes" uses, for a client that lets the player use it on its card; null for every other choice.</summary>
    public PocketEngine.Actions.AbilityOffer? AbilityOffer { get; init; }
}

/// <summary>What asks a <see cref="PendingChoiceView"/>: a card, and the attack or Ability on it when it is one of those. Public: the card was played or is in play.</summary>
public sealed record ChoiceSourceView(string DefinitionKey, string? AttackId = null, string? AbilityId = null)
{
    /// <summary>Read from the frame that waits for the answer, so nothing more has to be saved with the choice.</summary>
    internal static ChoiceSourceView? Of(GameState state) => state.Continuations.Awaiting switch
    {
        EffectsFrame { List: var list } => list.Move() is var (attack, ability) ? new(list.DefinitionKey, attack, ability) : null,
        TriggerOfferFrame offer => state.Players.Values.SelectMany(p => p.AllBoardPokemon()).FirstOrDefault(p => p.InstanceId == offer.InstanceId) is { } holder
            ? new(holder.DefinitionKey, AbilityId: offer.AbilityId) : null,
        _ => null,
    };
}

/// <summary>The Stadium in play as it can be seen (a copy: changing a view never changes the game). <see cref="AbilityUsedOnTurn"/> is the turn each player last used its ability, if they have.</summary>
public sealed record StadiumView(string InstanceId, string OwnerId, string DefinitionKey, IReadOnlyDictionary<string, int> AbilityUsedOnTurn);

/// <summary>
/// One thing the ruleset does not let the player whose turn it is do on this turn, because it is a first turn. `Code` is stable, for a client's own words
/// (<see cref="Engine.FirstTurnLimits.NoEnergy"/> and the rest); `Message` is the engine's English diagnostic.
/// </summary>
public sealed record TurnLimitView(string Code, string Message);

/// <summary>The game as `ViewerId` sees it (null: every player's cards are shown - for the host, tests and replays; never hand that view to a player).</summary>
public sealed record GameView(
    string GameId, string? ViewerId, GameStatus Status, TurnPhase? Phase, int TurnNumber, string? ActivePlayerId,
    string? WinnerId, WinReason? WinReason, IReadOnlyList<string> TurnOrder, StadiumView? Stadium,
    IReadOnlyDictionary<string, PlayerView> Players, PendingChoiceView? PendingChoice)
{
    public bool IsDraw => Status == GameStatus.Finished && WinnerId == null;
    /// <summary>
    /// What the ruleset does not let <see cref="ActivePlayerId"/> do on this turn because it is a first turn (<see cref="Engine.RulesEngine.FirstTurnLimits"/>), each
    /// with its stable code; empty when nothing is limited or no game is in progress. Public: both players see the limits on whoever's turn it is.
    /// </summary>
    public IReadOnlyList<TurnLimitView> TurnLimits { get; init; } = [];
    public PlayerView Player(string playerId) => Players[playerId];
    public PlayerView OpponentOf(string playerId) => Players.Values.First(p => p.PlayerId != playerId);

    /// <summary>The view of `state` for `viewerId` (null: the whole table).</summary>
    internal static GameView Of(GameState state, string? viewerId, Func<CardInstance, BoardValues>? values = null) => Of(state, viewerId, values, plain: false);

    /// <summary>
    /// The view for the player of a simulated game (<see cref="PocketEngine.Ai.ActionScorer"/>), who asks for one at every step. Nothing more is shown than in <see cref="Of(GameState, string?, Func{CardInstance, BoardValues}?)"/>;
    /// the live numbers of the Pokemon in play, every list of standing effects and the discard piles are left empty.
    /// </summary>
    internal static GameView PlainOf(GameState state, string viewerId) => Of(state, viewerId, null, plain: true);

    private static GameView Of(GameState state, string? viewerId, Func<CardInstance, BoardValues>? values, bool plain)
    {
        // Until every player has placed an opening board, each has placed theirs face down.
        bool boardsHidden = state.Status == GameStatus.Setup;
        var players = state.Players.Values.ToDictionary(p => p.PlayerId, p =>
        {
            bool self = viewerId == null || viewerId == p.PlayerId;
            bool hideBoard = boardsHidden && !self;
            return new PlayerView(
                p.PlayerId, p.EnergyTypes.Select(Energy).ToList(), p.Points,
                hideBoard || p.Active == null ? null : BoardCard(p.Active), hideBoard ? Array.Empty<CardView>() : p.Bench.Select(BoardCard).ToList(),
                self ? p.Hand.Select(CardOf).ToList()! : Array.Empty<CardView>(), p.Hand.Count, p.Deck.Count,
                plain ? Array.Empty<CardView>() : p.Discard.Select(CardOf).ToList()!, plain ? Array.Empty<EnergyType>() : p.EnergyDiscard.Select(Energy).ToList(), p.NextEnergy == null ? null : Energy(p.NextEnergy), p.SetupReady,
                viewerId == null ? p.Deck.Select(CardOf).ToList()! : Array.Empty<CardView>())
            {
                BenchSlots = hideBoard ? Array.Empty<int>() : Enumerable.Range(0, p.Bench.Count).Select(p.Bench.SlotAt).ToArray(),
                QueuedEnergy = p.QueuedEnergy.Select(Energy).ToArray(),
                EnergyPreview = p.EnergyPreview == null ? null : Energy(p.EnergyPreview),
                StandingEffects = plain ? Array.Empty<StandingEffectView>() : Modifiers("Team attack damage", p.TeamOutgoingDamageModifiers, state.TurnNumber)
                    .Concat(Modifiers("Team damage taken", p.TeamIncomingDamageModifiers, state.TurnNumber))
                    .Concat(Modifiers("Team attack cost", p.TeamAttackCostModifiers, state.TurnNumber))
                    .Concat(Denials(p.Denials, state.TurnNumber))
                    .Concat(p.SpotReactions.Where(r => !r.Lifetime.IsExpired(state.TurnNumber))
                        .Select(r => new StandingEffectView("Spot reaction", null, EffectTurn(r.Lifetime), Detail: r.SpotName)))
                    .Concat(p.NextCoinHeadsTurn is int turn && turn >= state.TurnNumber
                        ? new[] { new StandingEffectView("Next flip starts with heads", null, turn) } : Array.Empty<StandingEffectView>())
                    .Concat(p.NextEnergyOverride is { } next
                        ? new[] { new StandingEffectView("Next Energy generation", null, null, Detail: next) } : Array.Empty<StandingEffectView>())
                    .ToArray(),
            };
        });
        var pc = state.PendingChoice;
        bool hiddenFromViewer = pc != null && pc.Visibility == "chooserOnly" && viewerId != null && viewerId != pc.PlayerId;
        var pending = pc == null ? null : new PendingChoiceView(
            pc.PlayerId, pc.ContextId, ChoiceKinds.Parse(pc.Kind), pc.Prompt,
            hiddenFromViewer ? null : pc.Options.ToList(), hiddenFromViewer ? 0 : pc.MinCount, hiddenFromViewer ? 0 : pc.MaxCount,
            hiddenFromViewer || pc.Candidates.Count == 0 ? null : pc.Candidates.ToList(), hiddenFromViewer ? null : pc.Cardinality,
            hiddenFromViewer ? null : OfferedCards(state, pc), hiddenFromViewer ? null : pc.OptionLabels)
        {
            PromptMessage = pc.PromptMessage ?? (string.IsNullOrEmpty(pc.Prompt) ? null : ChoicePrompt.Authored(LocalizedText.FromPlainString(pc.Prompt))),
            LocalizedOptionLabels = hiddenFromViewer ? null : pc.LocalizedOptionLabels,
            Source = ChoiceSourceView.Of(state),
            AbilityOffer = hiddenFromViewer ? null : pc.AbilityOffer,
        };
        return new GameView(state.GameId, viewerId, state.Status, state.Phase, state.TurnNumber, state.ActivePlayerId, state.WinnerId, state.WinReason,
            state.TurnOrder.ToList(), StadiumOf(state.StadiumInPlay), players, pending);

        CardView BoardCard(CardInstance card) => plain ? CardOf(card)! : BoardCardWith(card, values?.Invoke(card));

        CardView BoardCardWith(CardInstance card, BoardValues? live) => CardOf(card)! with
        {
            MaxHp = live?.MaxHp,
            RetreatCost = live?.RetreatCost,
            Attacks = live?.Attacks ?? Array.Empty<AttackValuesView>(),
            StandingEffects = Modifiers("Attack damage", card.OutgoingDamageModifiers, state.TurnNumber)
                .Concat(Modifiers("Damage taken", card.IncomingDamageModifiers, state.TurnNumber))
                .Concat(Modifiers("Attack cost", card.AttackCostModifiers, state.TurnNumber))
                .Concat(Modifiers("Retreat cost", card.RetreatCostModifiers, state.TurnNumber))
                .Concat(Modifiers("Attack damage protection", card.IncomingDamageImmunities, state.TurnNumber, showAmount: false))
                .Concat(Modifiers("Attack effect protection", card.IncomingEffectImmunities, state.TurnNumber, showAmount: false))
                .Concat(Denials(card.Denials, state.TurnNumber))
                .Concat(card.Reactions.Where(r => !r.Lifetime.IsExpired(state.TurnNumber))
                    .Select(r => new StandingEffectView("Reaction", null, EffectTurn(r.Lifetime))))
                .ToArray(),
        };
    }

    private static int? EffectTurn(ModifierTag tag) => tag.Permanent ? null : tag.ValidAtTurnNumber;

    private static IEnumerable<StandingEffectView> Modifiers(string name, IEnumerable<ModifierTag> tags, int turn, bool showAmount = true) =>
        tags.Where(t => !t.IsExpired(turn)).Select(t => new StandingEffectView(name, showAmount ? t.Amount : null,
            EffectTurn(t), t.AppliesWhen is { Count: > 0 } || t.AttackId != null, t.EnergyType));

    private static IEnumerable<StandingEffectView> Denials(IEnumerable<DenialTag> tags, int turn) =>
        tags.Where(t => !t.Lifetime.IsExpired(turn)).Select(t => new StandingEffectView(
            t.Gate == null ? "Restriction" : "Coin flip required", null, EffectTurn(t.Lifetime),
            t.Filters is { Count: > 0 } || t.AttackId != null || t.Position != null || t.Statuses != null, t.Kind));

    /// <summary>The key of every card a choice offers that is a card in some zone (deck, hand, discard or board): what lets the chooser name cards that are not in their own view.</summary>
    private static IReadOnlyDictionary<string, string>? OfferedCards(GameState state, PocketEngine.Actions.PendingChoice pc)
    {
        var ids = new HashSet<string>(pc.Options);
        foreach (var c in pc.Candidates)
            if (PocketEngine.Targeting.CandidateIds.TryCard(c.Id, out var cardId) || PocketEngine.Targeting.CandidateIds.TryPokemon(c.Id, out cardId)) ids.Add(cardId);
        if (ids.Count == 0) return null;
        var keys = new Dictionary<string, string>();
        foreach (var p in state.Players.Values)
            foreach (var card in p.Hand.Concat(p.Deck).Concat(p.Discard).Concat(p.AllBoardPokemon()))
                if (ids.Contains(card.InstanceId)) keys[card.InstanceId] = card.DefinitionKey;
        foreach (var candidate in pc.Candidates)
        {
            if (!CandidateIds.TryToolCard(candidate.Id, out var hostId, out var toolId)) continue;
            var host = state.Players.Values.SelectMany(p => p.AllBoardPokemon()).FirstOrDefault(card => card.InstanceId == hostId);
            var tool = host?.AttachedTools.FirstOrDefault(card => toolId == null || card.InstanceId == toolId);
            if (tool != null) keys[candidate.Id] = tool.DefinitionKey;
        }
        // Keep offered keys independent of the hidden order of the source zones.
        return keys.Count == 0 ? null : keys.OrderBy(k => k.Key, StringComparer.Ordinal).ToDictionary(k => k.Key, k => k.Value);
    }

    private static StadiumView? StadiumOf(StadiumInPlay? s) => s == null ? null : new StadiumView(s.InstanceId, s.OwnerId, s.DefinitionKey,
        s.AbilityUsedOnTurn is { } used ? new Dictionary<string, int>(used) : new Dictionary<string, int>());

    private static CardView? CardOf(CardInstance? c) => c == null ? null : new CardView(
        c.InstanceId, c.DefinitionKey, c.OwnerId, c.Damage, c.AttachedEnergy.Select(Energy).ToList(), c.AttachedTools.Select(t => t.DefinitionKey).ToList(), c.StatusConditions.ToList(), c.Under.Select(u => u.DefinitionKey).ToList());

    private static EnergyType Energy(string type) => EnergyTypes.Parse(type);
}

/// <summary>
/// What a pending choice asks, as a type a client can switch on (the engine keeps it as the word written on the choice: "select", "distribute", ...). A kind the engine can raise
/// that is missing here fails loudly in <see cref="ChoiceKinds.Parse"/> - and in a test that reads every kind out of the source - instead of reaching a UI as an unknown string.
/// </summary>
public enum ChoiceKind
{
    /// <summary>Pick a sub-multiset of <see cref="PendingChoiceView.Candidates"/> (targets, cards from a search, Energy to discard).</summary>
    Select,
    /// <summary>Divide units of Energy among <see cref="PendingChoiceView.Candidates"/>.</summary>
    Distribute,
    /// <summary>Pick card instance(s) from <see cref="PendingChoiceView.Options"/>.</summary>
    Instance,
    /// <summary>Pick an Energy type from <see cref="PendingChoiceView.Options"/> (read each with <see cref="EnergyTypes.Parse"/>).</summary>
    EnergyType,
    /// <summary>Put <see cref="PendingChoiceView.Options"/> in an order.</summary>
    Order,
    /// <summary>A yes / no question: the options are "yes" and "no" (a triggered ability's offer).</summary>
    Confirm,
    /// <summary>Pick which attack to use or copy; the options are attack ids.</summary>
    Attack,
    /// <summary>Pick one option of a Choose ("Choose 1: ① ... ②"): the options are option ids, <see cref="PendingChoiceView.OptionLabels"/> their texts.</summary>
    Mode,
}

public static class ChoiceKinds
{
    /// <summary>The wire word of each kind, as the engine writes it on a <see cref="PocketEngine.Actions.PendingChoice"/>.</summary>
    public static string Wire(this ChoiceKind kind) => kind == ChoiceKind.EnergyType ? "energyType" : kind.Camel();

    private static readonly Dictionary<string, ChoiceKind> ByWire = Enum.GetValues<ChoiceKind>().ToDictionary(k => k.Wire());

    public static ChoiceKind Parse(string kind) =>
        ByWire.TryGetValue(kind, out var known) ? known
        : throw new InvalidOperationException($"The engine raised a choice of kind '{kind}', which GameView does not know: add it to ChoiceKind");
}
