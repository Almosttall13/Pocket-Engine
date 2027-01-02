using PocketEngine.Actions;
using PocketEngine.Continuations;

namespace PocketEngine.Model;

public sealed class PlayerState
{
    public string PlayerId { get; }
    public List<string> EnergyTypes { get; private set; }

    /// <summary>
    /// The card register: every physical card this player brought to the game - its id AND what it is - sorted by id, written once at StartGame from the cards built
    /// from the deck list. At every moment the cards the player has - in the deck, hand and discard pile, in play (with the cards under them and the Tools on
    /// them), as the Stadium, or on their way to the discard pile - must be exactly these, card for card: none lost, none invented, none duplicated, none turned
    /// into a different card, however alike two copies are. <see cref="Engine.GameInvariants"/> says so otherwise, and the register travels with a save, so a
    /// loaded game is held to it too.
    /// </summary>
    public List<CardRef> CardRegister { get; set; } = new();
    /// <summary>
    /// The rental cards this player has made during the game (Ribombee's Honey Gather): cards created from outside the game, tagged "rental", that are NOT in the
    /// <see cref="CardRegister"/> (which is what the deck was). Null until the first one is made, and then omitted from a save, so a game without rentals saves as before.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<CardRef>? RentalRegister { get; set; }
    public bool IsRental(string instanceId) => RentalRegister?.Any(r => r.InstanceId == instanceId) == true;

    /// <summary>
    /// The OPPONENT's cards this player now holds, each as the physical card it is (Team Rocket's Thieving Machine: "put a random Item card from your opponent's discard pile into your hand").
    /// A taken card is entirely the taker's from then on: its <see cref="CardInstance.OwnerId"/> is the taker's, and it goes to the taker's discard pile, deck or hand. It stays in its first
    /// owner's <see cref="CardRegister"/> (which is what their deck was) and is listed in their <see cref="GivenAwayCardIds"/>, so each side's accounts still balance:
    /// held = register - given away + taken + rentals. Null until the first card is taken, and then omitted from a save, so a game without one saves as before.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<CardRef>? TakenCards { get; set; }
    /// <summary>The ids of cards from this player's own <see cref="CardRegister"/> that the opponent now holds (see <see cref="TakenCards"/>). Null when there are none; omitted from a save then.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? GivenAwayCardIds { get; set; }

    public List<CardInstance> Deck { get; set; } = new();
    public List<CardInstance> Hand { get; set; } = new();

    /// <summary>
    /// How many more cards the hand can take under the ruleset's hand limit (`hand.maxSize`); no limit is <see cref="int.MaxValue"/>.
    /// This and <see cref="AddToHand(IEnumerable{CardInstance}, int?)"/> are the ONLY way a card enters a hand mid-game (<c>OwnershipTests</c> fails the build for any other), so the limit
    /// is one rule in one place: a card that does not fit stays where it was.
    /// </summary>
    public int HandRoom(int? limit) => limit is { } max ? Math.Max(0, max - Hand.Count) : int.MaxValue;

    /// <summary>Puts the cards into the hand in order, as many as fit (see <see cref="HandRoom"/>); returns how many went in. The caller removes them from where they were, and only those it was told went in.</summary>
    public int AddToHand(IEnumerable<CardInstance> cards, int? limit)
    {
        int room = HandRoom(limit), added = 0;
        foreach (var card in cards) { if (added >= room) break; Hand.Add(card); added++; }
        return added;
    }

    /// <summary>One card into the hand if there is room; false (nothing changed) when the hand is full.</summary>
    public bool AddToHand(CardInstance card, int? limit) => AddToHand(new[] { card }, limit) == 1;

    public List<CardInstance> Discard { get; set; } = new();

