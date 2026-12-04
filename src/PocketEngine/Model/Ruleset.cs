using System.Text.Json;

namespace PocketEngine.Model;

/// <summary>
/// A versioned ruleset (deck size, bench size, win condition, first-turn
/// restrictions, etc.), loaded by id from data/rulesets/{id}.json. New
/// rulesets/balance changes are a new JSON file, not a code change; a
/// GameState records which rulesetId it was played under.
/// </summary>
public sealed class Ruleset
{
    public string RulesetId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public DeckConfig Deck { get; set; } = new();
    public BoardConfig Board { get; set; } = new();
    public WinConfig Win { get; set; } = new();
    public TurnConfig Turn { get; set; } = new();
    public WeaknessConfig Weakness { get; set; } = new();
    public ResistanceConfig Resistance { get; set; } = new();
    public StatusConditionsConfig StatusConditions { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CoinConfig? Coin { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public double CoinHeadsChance => Coin?.HeadsChance ?? 0.5;
    /// <summary>The hand-size rule. The whole block is optional: left out, a hand has no limit (and the ruleset hash is what it was before the block existed).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HandConfig? Hand { get; set; }
    /// <summary>The most cards a hand holds, or null for no limit.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int? HandLimit => Hand?.MaxSize;
    /// <summary>Rental-card rules. The whole block is optional: left out, a rental card is an ordinary card once it exists (and the ruleset hash is what it was before the block existed).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RentalConfig? Rental { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool RentalsLeaveHandToDiscard => Rental?.HandToDeck == RentalConfig.Discard;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow, // a misspelt rule must not silently fall back to its default
    };

    /// <summary>
    /// The ruleset's id and a SHA-256 of its RULES (everything except the display name and description, and independent of file whitespace and key order).
    /// A save records it: the same game continued under changed rules - a bigger Bench, another points target - is not the same game.
    /// </summary>
    public ContentIdentity Identity => new(RulesetId, ContentHash.OfText(HashedShape()));

    /// <summary>
    /// What the hash is taken over. Two fields that used to be in the file - `turn.phases` and `statusConditions.list`, vocabulary the engine never read as a
    /// setting - were removed, but they still stand in the hashed shape with their one possible value, so the identity of every ruleset (and so every save written
    /// before the removal) is exactly what it was. The same goes for the optional fields: left unset, they are not part of the shape.
    /// </summary>
    private System.Text.Json.Nodes.JsonObject HashedShape()
    {
        var root = new System.Text.Json.Nodes.JsonObject
        {
            ["deck"] = ContentHash.ToNode(Deck), ["board"] = ContentHash.ToNode(Board), ["win"] = ContentHash.ToNode(Win),
            ["turn"] = With(ContentHash.ToNode(Turn)!.AsObject(), after: null, "phases", new System.Text.Json.Nodes.JsonArray("draw", "action", "attack")),
            ["weakness"] = ContentHash.ToNode(Weakness), ["resistance"] = ContentHash.ToNode(Resistance),
            ["statusConditions"] = With(ContentHash.ToNode(StatusConditions)!.AsObject(), after: "clearOnBench", "list",
                new System.Text.Json.Nodes.JsonArray("asleep", "burned", "confused", "paralyzed", "poisoned")),
        };
        if (Coin != null) root["coin"] = ContentHash.ToNode(Coin);
        if (Hand != null) root["hand"] = ContentHash.ToNode(Hand);
        if (Rental != null) root["rental"] = ContentHash.ToNode(Rental);
        return root;
    }

    /// <summary>A copy of `source` with `key` inserted right after `after` (at the end when null): the hash depends on key order.</summary>
    private static System.Text.Json.Nodes.JsonObject With(System.Text.Json.Nodes.JsonObject source, string? after, string key, System.Text.Json.Nodes.JsonNode value)
    {
        var copy = new System.Text.Json.Nodes.JsonObject();
        if (after == null) { foreach (var (k, v) in source) copy[k] = v?.DeepClone(); copy[key] = value; return copy; }
        foreach (var (k, v) in source) { copy[k] = v?.DeepClone(); if (k == after) copy[key] = value; }
        return copy;
    }

    public static Ruleset LoadFromFile(string path)
    {
        Ruleset ruleset;
        try
        {
            ruleset = JsonSerializer.Deserialize<Ruleset>(File.ReadAllText(path), JsonOptions)
                      ?? throw new InvalidDataException($"Could not parse ruleset file: {path}");
        }
        catch (JsonException e) { throw new InvalidDataException($"Ruleset file {path} is not valid: {e.Message}", e); }
        var problems = ruleset.Validate();
        if (problems.Count > 0) throw new InvalidDataException($"Ruleset file {path} is not valid:{Environment.NewLine}  - " + string.Join(Environment.NewLine + "  - ", problems));
        return ruleset;
    }

    /// <summary>
    /// Everything wrong with this ruleset, as plain sentences (empty = fine). A rule the engine does not read is refused rather than accepted and ignored:
    /// a ruleset that says "two Energy a turn" must not quietly play as one. Each such rule names what it would take to support it.
    /// </summary>
    public List<string> Validate()
    {
        var bad = new List<string>();
        void Need(bool ok, string message) { if (!ok) bad.Add(message); }
        Need(!string.IsNullOrWhiteSpace(RulesetId), "rulesetId is empty");
        Need(Deck.Size >= 1, "deck.size must be at least 1");
        Need(Deck.MaxCopiesPerCard >= 1, "deck.maxCopiesPerCard must be at least 1");
        Need(Deck.StartingHandSize >= 0 && Deck.StartingHandSize <= Deck.Size, "deck.startingHandSize must be between 0 and deck.size");
        Need(Deck.DeckEnergyTypesMin >= 1 && Deck.DeckEnergyTypesMin <= Deck.DeckEnergyTypesMax, "deck.deckEnergyTypesMin must be at least 1 and no more than deckEnergyTypesMax");
        Need(Board.BenchSize >= 0, "board.benchSize cannot be negative");
        Need(Board.EffectiveToolsPerPokemon >= 0, "board.toolsPerPokemon cannot be negative");
        if (Rental != null) Need(Rental.HandToDeck is RentalConfig.Deck or RentalConfig.Discard, $"rental.handToDeck must be \"{RentalConfig.Deck}\" or \"{RentalConfig.Discard}\" (got \"{Rental.HandToDeck}\")");
        if (Hand != null)
        {
            Need(Hand.MaxSize >= Math.Max(1, Deck.StartingHandSize), "hand.maxSize must be at least 1 and at least deck.startingHandSize");
            Need(Hand.DrawAtLimit is HandConfig.Stop or HandConfig.Discard, $"hand.drawAtLimit must be \"{HandConfig.Stop}\" or \"{HandConfig.Discard}\" (got \"{Hand.DrawAtLimit}\")");
        }
        Need(CoinHeadsChance is >= 0 and < 1, "coin.headsChance must be at least 0 and below 1 (a coin that is always heads makes an 'until tails' flip never end)");
        Need(Win.PointsToWin >= 1, "win.pointsToWin must be at least 1");
        Need(Win.PointsPerKnockout >= 1, "win.pointsPerKnockout must be at least 1");
        Need(Win.NoPokemonToPromoteIsLoss, "win.noPokemonToPromoteIsLoss must be true: the engine has no way to play on without an Active Pokemon");
        Need(Turn.EnergyPerTurn >= 1, "turn.energyPerTurn must be at least 1: the Energy Zone makes that many Energy a turn and a player may attach that many");
        Need(Turn.SupportersPerTurn >= 0 && Turn.StadiumsPerTurn >= 0 && Turn.RetreatsPerTurn >= 0, "turn.supportersPerTurn, stadiumsPerTurn and retreatsPerTurn cannot be negative");
        Need(Turn.MaxTurns is null or >= 1, "turn.maxTurns must be at least 1 (leave it out for a game with no turn limit)");
        Need(Weakness.DefaultMode == "flatBonus", $"weakness.defaultMode '{Weakness.DefaultMode}' is not supported: only 'flatBonus' is");
        Need(Weakness.DefaultValue >= 0, "weakness.defaultValue cannot be negative");
        Need(!Resistance.Enabled, "resistance.enabled must be false: the engine has no Resistance");
        Need(StatusConditions.PoisonDamage >= 0 && StatusConditions.BurnDamage >= 0, "statusConditions.poisonDamage and burnDamage cannot be negative");
        Need(StatusConditions.RecoveryCoinChance is >= 0 and <= 1 && StatusConditions.ConfusionSuccessChance is >= 0 and <= 1, "statusConditions chances must be between 0 and 1");
        return bad;
    }
}

public sealed class DeckConfig
{
    public int Size { get; set; }
    public int MaxCopiesPerCard { get; set; }
    public int StartingHandSize { get; set; }
    public bool MulliganRequiresBasicPokemon { get; set; }
    public int DeckEnergyTypesMin { get; set; } = 1;
    public int DeckEnergyTypesMax { get; set; } = 10;
}

public sealed class BoardConfig
{
    public int BenchSize { get; set; }