    /// <summary>
    /// The Energy Discard Pile (Game-Rules.md zone 5): the TYPES of Energy that left play - discarded by an effect or to pay a retreat cost, or still
    /// attached to a Pokemon that was knocked out. Energy has no identity apart from its type (targeting-schema §2), so the pile is a plain list of type names,
    /// not CardInstances. Recovery effects (Volkner, Flame Patch) draw from it; the Energy Zone is generative and never touches it.
    /// </summary>
    public List<string> EnergyDiscard { get; set; } = new();
    public CardInstance? Active { get; set; }
    /// <summary>The Bench, by slot: see <see cref="BenchSlots"/>. Its slots are positions the rules keep (a gap stays a gap), so unlike the piles below its order is part of the game.</summary>
    public BenchSlots Bench { get; set; } = new();
    public int Points { get; set; }

    /// <summary>
    /// The points this player's opponents have been given for knocking out THIS player's Pokemon: a ledger written in the same place as <see cref="Points"/> (the
    /// knockout) and cross-checked against it, so a point that was given or taken away anywhere else shows up as a mismatch. Points have no other source.
    /// </summary>
    public int PointsConceded { get; set; }

    /// <summary>Set when this player's last Pokemon in play left the board (a knockout, or a Pokemon discarding itself). An empty board only ends the game for a player it happened to: a hand-built scenario that simply starts with an empty side is not a loss.</summary>
    public bool LostLastPokemon { get; set; }

    /// <summary>The Energy in the Energy Zone this player can attach next (null: none left this turn).</summary>
    public string? NextEnergy { get; set; }
    /// <summary>"Change the type of the next Energy that will be generated for your opponent" (Porygon-Z): the type the Zone makes at the start of this player's next turn instead of a random one. Used up when it is generated.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NextEnergyOverride { get; set; }
    /// <summary>
    /// The Energy Preview (ruleset `turn.energyPreview`): the type of the Energy this player's Zone will generate at the start of their next turn. Rolled when it is first shown (at the end of
    /// setup) and again each time the Zone generates, so the type after it is never decided early; public to both players. Null when the rule is off, before setup ends, or
    /// for a hand-built scenario that never set one (the Zone then rolls when it generates). Written only by <c>EnergyZone</c>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EnergyPreview { get; set; }
    /// <summary>"The next coin flip this turn has its first coin definitely heads" (Will): the turn number it was set on. Used up by the next FlipCoins; stale once the turn is over.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NextCoinHeadsTurn { get; set; }
    /// <summary>Energy the Zone made this turn beyond <see cref="NextEnergy"/> (empty unless <c>turn.energyPerTurn</c> is more than one); the next one moves into NextEnergy as each is attached.</summary>
    public List<string> QueuedEnergy { get; set; } = new();

    /// <summary>How many Energy this player has attached from the Zone this turn (the limit is <c>Turn.EnergyPerTurn</c>).</summary>
    public int EnergyAttachedThisTurn { get; set; }
    /// <summary>Kept so saves written before <see cref="EnergyAttachedThisTurn"/> existed still load (true reads as one attached). Derived; nothing in the engine reads it.</summary>
    public bool HasAttachedEnergyThisTurn
    {
        get => EnergyAttachedThisTurn > 0;
        set { if (!value) EnergyAttachedThisTurn = 0; else if (EnergyAttachedThisTurn == 0) EnergyAttachedThisTurn = 1; }
    }