    /// <summary>How many Pokemon Tools one Pokemon can hold. Unset means 1 (the Pocket rule) and is left out of the ruleset hash, so a ruleset written before this field existed keeps its identity.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ToolsPerPokemon { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int EffectiveToolsPerPokemon => ToolsPerPokemon ?? 1;
}

/// <summary>Coin rules. The whole block is optional: left out, every coin is fair (and the ruleset hash is what it was before the block existed).</summary>
public sealed class CoinConfig
{
    /// <summary>Chance (0..1) that a coin the game flips - an attack's, an effect's, a gate's - lands heads.</summary>
    public double HeadsChance { get; set; } = 0.5;
}

/// <summary>
/// The hand-size rule (Pokemon TCG Pocket: 10). `drawAtLimit` says what a draw does when the hand is full: "stop" (the card stays in the deck and nothing is drawn; the turn-start draw
/// reports "Hand full; unable to draw cards" and Professor's Research draws only as many as fit - what Pocket does) or "discard" (the card is drawn and goes straight to the discard pile).
/// Only draws are limited so far: a card put into the hand by a search or a bounce is not (how Pocket rules on those is not yet confirmed).
/// </summary>
public sealed class HandConfig
{
    public const string Stop = "stop", Discard = "discard";
    public int MaxSize { get; set; }
    public string DrawAtLimit { get; set; } = Stop;
}

/// <summary>
/// Rental-card rules. A rental card is made from outside the game (Sweet Honey from Ribombee's Honey Gather) and goes to the discard pile like any card that is played.
/// `handToDeck` is the one thing Pocket has not been observed to do: what happens when an effect would put a rental card from the hand into the deck (Red, for instance).
/// "deck" (default): it is shuffled in like any card. "discard": it goes to the discard pile instead.
/// </summary>
public sealed class RentalConfig
{
    public const string Deck = "deck", Discard = "discard";
    public string HandToDeck { get; set; } = Deck;
}

public sealed class WinConfig
{
    public int PointsToWin { get; set; }
    public int PointsPerKnockout { get; set; }
    public bool MillingIsLoss { get; set; }
    public bool NoPokemonToPromoteIsLoss { get; set; }
    public bool DrawingFromEmptyDeckIsLoss { get; set; }
}

public sealed class TurnConfig
{
    public bool FirstPlayerCanAttack { get; set; }
    /// <summary>If false, the Energy Zone produces no Energy at all on the very first turn of the game (not merely "can't attach it").</summary>
    public bool FirstTurnGeneratesEnergy { get; set; }
    public bool FirstPlayerDrawsOnFirstTurn { get; set; } = true;
    public int EnergyPerTurn { get; set; }
    public int SupportersPerTurn { get; set; }
    public int StadiumsPerTurn { get; set; }
    public int RetreatsPerTurn { get; set; }