    /// <summary>Denial effects that bind this PLAYER (can't evolve / play Supporters / play Items / take Energy from the Energy Zone). Pokemon-bound denials live on the CardInstance. See Effects/Denials.cs.</summary>
    public List<DenialTag> Denials { get; set; } = new();
    /// <summary>Timed Reactions left on one of this player's SPOTS (`anchor: "spot"`: Meowscarada ex, Armaldo), whoever left them. Never read from a card, so a save carries them; written only when there is one (an older save, which has none, loads unchanged). See Effects/Reactions.cs.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<SpotReactionTag> SpotReactions { get; set; } = new();
    [System.Text.Json.Serialization.JsonPropertyName("SpotReactions"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<SpotReactionTag>? SpotReactionsSaved { get => SpotReactions.Count > 0 ? SpotReactions : null; set => SpotReactions = value ?? new(); }
    /// <summary>How many times this player has retreated this turn (the limit is <c>Turn.RetreatsPerTurn</c>).</summary>
    public int RetreatsThisTurn { get; set; }
    /// <summary>Kept so saves written before <see cref="RetreatsThisTurn"/> existed still load (true reads as one retreat). Derived; nothing in the engine reads it.</summary>
    public bool HasRetreatedThisTurn
    {
        get => RetreatsThisTurn > 0;
        set { if (!value) RetreatsThisTurn = 0; else if (RetreatsThisTurn == 0) RetreatsThisTurn = 1; }
    }
    public int SupportersPlayedThisTurn { get; set; }
    /// <summary>The flip-again Abilities (CoinReroll) this player has used this turn, by ability id ("You can't use more than 1 Luxury Coin Ability each turn"): one use binds every copy, not just the Pokemon that used it. Cleared when the player's turn starts.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<string> RerollAbilitiesUsedThisTurn { get; set; } = new();
    /// <summary>Save form of <see cref="RerollAbilitiesUsedThisTurn"/>: written only when there is something to write.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("RerollAbilitiesUsedThisTurn"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? RerollAbilitiesUsedThisTurnSaved { get => RerollAbilitiesUsedThisTurn.Count > 0 ? RerollAbilitiesUsedThisTurn : null; set => RerollAbilitiesUsedThisTurn = value ?? new(); }
    public int StadiumsPlayedThisTurn { get; set; }
    public int TurnsTaken { get; set; }

    /// <summary>The turn number on which one of this player's Pokemon was last Knocked Out by damage from an opponent's attack (Marshadow: "during your opponent's last turn").</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? KnockedOutByAttackOnTurn { get; set; }
    /// <summary>The types of the Pokemon Knocked Out by an opponent's attack on <see cref="KnockedOutByAttackOnTurn"/> (Zarude: "if any of your [D] Pokemon were Knocked Out ..."). Replaced when a later turn has a knockout.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<string> KnockedOutByAttackTypes { get; set; } = new();
    /// <summary>Save form of <see cref="KnockedOutByAttackTypes"/>: written only when there is something to write.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("KnockedOutByAttackTypes"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? KnockedOutByAttackTypesSaved { get => KnockedOutByAttackTypes.Count > 0 ? KnockedOutByAttackTypes : null; set => KnockedOutByAttackTypes = value ?? new(); }
    /// <summary>How many of this player's Pokemon have been Knocked Out this game, by anything (Kingambit).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int KnockedOutCount { get; set; }
    /// <summary>The turn on which this player last scored points, and how many they scored that turn (Hisuian Basculegion: "points your opponent got during their last turn").</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int PointsGainedTurn { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int PointsGainedOnThatTurn { get; set; }
    /// <summary>Every attack this player has declared, by name, with the turns it was used on: "if 1 of your Pokemon used Sweets Relay during your last turn", "for each time your Pokemon used Sweets Relay this game". A name, not an id, because the same attack is printed on several cards.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Dictionary<string, List<int>> AttackUseTurns { get; set; } = new();
    /// <summary>Save form of <see cref="AttackUseTurns"/>: written only when there is something to write.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("AttackUseTurns"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<int>>? AttackUseTurnsSaved { get => AttackUseTurns.Count > 0 ? AttackUseTurns : null; set => AttackUseTurns = value ?? new(); }

    /// <summary>Set once this player has submitted their opening board at setup.</summary>
    public bool SetupReady { get; set; }

    /// <summary>In a sampled game that is still in setup: the opening board goes back into the hand as fresh cards, as if it had not been placed. Nothing in a real game undoes a placement.</summary>
    internal void TakeBackOpening()
    {
        Hand.AddRange(AllBoardPokemon().Select(c => CardInstance.Restore(c.InstanceId, c.DefinitionKey, PlayerId)));
        Active = null; Bench.Clear(); SetupReady = false;
    }

    // Damage-modifier tags with binding "team" - re-evaluated live against
    // "whichever Pokemon of this player is relevant right now" rather than
    // tagging one specific card (see docs/damage-modifier-schema.md).
    public List<ModifierTag> TeamOutgoingDamageModifiers { get; set; } = new();
    /// <summary>Timed attack-cost changes for all of this player's Pokemon that their `appliesWhen` accepts ("during this turn, attacks used by your Snorlax, Heracross and Staraptor cost 2 less [C]" - Barry).</summary>
    public List<ModifierTag> TeamAttackCostModifiers { get; set; } = new();
    public List<ModifierTag> TeamIncomingDamageModifiers { get; set; } = new();
    /// <summary>Timed extra picks for a random-with-replacement attack ("1 of your opponent's Pokemon is chosen 1 more time for the Draco Meteor attack" - Drayden): `AttackId` names the attack, `Amount` the extra picks. Never read from a card, so a save carries it; written only when there is one (an older save, which has none, loads unchanged).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<ModifierTag> TeamExtraPicks { get; set; } = new();
    [System.Text.Json.Serialization.JsonPropertyName("TeamExtraPicks"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<ModifierTag>? TeamExtraPicksSaved { get => TeamExtraPicks.Count > 0 ? TeamExtraPicks : null; set => TeamExtraPicks = value ?? new(); }

    public PlayerState(string playerId, List<string> energyTypes)
    {
        PlayerId = playerId;
        EnergyTypes = energyTypes;
    }

    /// <summary>
    /// A copy that shares everything with this player except the piles whose order carries no rule (Discard, Hand, EnergyDiscard), which are new lists in a fixed order, and the
    /// Bench. Which slot a Benched Pokemon is in only matters to a reaction left on a Bench spot, so without one the Bench is rewritten into slots 0, 1, 2 ... in a fixed order
    /// too; with one it is kept as it is. For READING
    /// only (the state fingerprint serialises it); changing anything it shares would change the live game. Every other field, present or added later, comes along by itself.
    /// </summary>
    internal PlayerState WithCanonicalPileOrder()
    {
        var c = (PlayerState)MemberwiseClone();
        List<CardInstance> Sorted(List<CardInstance> l) { var copy = new List<CardInstance>(l); copy.Sort((a, b) => string.CompareOrdinal(a.InstanceId, b.InstanceId)); return copy; }
        if (!SpotReactions.Any(r => r.Position == "bench")) c.Bench = BenchSlots.Of(Sorted(new List<CardInstance>(Bench)));
        c.Discard = Sorted(Discard); c.Hand = Sorted(Hand);
        c.EnergyDiscard = new(EnergyDiscard); c.EnergyDiscard.Sort(StringComparer.Ordinal);
        return c;
    }

    /// <summary>A copy that shares no list, set or card with this player (see <see cref="CardInstance.Clone"/> for what is shared on purpose).</summary>
    public PlayerState Clone()
    {
        var c = (PlayerState)MemberwiseClone();
        List<CardInstance> Cards(List<CardInstance> l) => l.Select(x => x.Clone()).ToList();
        c.EnergyTypes = new(EnergyTypes); c.CardRegister = new(CardRegister); c.RentalRegister = RentalRegister == null ? null : new(RentalRegister);
        c.TakenCards = TakenCards == null ? null : new(TakenCards); c.GivenAwayCardIds = GivenAwayCardIds == null ? null : new(GivenAwayCardIds);
        c.Deck = Cards(Deck); c.Hand = Cards(Hand); c.Discard = Cards(Discard); c.Bench = Bench.CopyWith(x => x.Clone()); c.Active = Active?.Clone();
        c.EnergyDiscard = new(EnergyDiscard); c.QueuedEnergy = new(QueuedEnergy); c.Denials = new(Denials); c.SpotReactions = new(SpotReactions); c.KnockedOutByAttackTypes = new(KnockedOutByAttackTypes); c.RerollAbilitiesUsedThisTurn = new(RerollAbilitiesUsedThisTurn);
        c.AttackUseTurns = AttackUseTurns.ToDictionary(kv => kv.Key, kv => new List<int>(kv.Value));
        c.TeamOutgoingDamageModifiers = new(TeamOutgoingDamageModifiers); c.TeamAttackCostModifiers = new(TeamAttackCostModifiers); c.TeamIncomingDamageModifiers = new(TeamIncomingDamageModifiers); c.TeamExtraPicks = new(TeamExtraPicks);
        return c;
    }

    public IReadOnlyList<CardInstance> AllBoardPokemon()
    {
        if (Active == null) return Bench;
        var all = new CardInstance[1 + Bench.Count]; // the exact size: the rules ask for this many times in every action
        all[0] = Active;
        Bench.CopyTo(all, 1);
        return all;
    }

    /// <summary>This player's Pokemon in play with this id, or null. It builds no list: the rules look a Pokemon up many times in every action.</summary>
    public CardInstance? OnBoard(string? instanceId)
    {
        if (instanceId == null) return null;
        if (Active is { } active && active.InstanceId == instanceId) return active;
        foreach (var benched in Bench)
            if (benched.InstanceId == instanceId) return benched;
        return null;
    }

    public CardInstance? FindInstance(string? instanceId)
    {
        if (instanceId == null) return null;
        return OnBoard(instanceId) ?? In(Hand) ?? In(Discard) ?? In(Deck);

        CardInstance? In(List<CardInstance> cards)
        {
            foreach (var card in cards)
                if (card.InstanceId == instanceId) return card;
            return null;
        }
    }
}

/// <summary>A Stadium card currently in play, tracked at the match level (shared by both players).</summary>
public sealed class StadiumInPlay
{
    public string InstanceId { get; init; } = "";
    public string OwnerId { get; init; } = "";
    public string DefinitionKey { get; init; } = "";
    /// <summary>The turn number on which each player last used this Stadium's ability (once per player per turn). Written only when someone has; a replacement Stadium starts empty.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int>? AbilityUsedOnTurn { get; set; }

    public StadiumInPlay Clone() => new() { InstanceId = InstanceId, OwnerId = OwnerId, DefinitionKey = DefinitionKey, AbilityUsedOnTurn = AbilityUsedOnTurn == null ? null : new(AbilityUsedOnTurn) };
}

public sealed class GameState
{
    public string GameId { get; }
    public string RulesetId { get; }
    public long Seed { get; }

    /// <summary>
    /// True for a game started with <see cref="Engine.DeckRules.Scenario"/>: a hand-built situation (a test fixture, a tool), not a game of the ruleset. Saved with the
    /// game; an engine only loads one if it allows scenarios; and only such a game may have its card register re-read from the table.
    /// </summary>
    public bool Scenario { get; set; }
    public Dictionary<string, PlayerState> Players { get; private set; }

    public int TurnNumber { get; set; }
    public string? ActivePlayerId { get; set; }
    public TurnPhase? Phase { get; set; }
    public StadiumInPlay? StadiumInPlay { get; set; }
    public GameStatus Status { get; set; } = GameStatus.Setup;
    public string? WinnerId { get; set; }
    public WinReason? WinReason { get; set; }
    /// <summary>A finished game with no winner: both players won together (reached the points target at once, or were both left with no Pokemon).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsDraw => Status == GameStatus.Finished && WinnerId == null;
    public List<string> TurnOrder { get; set; } = new();

    /// <summary>
    /// Set whenever effect resolution can't proceed synchronously and needs a
    /// player decision - a knockout needing a new Active, an effect needing
    /// to know which of several Pokemon to target, etc. Only one can be
    /// outstanding at a time; RulesEngine.PerformAction rejects every action
    /// except SubmitChoiceAction while this is set. This single field
    /// replaces what used to be several separate ad hoc pending-* flags
    /// (promotion, forced switch) - see Continuations/ContinuationStack.cs and RulesEngine.Continuations.cs; the
    /// ChoiceResolver machinery for how it's produced and resolved.
    /// </summary>
    public PendingChoice? PendingChoice { get; set; }

    /// <summary>
    /// What the engine will do once PendingChoice is answered, and after that: plain-data frames (no closures), so a paused game's remaining work is
    /// part of its state. See Continuations/ContinuationStack.cs.
    /// </summary>
    public ContinuationStack Continuations { get; set; } = new();

    /// <summary>Per-game counter behind PendingChoice.ContextId ("choice-1", ...). Deterministic (never a GUID/timestamp), so a replayed action log re-raises identical ids.</summary>
    public int ChoiceSequence { get; set; }

    /// <summary>
    /// Per-game counter behind every card id the ENGINE creates ("ci-1", "ci-2", ...): the opening decks, and the cards that appear mid-game (a Tool going to the
    /// discard pile, a Stadium replaced). Lives here, not in a static, so two games in one process - or a saved game loaded into a fresh process - never share or
    /// lose ids. Deterministic, so a replay produces identical ids.
    /// </summary>
    public int InstanceSequence { get; set; }

    /// <summary>A new card owned by `ownerId`, with the next id of THIS game.</summary>
    public CardInstance NewCard(string definitionKey, string ownerId) => CardInstance.Restore($"ci-{++InstanceSequence}", definitionKey, ownerId);

    public GameState(string gameId, string rulesetId, Dictionary<string, PlayerState> players, long seed)
    {
        GameId = gameId;
        RulesetId = rulesetId;
        Players = players;
        Seed = seed;
    }

    /// <summary>
    /// An independent copy of the whole game: change either and the other does not move. Costs a few dozen small allocations, not a serialisation (compare <c>RulesEngine.Save</c>).
    /// What is shared on purpose is only what is never edited after it is built: the tags (init-only), the pending choice and the continuation frames' plain data.
    /// Plain fields come along by themselves; a new list, set, dictionary or card-holding field must be copied here or in the part it belongs to - <c>ForkTests</c> fails until it is.
    /// </summary>
    /// <summary>A copy for READING only that shares everything with this game except each player's unordered piles, in a fixed order (<see cref="PlayerState.WithCanonicalPileOrder"/>).</summary>
    internal GameState WithCanonicalPileOrder()
    {
        var c = (GameState)MemberwiseClone();
        c.Players = Players.ToDictionary(kv => kv.Key, kv => kv.Value.WithCanonicalPileOrder());
        return c;
    }

    /// <summary>As <see cref="WithCanonicalPileOrder"/>, without the cards `viewerId` cannot see: both decks and the other player's hand are empty (their sizes are for the reader to keep).</summary>
    internal GameState AsKnownTo(string viewerId)
    {
        var c = WithCanonicalPileOrder();
        foreach (var (id, player) in c.Players) { player.Deck = []; if (id != viewerId) player.Hand = []; }
        return c;
    }

    public GameState Clone()
    {
        var c = (GameState)MemberwiseClone();
        c.Players = Players.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
        c.StadiumInPlay = StadiumInPlay?.Clone();
        c.TurnOrder = new(TurnOrder);
        c.Continuations = Continuations.Clone();
        return c;
    }

    public PlayerState OpponentOf(string playerId) =>
        Players.Values.First(p => p.PlayerId != playerId);

    public PlayerState Player(string playerId) => Players[playerId];

    /// <summary>The Pokemon in play with this id, on either side of the table, or null.</summary>
    public CardInstance? OnBoard(string? instanceId)
    {
        foreach (var player in Players.Values)
            if (player.OnBoard(instanceId) is { } found) return found;
        return null;
    }
}