    /// <summary>
    /// The turn limit: once this many turns have been played in all - turns of BOTH players, so 30 is fifteen each; it is the number <c>TurnStarted</c> reports - and the
    /// last one's Checkup is done, a game nobody has won is a DRAW (win reason "turn_limit"). A win decided on that last turn is still a win. Unset (the default): no limit,
    /// and the field is left out of the ruleset hash, so every ruleset written before it existed keeps its identity.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxTurns { get; set; }
    /// <summary>
    /// The Energy Preview (Pokemon TCG Pocket): each player's Energy Zone shows, ahead of time, the type of the Energy it will generate at the start of that player's next
    /// turn. The type is rolled once when it is shown (uniform over the deck's declared Energy types), used when the Zone next generates, and a new one is rolled then.
    /// False (the default) is the older rule: the Zone rolls a type at the moment it generates. The default is left out of the ruleset hash, so every ruleset written
    /// before the field existed keeps its identity.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EnergyPreview { get; set; }
    // Evolution rules. Polarity is "can", so the shipped rule (no) is the type default (false): a field left at false is
    // left out of Ruleset.Identity, which keeps the hash of every ruleset written before the field existed unchanged.
    /// <summary>If true, a player may evolve on their own first turn (the Pocket rule is no).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CanEvolveOnOwnFirstTurn { get; set; }
    /// <summary>If true, a Pokemon may evolve the turn it entered play (the Pocket rule is no).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CanEvolveSameTurnPlaced { get; set; }
    /// <summary>If true, a Pokemon may evolve again the turn it already evolved (the Pocket rule is no).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CanEvolveTwiceInATurn { get; set; }
}

public sealed class WeaknessConfig
{
    public string DefaultMode { get; set; } = "flatBonus";
    public int DefaultValue { get; set; }
}

public sealed class ResistanceConfig
{
    public bool Enabled { get; set; }
}

/// <summary>The Special Conditions the engine implements.</summary>
public static class StatusConditionNames
{
    public static readonly IReadOnlySet<string> All = Enum.GetValues<StatusCondition>().Select(c => c.Camel()).ToHashSet();
}

public sealed class StatusConditionsConfig
{
    public bool ClearOnEvolve { get; set; }
    public bool ClearOnBench { get; set; }

    /// <summary>Damage dealt by Poisoned between turns (stacks with Burn).</summary>
    public int PoisonDamage { get; set; } = 10;
    /// <summary>Damage dealt by Burned between turns, before its own cure coin flip.</summary>
    public int BurnDamage { get; set; } = 20;
    /// <summary>Coin-flip odds (0..1) for Asleep waking up / Burned curing between turns.</summary>
    public double RecoveryCoinChance { get; set; } = 0.5;
    /// <summary>Coin-flip odds (0..1) that a Confused Pokemon's attack still succeeds.</summary>
    public double ConfusionSuccessChance { get; set; } = 0.5;
}
