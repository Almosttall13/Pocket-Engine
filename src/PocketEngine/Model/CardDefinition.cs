using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Targeting;

namespace PocketEngine.Model;

/// <summary>
/// A piece of text that may be a plain string (older cards, e.g. base-set.json's
/// `"name": "Ember"`) or a locale map (newer cards, e.g. `"name": {"en": "Teleport",
/// "es": "Teletransporte"}`). Both shapes deserialize into the same type so the
/// rest of the engine never has to care which one a given card used.
/// </summary>
[JsonConverter(typeof(LocalizedTextConverter))]
public sealed class LocalizedText
{
    public IReadOnlyDictionary<string, string> Values { get; }

    public LocalizedText(IReadOnlyDictionary<string, string> values) => Values = values;

    public static LocalizedText FromPlainString(string text) =>
        new(new Dictionary<string, string> { ["en"] = text });

    public static readonly LocalizedText Empty = new(new Dictionary<string, string>());

    /// <summary>English text if present, else the first available locale, else "".</summary>
    public string English => Values.TryGetValue("en", out var v) ? v : Values.Values.FirstOrDefault() ?? "";

    public override string ToString() => English;
}

public sealed class LocalizedTextConverter : JsonConverter<LocalizedText>
{
    public override LocalizedText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return LocalizedText.FromPlainString(reader.GetString() ?? "");

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(ref reader, options) ?? new();
            return new LocalizedText(dict);
        }

        throw new JsonException($"Expected a string or a locale object for localized text, got {reader.TokenType}");
    }

    public override void Write(Utf8JsonWriter writer, LocalizedText value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.Values, options);
}

/// <summary>
/// A field that's usually a plain number (e.g. `"amount": 20`) but sometimes a
/// keyword instead (e.g. `"amount": "all"` for EnergyDiscard/MoveEnergy,
/// `"coins": "untilTails"` for FlipCoins) or a REFERENCE to what an earlier effect produced
/// (`"amount": {"ref": "flips", "of": "count"}` - "discard one Energy for each heads"). All three shapes
/// deserialize into this one type so callers check `.IsKeyword("all")` / `.AsInt()` / `.IsRef` instead of the
/// engine needing a separate JSON shape per field. A primitive never reads `.AsInt()` on a field that may be a
/// reference: it goes through EffectToolkit.IntOf, the one place references to counts are resolved.
/// </summary>
[JsonConverter(typeof(NumberOrKeywordConverter))]
public sealed class NumberOrKeyword
{
    public double? Number { get; }
    public string? Keyword { get; }
    /// <summary>Set for the `{"ref": id, "of": "count"}` form: the id of the earlier effect whose result supplies the number.</summary>
    public string? RefId { get; }
    /// <summary>"count" (the default) - the Count the referenced effect produced - or "target" (how many things it selected).</summary>
    public string? RefOf { get; }

    public bool IsRef => RefId != null;

    /// <summary>
    /// Set for the arithmetic form: <c>{"op": "sum" | "product" | "min" | "max" | "difference", "args": [ operand, ... ]}</c>. An operand is itself any number-ish value:
    /// a plain number, a result reference, a measure (below) or another expression. Evaluated when the effect runs (<see cref="Effects.EffectToolkit.IntOf"/>), from the
    /// saved results and the live board, so it reads the same after a pause and a save/load.
    /// </summary>
    public string? Op { get; }
    public IReadOnlyList<NumberOrKeyword>? Args { get; }
    /// <summary>Set for the measure form <c>{"subject": "activeSelf", "count": "energyAttached"}</c>: a number read off the board when the effect runs (the same vocabulary as `per`).</summary>
    public EffectPer? Measure { get; }

    public bool IsExpression => Op != null;
    public bool IsMeasure => Measure != null;
    /// <summary>True for every shape that is worked out when the effect runs rather than written as a literal: a reference, an expression or a measure.</summary>
    public bool IsComputed => IsRef || IsExpression || IsMeasure;

    private NumberOrKeyword(double? number, string? keyword, string? refId = null, string? refOf = null, string? op = null, IReadOnlyList<NumberOrKeyword>? args = null, EffectPer? measure = null)
    {
        Number = number;
        Keyword = keyword;
        RefId = refId;
        RefOf = refOf;
        Op = op;
        Args = args;
        Measure = measure;
    }

    /// <summary>The largest magnitude a written number may have: far beyond any real amount, and small enough that sums and products of a few of them still fit in an int.</summary>
    public const double MaxMagnitude = 1_000_000_000;

    /// <summary>
    /// A literal number. Every number an effect reads is a whole quantity (damage, coins, a count), so a fraction is refused rather than quietly cut down ("20.7" meaning 20),
    /// and so is one too large to be an amount (1e12 would wrap around to a negative int).
    /// </summary>
    public static NumberOrKeyword OfNumber(double n) =>
        !double.IsFinite(n) || n != Math.Floor(n) || Math.Abs(n) > MaxMagnitude
            ? throw new ArgumentOutOfRangeException(nameof(n), n, $"A number here must be a whole number between -{MaxMagnitude:0} and {MaxMagnitude:0}")
            : new(n, null);
    public static NumberOrKeyword OfKeyword(string k) => new(null, k);
    public static NumberOrKeyword OfRef(string id, string of = "count") => new(null, null, id, of);
    public static NumberOrKeyword OfExpression(string op, IReadOnlyList<NumberOrKeyword> args) => new(null, null, op: op, args: args);
    public static NumberOrKeyword OfMeasure(EffectPer measure) => new(null, null, measure: measure);

    /// <summary>The operators an expression may use, with how many operands each takes (-1: one or more).</summary>
    public static readonly IReadOnlyDictionary<string, int> Operators = new Dictionary<string, int> { ["sum"] = -1, ["product"] = -1, ["min"] = -1, ["max"] = -1, ["difference"] = 2 };

    /// <summary>Every result id this value reads, including those inside an expression.</summary>
    public IEnumerable<string> RefIds()
    {
        if (RefId != null) yield return RefId;
        if (Measure?.Ref != null) yield return Measure.Ref;
        if (Args != null) foreach (var a in Args) foreach (var r in a.RefIds()) yield return r;
    }

    public bool IsKeyword(string keyword) => Keyword == keyword;
    public int AsInt(int fallback = 0) => Number.HasValue ? (int)Number.Value : fallback;
}

public sealed class NumberOrKeywordConverter : JsonConverter<NumberOrKeyword>
{
    public override NumberOrKeyword Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                var written = reader.GetDouble();
                try { return NumberOrKeyword.OfNumber(written); }
                catch (ArgumentOutOfRangeException ex) { throw new JsonException($"A number here must be a whole number between -{NumberOrKeyword.MaxMagnitude:0} and {NumberOrKeyword.MaxMagnitude:0} (got {written.ToString(System.Globalization.CultureInfo.InvariantCulture)})", ex); }
            case JsonTokenType.String: return NumberOrKeyword.OfKeyword(reader.GetString() ?? "");
            case JsonTokenType.StartObject:
            {
                using var doc = JsonDocument.ParseValue(ref reader);
                var root = doc.RootElement;
                if (root.TryGetProperty("ref", out var refEl) && refEl.ValueKind == JsonValueKind.String)
                    return NumberOrKeyword.OfRef(refEl.GetString()!, root.TryGetProperty("of", out var ofEl) ? ofEl.GetString() ?? "count" : "count");
                if (root.TryGetProperty("op", out var opEl) && opEl.ValueKind == JsonValueKind.String)
                {
                    if (!root.TryGetProperty("args", out var argsEl) || argsEl.ValueKind != JsonValueKind.Array) throw new JsonException($"An arithmetic amount needs an `args` array: {{\"op\": \"{opEl.GetString()}\", \"args\": [ ... ]}}");
                    var args = new List<NumberOrKeyword>();
                    foreach (var a in argsEl.EnumerateArray()) args.Add(JsonSerializer.Deserialize<NumberOrKeyword>(a.GetRawText(), options)!);
                    return NumberOrKeyword.OfExpression(opEl.GetString()!, args);
                }
                if (root.TryGetProperty("subject", out _) && root.TryGetProperty("count", out _))
                    return NumberOrKeyword.OfMeasure(JsonSerializer.Deserialize<EffectPer>(root.GetRawText(), options)!);
                throw new JsonException("Expected a number, a keyword string, a {\"ref\": id, \"of\": \"count\"} reference, a {\"op\": ..., \"args\": [...]} expression or a {\"subject\": ..., \"count\": ...} measure");
            }
            default:
                throw new JsonException($"Expected a number, a keyword string or a result reference, got {reader.TokenType}");
        }
    }

    public override void Write(Utf8JsonWriter writer, NumberOrKeyword value, JsonSerializerOptions options)
    {
        if (value.Number.HasValue) writer.WriteNumberValue(value.Number.Value);
        else if (value.IsRef) { writer.WriteStartObject(); writer.WriteString("ref", value.RefId); writer.WriteString("of", value.RefOf ?? "count"); writer.WriteEndObject(); }
        else if (value.IsExpression)
        {
            writer.WriteStartObject(); writer.WriteString("op", value.Op);
            writer.WritePropertyName("args"); writer.WriteStartArray();
            foreach (var a in value.Args!) Write(writer, a, options);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        else if (value.IsMeasure)
        {
            var m = value.Measure!;
            writer.WriteStartObject();
            writer.WriteString("subject", m.Subject); writer.WriteString("count", m.Count);
            if (m.Filter is { Count: > 0 }) { writer.WritePropertyName("filter"); writer.WriteStartObject(); foreach (var (k, v) in m.Filter) writer.WriteString(k, v); writer.WriteEndObject(); }
            if (m.Ref != null) writer.WriteString("ref", m.Ref);
            if (m.Of != null) writer.WriteString("of", m.Of);
            writer.WriteEndObject();
        }
        else writer.WriteStringValue(value.Keyword);
    }
}

/// <summary>
/// A `target` field is normally a plain selector keyword (`"self"`,
/// `"activeOpponent"`, `"chooseOwnWater"`, ...). It can also be a reference
/// object (`{"ref": "flip", "of": "target"}`) pulling a value another effect
/// in the same resolution chain already resolved and tagged with a matching
/// `"id"` - see ResolutionContext.Results and Misty's card for the motivating case
/// (flip until tails, attaching Energy to the SAME chosen Pokemon each time).
/// </summary>
[JsonConverter(typeof(EffectTargetConverter))]
public sealed class EffectTarget
{
    public string? Keyword { get; init; }
    public string? RefId { get; init; }
    public string? RefOf { get; init; }

    public bool IsRef => RefId != null;

    /// <summary>
    /// The canonical object form of a target (targeting-schema §3/§5/§7), parsed once at load time:
    /// {"type": "self"}, or {"query": {...}, "selection": {...}}. Null for the shorthand forms above, which
    /// EffectTargets desugars on demand. This is what lets a card author `distribute`, `required`,
    /// `selectedBy`, `attachedTo`, etc. directly in JSON.
    /// </summary>
    public TargetSpec? Spec { get; init; }

    public static EffectTarget OfKeyword(string keyword) => new() { Keyword = keyword };

    /// <summary>A bare keyword string converts to a keyword target, so a field that may be EITHER a keyword or a canonical object (MoveEnergy's `destination`) can still be assigned a string in code.</summary>
    public static implicit operator EffectTarget?(string? keyword) => keyword == null ? null : OfKeyword(keyword);
}

public sealed class EffectTargetConverter : JsonConverter<EffectTarget>
{
    public override EffectTarget Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return EffectTarget.OfKeyword(reader.GetString() ?? "");

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.TryGetProperty("ref", out var refEl))
            {
                string refId = refEl.GetString() ?? "";
                string refOf = root.TryGetProperty("of", out var ofEl) ? ofEl.GetString() ?? "target" : "target";
                return new EffectTarget { RefId = refId, RefOf = refOf };
            }
            // Canonical TargetSpec object form (targeting-schema): {"type": ...} or {"query": ..., "selection": ...}.
            // Malformed specs fail the LOAD (with a path-bearing message), not the game.
            if (root.TryGetProperty("query", out _) || root.TryGetProperty("type", out _))
            {
                try { return new EffectTarget { Spec = TargetSpecParser.Parse(root) }; }
                catch (FormatException ex) { throw new JsonException($"Invalid target: {ex.Message}", ex); }
            }
            // An object that is none of the shapes above (a typo'd `{"querry": ...}`, a stray `{}`) used to load as an empty target, which every effect then
            // quietly replaced with its own default - so a mistyped Damage target hit the Defending Pokemon. It fails the LOAD instead.
            var keys = string.Join(", ", root.EnumerateObject().Select(p => $"\"{p.Name}\""));
            throw new JsonException($"Invalid target: an object target must have \"ref\", \"query\" or \"type\", but has {(keys.Length == 0 ? "no members" : keys)}");
        }

        throw new JsonException($"Expected a string or a reference object for a target, got {reader.TokenType}");
    }

    /// <summary>The inverse of Read, so a card definition can be written out (its content hash - see CardDatabase.Identity - is a hash of exactly this).</summary>
    public override void Write(Utf8JsonWriter writer, EffectTarget value, JsonSerializerOptions options)
    {
        if (value.Spec != null) TargetSpecWriter.Write(value.Spec).WriteTo(writer);
        else if (value.IsRef) { writer.WriteStartObject(); writer.WriteString("ref", value.RefId); writer.WriteString("of", value.RefOf ?? "target"); writer.WriteEndObject(); }
        else if (value.Keyword != null) writer.WriteStringValue(value.Keyword);
        else { writer.WriteStartObject(); writer.WriteEndObject(); } // only a hand-built `new EffectTarget()`: no JSON shape loads as one any more
    }
}

/// <summary>
/// Shape of a whole card-set JSON file (e.g. data/cards/base-set.json).
/// </summary>
public sealed class CardSetFile
{
    public string SetId { get => _setId; init => _setId = value ?? ""; }
    private string _setId = "";
    public int SetVersion { get; init; }
    public List<CardDefinition> Cards { get => _cards; init => _cards = value ?? new(); }
    private List<CardDefinition> _cards = new();
}

/// <summary>
/// A single card definition. This is pure data - deserialized straight from
/// JSON and never mutated at runtime. CardInstance (the runtime copy) only
/// ever references a definition by its Key, never copies it.
/// </summary>
public sealed class CardDefinition
{
    public string Id { get => _id; init => _id = value ?? ""; }
    private string _id = "";
    public string Name { get => _name; init => _name = value ?? ""; }
    private string _name = "";

    /// <summary>Optional translated display name. Name remains the canonical identity used by rules and lookup.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LocalizedText? DisplayName { get; init; }

    /// <summary>The name in every locale the card data has: <see cref="DisplayName"/>, with <see cref="Name"/> as the English when it names none.</summary>
    [JsonIgnore]
    public LocalizedText LocalizedName => DisplayName is { } shown
        ? shown.Values.ContainsKey("en") ? shown : new LocalizedText(new Dictionary<string, string>(shown.Values) { ["en"] = Name })
        : LocalizedText.FromPlainString(Name);

    /// <summary>"pokemon" | "trainer"</summary>
    public CardType? CardType { get; init; }

    public PokemonDefinition? Pokemon { get; init; }
    public TrainerDefinition? Trainer { get; init; }

    /// <summary>
    /// The Pokemon-shaped view of this card WHILE IT IS IN PLAY (Active/Bench): a Pokemon card's own
    /// definition, or - for a Trainer that is played as a Pokemon (a Fossil) - its `playAsPokemon` block.
    /// Everything that reads a card that is ON THE BOARD (HP, attacks, abilities, weakness, retreat) goes through
    /// this, so a Fossil in play is an ordinary Pokemon to the rest of the engine. Rules about cards NOT in play
    /// ("is this a Basic Pokemon in my hand?", evolution from hand, Poke Ball's deck filter) deliberately keep
    /// reading <see cref="Pokemon"/>: a Fossil in hand is not a Pokemon card.
    /// </summary>
    public PokemonDefinition? InPlayPokemon => Pokemon ?? Trainer?.PlayAsPokemon;

    // Populated by CardDatabase when a set file is loaded; not part of the
    // per-card JSON (they live at the set-file level).
    public string SetId { get; internal set; } = "";
    public int SetVersion { get; internal set; }

    /// <summary>Unique lookup key: "{setId}:{id}", e.g. "A1:A1-001".</summary>
    public string Key => $"{SetId}:{Id}";
}

public sealed class PokemonDefinition
{
    /// <summary>"basic" | "stage1" | "stage2"</summary>
    public PokemonStage Stage { get; init; } = PokemonStage.Basic;
    public string? EvolvesFrom { get; init; }
    public int Hp { get; init; }
    public List<string> Types { get => _types; init => _types = value ?? new(); }
    private List<string> _types = new();
    public string? Weakness { get; init; }
    public int RetreatCost { get; init; }

    /// <summary>Points the opponent scores when this Pokemon is Knocked Out (1 for a regular Pokemon, 2 for an "ex", 3 for a "Mega ex"). Unset: the ruleset's win.pointsPerKnockout.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? KnockoutPoints { get; init; }

    /// <summary>Card tags from data/vocabulary/tags.json ("ancient", "future", "ultra_beasts", "dual_type"); read by the `tag` check. Omitted for nearly every card, and then not part of the card's content hash.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Tags { get; init; }

    /// <summary>False for a Pokemon that can never retreat regardless of Energy (a Fossil: "This card can't retreat"). Enforced by Retreat and legal-action generation.</summary>
    public bool CanRetreat { get; init; } = true;
    public List<AttackDefinition> Attacks { get => _attacks; init => _attacks = value ?? new(); }
    private List<AttackDefinition> _attacks = new();
    public List<AbilityDefinition> Abilities { get => _abilities; init => _abilities = value ?? new(); }
    private List<AbilityDefinition> _abilities = new();
}

public sealed class AttackDefinition
{
    public string Id { get => _id; init => _id = value ?? ""; }
    private string _id = "";
    public LocalizedText Name { get => _name; init => _name = value ?? LocalizedText.Empty; }
    private LocalizedText _name = LocalizedText.Empty;
    public List<string> Cost { get => _cost; init => _cost = value ?? new(); }
    private List<string> _cost = new();

    /// <summary>Null for attacks whose damage is entirely computed by effects (e.g. a pure-utility attack).</summary>
    public int? Damage { get; init; }
    public List<EffectData> Effects { get => _effects; init => _effects = value ?? new(); }
    private List<EffectData> _effects = new();

    public LocalizedText? Text { get; init; }

    /// <summary>"This attack's damage isn't affected by Weakness" (Hitmonchan ex): no Weakness bonus, and no Bounded Field doubling, whatever the defender is weak to. Omitted for nearly every attack.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IgnoresWeakness { get; init; }

    /// <summary>
    /// "This attack's damage isn't affected by Weakness or by any effects on your opponent's Active Pokemon" (Ledian, Staryu, Starmie): besides Weakness (and Bounded Field), the damage skips every
    /// reduction or bonus the OPPONENT's side contributes (the defender's incoming-damage tags and passives, Cheren's -100) and "prevent all damage" effects. What the attacker's own side adds
    /// (its outgoing modifiers, Giovanni) still applies. Omitted for nearly every attack.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IgnoresOpposingEffects { get; init; }

    /// <summary>
    /// Other Energy this attack can be paid with while a condition holds ("If this Pokemon has damage on it, this attack can be used for 1 [L] Energy" - Boltund). The attacker may pay
    /// either the printed cost or an alternative whose `condition` holds (read live, from the attacker's point of view). Omitted for nearly every attack.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<AlternateCost>? AlternateCosts { get; init; }
}

/// <summary>One alternative way to pay for an attack: this Energy instead, while the condition holds.</summary>
public sealed class AlternateCost
{
    public List<string> Cost { get => _cost; init => _cost = value ?? new(); }
    private List<string> _cost = new();
    public List<EffectCondition> Condition { get => _condition; init => _condition = value ?? new(); }
    private List<EffectCondition> _condition = new();
}

/// <summary>The recognised values of <see cref="AbilityDefinition.Usage"/> (null/omitted = unlimited activations per turn).</summary>
public static class AbilityUsage
{
    public const string OnceEachTurn = "onceEachTurn", Passive = "passive";
    public static bool IsKnown(string? usage) => usage is null or OnceEachTurn or Passive;
}

/// <summary>
/// The recognised values of <see cref="AbilityDefinition.Trigger"/>: the moment a TRIGGERED ability is offered to its controller. "Once during your turn, when you play this
/// Pokemon from your hand to evolve 1 of your Pokemon, you may ..." is <c>onEvolve</c>; "... when you put this Pokemon from your hand onto your Bench ..." is <c>onBench</c>.
/// </summary>
public static class AbilityTriggers
{
    public const string OnEvolve = "onEvolve", OnBench = "onBench";
    public static bool IsKnown(string? trigger) => trigger is OnEvolve or OnBench;
    public static readonly string[] Names = { OnEvolve, OnBench };
}

public sealed class AbilityDefinition
{
    public string Id { get => _id; init => _id = value ?? ""; }
    private string _id = "";
    public LocalizedText Name { get => _name; init => _name = value ?? LocalizedText.Empty; }
    private LocalizedText _name = LocalizedText.Empty;

    /// <summary>
    /// Makes this a TRIGGERED ability (see <see cref="AbilityTriggers"/>): it is never activated with UseAbilityAction. At the moment named, the engine asks the controller
    /// whether to use it (a yes/no choice - "you may"); on yes its effects run exactly like an activated ability's, choices included. Omitted: an ordinary ability.
    /// </summary>
    public string? Trigger { get; init; }

    /// <summary>
    /// How the ability is activated (see <see cref="AbilityUsage"/>): omitted = the controller may activate it any number of times during
    /// their own turn via UseAbilityAction; "onceEachTurn" = at most once per turn; "passive" = never activated - its effects are always on
    /// while the card is in play (see Effects/Modifiers.cs).
    /// </summary>
    public string? Usage { get; init; }
    /// <summary>ANDed predicates that must hold for the ability to be ACTIVATED at all ("Once during your turn, if this Pokemon is in the Active Spot, you may ..."). Not the same as an effect's own `condition`, which only skips that effect.</summary>
    public List<EffectCondition>? Condition { get; init; }
    public string? Description { get; init; }
    public List<EffectData> Effects { get => _effects; init => _effects = value ?? new(); }
    private List<EffectData> _effects = new();
    public LocalizedText? Text { get; init; }
}

public sealed class TrainerDefinition
{
    public TrainerKind Kind { get; init; } = TrainerKind.Item;
    public List<EffectData> Effects { get => _effects; init => _effects = value ?? new(); }
    private List<EffectData> _effects = new();
    public LocalizedText? Text { get; init; }
    /// <summary>Conditions that must hold before the Trainer can be played from hand.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<EffectCondition>? PlayCondition { get; init; }

    /// <summary>
    /// Present on a Trainer card that is played onto the Bench AS A POKEMON instead of being resolved and discarded (a Fossil:
    /// "Play this card as if it were a 40-HP Basic Pokemon"). The block is a full PokemonDefinition - HP, stage, types, `canRetreat`,
    /// and any abilities (a Fossil's "discard this card from play" is an ordinary ability whose effect is `Discard` of `{"type":"self"}`) -
    /// so nothing about being a Fossil is hard-coded in the engine. See CardDefinition.InPlayPokemon.
    /// </summary>
    public PokemonDefinition? PlayAsPokemon { get; init; }

    /// <summary>
    /// A Stadium's usable ability: "Once during each player's turn, that player may ..." (Arcade, Area Zero, Mesagoza). Each player may use it once per turn while the Stadium is in play; a
    /// replacement Stadium starts fresh. Its effects run as the player using it (`self`), exactly like an ability's. `usage` is not used: it is always once each turn.
    /// </summary>
    public AbilityDefinition? Ability { get; init; }

    /// <summary>A Stadium's end-of-turn effects: "At the end of each player's turn, that player ..." (Hiking Trail, Soothing Shore). They run after the Checkup and the Pokemon's own end-of-turn reactions, as the player whose turn it was (`self`). They cannot ask for a choice.</summary>
    public List<EffectData>? EndOfTurn { get; init; }
}

/// <summary>Which Pokemon a Denial concerns: a slot (`position`: "active" | "bench") and/or the legacy `filter` vocabulary (type / stage / name / cardType).</summary>
public sealed class DenialScope
{
    public string? Position { get; init; }
    public Dictionary<string, string>? Filter { get; init; }
}

/// <summary>
/// One entry in an effects array (Damage, Draw, Search, SearchRandom,
/// AttachEnergy, Switch, ApplyStatus, Heal, FlipCoins, DamageModifier,
/// VariableDamage, RetreatCost, ...). Kept as one flexible record - matching
/// the JSON's loosely-typed shape - rather than one C# class per effect type,
/// so adding a new effect's data shape stays a JSON-schema decision, not a
/// type change.
/// </summary>
public sealed record EffectData
{
    public string Type { get => _type; init => _type = value ?? ""; }
    private string _type = "";

    /// <summary>Plain selector keyword, or a {"ref": "...", "of": "target"} reference to another effect's resolved target.</summary>
    public EffectTarget? Target { get; init; }

    /// <summary>Usually a number; sometimes a keyword like "all" (EnergyDiscard/MoveEnergy) or "playerChoice".</summary>
    public NumberOrKeyword? Amount { get; init; }

    /// <summary>Legacy single-coin shorthand (e.g. Pikachu's original 50% paralysis). Prefer FlipCoins for new cards.</summary>
    public double? Chance { get; init; }
    [JsonConverter(typeof(StatusOrAllConverter))] public StatusCondition? Status { get; init; }
    /// <summary>"random": the engine picks instead of the card naming one. ApplyStatus: one Special Condition from `statuses` (default all five) that is not already on the target ("1 Special Condition from among Burned, Confused and Poisoned is chosen at random", Dustox, Alolan Muk ex); Denial: one of the target's attacks ("1 of your opponent's Active Pokemon's attacks is chosen at random", Quagsire).</summary>
    public string? Pick { get; init; }
    /// <summary>The attack, by its English name, that a `CoinModifier` is about ("the Rabbit Jumping attack used by your Pokemon").</summary>
    public string? Attack { get; init; }
    /// <summary>CreateCard: the name of the card made from outside the game ("Sweet Honey"). EvolvesAs: the name of the Pokemon this one may also evolve as ("Eevee").</summary>
    public string? Card { get; init; }
    /// <summary>CreateCard: what the new card is marked as. Only "rental" exists.</summary>
    public CardTag? Tag { get; init; }
    /// <summary>ApplyStatus `asleep`: how many coins the Pokemon's owner flips at each Checkup to wake it, which it does only when ALL are heads ("flips 2 coins ... still Asleep if either is tails" - Jigglypuff). Omitted: the usual one coin.</summary>
    public int? RecoveryCoins { get; init; }
    /// <summary>ApplyStatus `poisoned`: the Poison damage this Pokemon takes at each Checkup instead of the ruleset's amount ("Do 30 damage to this Pokemon instead of the usual amount for this Special Condition" - Mega Victreebel ex). Standing bonuses (Nihilego's More Poison) are still added. Omitted: the usual amount.</summary>
    public int? PoisonDamage { get; init; }
    /// <summary>The Special Conditions an ApplyStatus with `pick: "random"` chooses from. Omitted: all five.</summary>
    public List<StatusCondition>? Statuses { get; init; }
    public EnergyChoice? EnergyType { get; init; }
    /// <summary>"Fire, Water or Lightning Energy" (Elemental Switch): several acceptable Energy types. Used instead of `energyType` when a card names more than one.</summary>
    public List<EnergyType>? EnergyTypes { get; init; }
    /// <summary>
    /// Where an effect takes from: a board selector or zone keyword; for MoveEnergy also a reference to a Pokemon an earlier effect selected, <c>{"ref": id, "of": "target"}</c> (internally <c>ref:&lt;id&gt;</c>, see <see cref="KeywordOrRef"/>).
    /// (What it means depends on the effect's Type: AttachEnergy reads "energyZone" / "discardPile" here; MoveEnergy a board selector like "benchSelf", and reuses Destination the same way, e.g. "activeSelf".)
    /// </summary>
    [JsonConverter(typeof(SourceConverter))] public string? Source { get; init; }
    /// <summary>A search's filter: key to value. A value may be a list ("Super Potion", "Max Repel" or "Full Heal"): it is kept as one string with the names joined by <see cref="FilterConverter.Separator"/> and matches a card that has ANY of them.</summary>
    [JsonConverter(typeof(FilterConverter))] public Dictionary<string, string>? Filter { get; init; }
    public int? Count { get; init; }
    /// <summary>
    /// Where something goes. Search/SearchRandom: a zone name ("hand" / "bench") - read it through `.Keyword`. MoveEnergy: the POKEMON that receives the
    /// Energy, written exactly like any other `target` - a keyword ("activeSelf", "self"), a `{ref}`, or a canonical `{query, selection}` object when the
    /// player chooses ("1 of your Benched Pokemon"), which is then resolved by the shared targeting pipeline (pauses and resumes like any other choice).
    /// </summary>
    public EffectTarget? Destination { get; init; }

    /// <summary>An id this effect's resolution can be referenced by (e.g. FlipCoins pinning a chosen target so onHeads reuses it - see Misty).</summary>
    public string? Id { get; init; }

    // --- Damage Modifier Effect Schema (see docs/damage-modifier-schema.md) ---
    /// <summary>"outgoing" | "incoming" - whose damage this modifies.</summary>
    public Direction? Direction { get; init; }
    /// <summary>A stored outgoing damage modifier also applies to hits on the opponent's Bench.</summary>
    public bool? AppliesToBench { get; init; }
    /// <summary>A passive, incoming `DamagePrevention` also stops damage dealt to its holder by the OPPONENT'S Abilities, not only by their attacks (Protective Poncho: "by your opponent's attacks and Abilities"). Without it an Ability's damage is subject to no prevention.</summary>
    public bool? IncludesAbilityDamage { get; init; }
    /// <summary>Passive damage modifiers with the same group contribute once per recipient.</summary>
    public string? NonStackingGroup { get; init; }
    /// <summary>"instance" | "team" | "global" - see docs/damage-modifier-schema.md.</summary>
    public Binding? Binding { get; init; }
    /// <summary>"instant" | "thisTurn" | "opponentNextTurn" | "yourNextTurn" | "permanent" (see Durations); Denial also accepts "untilLeavesActive".</summary>
    public Duration? Duration { get; init; }
    /// <summary>For VariableDamage: what to count and on whom.</summary>
    public EffectPer? Per { get; init; }
    /// <summary>For VariableDamage, in place of `amount`: a table indexed by the count (`amounts[0]` for none, `amounts[1]` for one, ...), for a bonus that does not grow evenly ("1 heads 20 more, 2 heads 50 more, 3 heads 120 more": Iron Moth). A count past the end of the table uses the last entry.</summary>
    public List<int>? Amounts { get; init; }
    /// <summary>Optional ANDed predicates gating the effect.</summary>
    public List<EffectCondition>? Condition { get; init; }
    /// <summary>For LookAtDeck with a `filter`: where the looked-at cards that did NOT match go - "bottom" (the bottom of the deck, in the order they were seen). Omitted: they stay on top. For RevealDeck with a `count`: "shuffle" shuffles the deck once the cards have been seen (Golurk).</summary>
    public DeckRemainder? Remainder { get; init; }
    /// <summary>For LookAtDeck: the player CHOOSES this many of the cards looked at and puts them into the hand (`destination: "hand"`); `remainder` says where the rest go: "shuffle" (back into the deck, which is shuffled), "bottom", or omitted (on top). Serena's Choice.</summary>
    public int? Take { get; init; }
    /// <summary>For EvolveFromHand: true takes a card that evolves from a Pokemon that evolves from the target, skipping the middle stage (Rare Candy: a Stage 2 onto a Basic).</summary>
    public bool? SkipStage { get; init; }
    /// <summary>For ShuffleIntoDeck: true shows the cards shuffled in from a hand to BOTH players (Prank Spinner, Krookodile, Amoonguss); omitted, they are shuffled in face down. For RevealHand: true shows the cards to BOTH players ("reveal all Sweet Honey in your hand" - Honey Rush), not just to the player the effect belongs to. Combine with `filter` to show only the matching cards.</summary>
    public bool? Public { get; init; }
    /// <summary>For Discard and ShuffleIntoDeck, in an attack: true makes it happen BEFORE the attack's damage, as the printed text says ("Before doing damage, discard all Pokemon Tools from your opponent's Active Pokemon": Hariyama, Starly, Rookidee, Corvisquire), so the Tools no longer reduce or prevent the hit. Left out, a Discard happens after the damage, like every other effect (Purrloin's "Discard all Pokemon Tools" says no "before"). Meaningless outside an attack.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? BeforeDamage { get; init; }
    /// <summary>For CopyAttack: whether the user must also have the Energy the copied attack asks for (default true). False: only the copying attack's own cost applies.</summary>
    public bool? RequireCost { get; init; }
    /// <summary>For CopyAttack: whose attacks may be copied - "defending" (the Defending Pokemon's, default; Mew ex) or "opponentPokemon" (any of the opponent's Pokemon in play, Active or Benched; Ditto), or "opponentHandAndDeck" (every attack printed on a Pokemon card in the opponent's hand or deck; the engine picks one at random, nobody chooses: Mew). With "opponentHandAndDeck" the Energy cost is still a requirement unless `requireCost` is false; an attack that cannot be paid for does nothing.</summary>
    public CopySource? CopyFrom { get; init; }
    /// <summary>For CopyAttack: "nothing" = every attack in scope is on offer, whether or not the user has the Energy for it, and choosing one it cannot pay for makes the attack do nothing (Ditto). Omitted: see `requireCost`.</summary>
    public UnpayableAction? OnUnpayable { get; init; }
    /// <summary>
    /// For a timed DamageModifier: predicates the stored modifier checks every time it is READ, rather than once when it is left (`condition` is the latter).
    /// Evaluated from the point of view of the Pokemon the damage channel is read for - `self` is the attacker for an outgoing modifier, the defender for an incoming one -
    /// so "attacks used by your Ninetales do +30" is `appliesWhen: [{subject: self, check: name, value: [...]}]`.
    /// </summary>
    public List<EffectCondition>? AppliesWhen { get; init; }

    // --- Reaction (docs/reaction-schema.md) ---
    /// <summary>For Reaction: the event it answers - "damaged", "energyAttachedFromZone", "toolAttached" or "endOfTurn" (see ReactionEvents).</summary>
    public ReactionTrigger? On { get; init; }
    /// <summary>For Reaction: what to do when it fires. Inside it `{"ref": "holder"}` is the Pokemon the reaction belongs to and `{"ref": "attacker"}` the Pokemon that attacked it.</summary>
    public List<EffectData>? Then { get; init; }
    /// <summary>For a timed Reaction: "spot" leaves it on the spot (Active, or a Bench position) of the Pokemon its `target` picks rather than on that Pokemon; inside `then`, `holder` is whichever Pokemon is in the spot when it fires. Omitted: "pokemon".</summary>
    public ReactionAnchor? Anchor { get; init; }

    // --- Choose ---
    /// <summary>For Choose ("Choose 1: ① ... ② ..."): two to four options, one of which the player picks. See <see cref="EffectOption"/>.</summary>
    public List<EffectOption>? Options { get; init; }

    // --- Switch ---
    /// <summary>"controller" | "opponent" - who picks the replacement, relative to the acting player.</summary>
    public Chooser? Chooser { get; init; }

    // --- CostModifier ---
    /// <summary>"retreat" | "attack" - which cost this adjusts. An attack-cost change names the Energy type it adds or removes in `energyType` (default colorless).</summary>
    public CostKind? CostType { get; init; }
    /// <summary>Optional: restricts an attack-cost CostModifier to one attack id. Unused for retreat.</summary>
    public string? AttackId { get; init; }

    // --- AttachEnergy multi-target forms (docs/energy-manipulation-schema.md section 1, targeting-schema section 16) ---
    /// <summary>"each" (attach `amount` to every candidate) | "playerChoice" (the controller splits `pool` units among the candidates, however they like). Omitted = the default single recipient.</summary>
    public Distribution? Distribution { get; init; }
    /// <summary>Total units to divide when Distribution is "playerChoice": a number, or `{"ref": id}` for what an earlier effect produced (Moltres ex: one Energy per heads).</summary>
    public NumberOrKeyword? Pool { get; init; }
    /// <summary>AttachEnergy from the Energy Discard Pile: `amount` is how many DIFFERENT types to attach, one Energy of each, each to a Pokemon the player picks (Professor Sada). One decision: which type goes to which Pokemon.</summary>
    public bool? DifferentTypes { get; init; }
    /// <summary>A distributed AttachEnergy / MoveEnergy (`distribution: "playerChoice"`): the most ONE recipient may be given ("1 Energy each to 2 of your Benched Pokemon": `pool` 2, `perRecipient` 1).</summary>
    public int? PerRecipient { get; init; }

    // --- MoveEnergy ---
    // (reuses Source/Destination above as board selectors, e.g. "benchSelf" -> "activeSelf")

    // --- Denial (docs/denial-schema.md) ---
    /// <summary>For Denial: WHAT is forbidden - a registered denial kind ("attack", "retreat", "abilities", "evolve", "attachEnergyFromZone", "supporter", "item").</summary>
    public string? Deny { get; init; }
    /// <summary>For Denial: narrows which Pokemon the prohibition concerns (player-bound kinds, and passive "global" denials). Uses the same `filter` vocabulary as Search.</summary>
    public DenialScope? Scope { get; init; }
    /// <summary>For Denial: null = flat prohibition; "coinFlip" = the action is allowed to be tried, but a coin is flipped at that moment and tails stops it.</summary>
    public DenialGate? Gate { get; init; }

    // --- EnergyMultiplier (passive) ---
    /// <summary>For EnergyMultiplier: how many units of Energy each matching attached Energy provides (2 = "counts as two").</summary>
    public int? Multiplier { get; init; }

    // --- Flip N Coins mini-language ---
    /// <summary>Number of coins to flip (default 1), or the keyword "untilTails" for a geometric flip.</summary>
    public NumberOrKeyword? Coins { get; init; }
    /// <summary>"all" (every coin must be heads) | "any" (at least one heads) | "each" (default: any heads triggers OnHeads; use PerHeads to scale per-coin).</summary>
    public FlipMode? Mode { get; init; }
    public List<EffectData>? OnHeads { get; init; }
    public List<EffectData>? OnTails { get; init; }
    /// <summary>If set, runs once per heads result instead of using Mode/OnHeads/OnTails (e.g. "20 damage for each heads").</summary>
    public List<EffectData>? PerHeads { get; init; }
}

public sealed class EffectPer
{
    /// <summary>The subject that means "the Pokemon this effect hits", read once it is chosen. Only a Damage has it (Tapu Lele: "for each Energy attached to that Pokemon").</summary>
    public const string TargetSubject = "target";

    /// <summary>Selector: "self" | "activeSelf" | "activeOpponent" | "opponentActive" | ... or <see cref="TargetSubject"/>.</summary>
    public string Subject { get => _subject; init => _subject = value ?? ""; }
    private string _subject = "";
    /// <summary>What to count on the resolved subject, e.g. "energyAttached".</summary>
    public string Count { get => _count; init => _count = value ?? ""; }
    private string _count = "";
    /// <summary>A narrowing of what is counted, in the same shorthand as Search's `filter`. Which keys it takes depends on `count`.</summary>
    /// <remarks>
    /// <para><b>With a player subject and `count: "benchSize"`:</b> only count Benched Pokemon that match - the same shorthand as Search's `filter` (`type`, `stage`, `name`). Pikachu ex: "for each of your Benched [L] Pokemon" is `{"subject": "player", "count": "benchSize", "filter": {"type": "lightning"}}`.</para>
    /// <para><b>With a Pokemon subject and `count: "energyAttached"`:</b> only count Energy of these types - `{ "type": "psychic" }`, or a list of types (Espeon's Brainwave: "20 more damage for each [P] Energy attached to this Pokemon").</para>
    /// <para><b>With a `ref` and `of: "target"`:</b> count the cards the earlier effect selected that match, by any key a Search filter takes ("if that card is an Item, 20 more damage": Pachirisu).</para>
    /// </remarks>
    [JsonConverter(typeof(FilterConverter))] public Dictionary<string, string>? Filter { get; init; }

    /// <summary>Alternative to Subject/Count: scale by what an EARLIER effect produced - `"per": {"ref": "discarded", "of": "count"}` (Camerupt: 30 more damage for each Fire Energy discarded).</summary>
    public string? Ref { get; init; }
    /// <summary>"count" (default) | "target" - see <see cref="NumberOrKeyword.RefOf"/>.</summary>
    public string? Of { get; init; }
}

public sealed class EffectCondition
{
    /// <summary>
    /// What the check is about: a board keyword ("self", "activeOpponent", "benchSelf") for a Pokemon check, a side ("player" / "opponent") for a Player check - or a
    /// reference to a Pokemon an earlier effect selected, written <c>{"ref": "p"}</c> (see <see cref="SubjectRefId"/>). Internally a reference is the text
    /// <c>ref:&lt;id&gt;</c>, which <see cref="KeywordOrRef"/> reads and writes; a plain string that starts with "ref:" is refused at load.
    /// </summary>
    [JsonConverter(typeof(SubjectConverter))] public string Subject { get => _subject; init => _subject = value ?? ""; }
    private string _subject = "";
    /// <summary>The id of the earlier effect this condition is about, when `subject` is a reference; null for a keyword subject.</summary>
    [JsonIgnore] public string? SubjectRefId => KeywordOrRef.IdOf(Subject);
    public string? Check { get; init; }
    /// <summary>
    /// Raw JSON value - shape depends on Check (a string for "name", a number for "energyAttachedBeyondCost", etc.); parsed in ConditionEvaluator.EvaluateCondition.
    /// A numeric check may compare against an earlier result: <c>{"ref": "discarded", "of": "count"}</c> (`of`: count / target / triggered, as for an `amount`).
    /// </summary>
    public JsonElement Value { get; init; }
    public string? Operator { get; init; }
    /// <summary>Energy type the check concerns, e.g. for "energyAttachedBeyondCost".</summary>
    public EnergyType? EnergyType { get; init; }
    public string? Result { get; init; }
    /// <summary>For a subject that names SEVERAL Pokemon ("benchSelf", "allOpponent"): "any" (default) | "all" | "none" of them satisfy the check ("if any of your Benched Pokemon have damage on them").</summary>
    public string? Quantifier { get; init; }
    /// <summary>For a check about an earlier RESULT rather than the board (`triggered`): the `id` of the effect whose result it reads (a FlipCoins, for `triggered`).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Ref { get; init; }
    /// <summary>`true` turns the condition around: it holds when the check (or group) does NOT. Applied last, after any `quantifier`.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Negate { get; init; }
    /// <summary>A group: holds when AT LEAST ONE of these conditions does ("or"). An entry is a check, an `anyOf` or an `allOf`, never a mix. Conditions in a list are ANDed; this is how an OR is written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<EffectCondition>? AnyOf { get; init; }
    /// <summary>A group: holds when EVERY one of these does. Only needed inside an `anyOf` (the top-level list is already "all of").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<EffectCondition>? AllOf { get; init; }
    /// <summary>Members the loader does not read. The loader refuses them before this point (CardMemberCheck, with a hint) unless the load is lenient or the member is a note (`_...`, `x-...`); this only keeps the deserializer, which refuses unmapped members, from failing on those. Never written.</summary>
    [JsonExtensionData, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, JsonElement>? Unread { get; internal set; }
}

/// <summary>
/// A keyword that may instead be a reference to an earlier effect's selection: a condition `subject`, MoveEnergy's `source`. In JSON a reference is an object,
/// <c>{"ref": "id"}</c> (optionally <c>"of": "target"</c>, the only thing a selection can be read as here). In memory it is the text <c>ref:&lt;id&gt;</c>, so the
/// many places that already pass these around as strings keep working, and <see cref="IdOf"/> is the one place that tells the two apart.
/// </summary>
public static class KeywordOrRef
{
    public const string Prefix = "ref:";
    public static string Of(string id) => Prefix + id;
    public static bool IsRef(string? text) => text != null && text.StartsWith(Prefix, StringComparison.Ordinal);
    public static string? IdOf(string? text) => IsRef(text) ? text![Prefix.Length..] : null;
}

public abstract class KeywordOrRefConverter : JsonConverter<string>
{
    protected abstract bool WriteOf { get; }

    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var text = reader.GetString() ?? "";
            if (KeywordOrRef.IsRef(text)) throw new JsonException($"'{text}': write a reference to an earlier result as an object, {{\"ref\": \"{text[KeywordOrRef.Prefix.Length..]}\"}}");
            return text;
        }
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            foreach (var member in root.EnumerateObject())
                if (member.Name is not ("ref" or "of")) throw new JsonException($"A reference has only \"ref\" and \"of\", but this one has \"{member.Name}\"");
            if (!root.TryGetProperty("ref", out var refEl) || refEl.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(refEl.GetString()))
                throw new JsonException("A reference needs a \"ref\": the id of an earlier effect");
            if (root.TryGetProperty("of", out var ofEl) && ofEl.GetString() != "target")
                throw new JsonException($"Only \"of\": \"target\" makes sense here (the Pokemon an earlier effect selected), got {ofEl}");
            return KeywordOrRef.Of(refEl.GetString()!);
        }
        throw new JsonException($"Expected a keyword string or a {{\"ref\": id}} reference, got {reader.TokenType}");
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (KeywordOrRef.IdOf(value) is not { } id) { writer.WriteStringValue(value); return; }
        writer.WriteStartObject();
        writer.WriteString("ref", id);
        if (WriteOf) writer.WriteString("of", "target");
        writer.WriteEndObject();
    }
}

/// <summary>A condition `subject`: a keyword, or <c>{"ref": id}</c>.</summary>
public sealed class SubjectConverter : KeywordOrRefConverter { protected override bool WriteOf => false; }
/// <summary>A search `filter`: each value is a string or a list of strings (a list is stored joined with '|'; no card name contains one).</summary>
public sealed class FilterConverter : JsonConverter<Dictionary<string, string>>
{
    public const char Separator = '|';
    public static IReadOnlyList<string> Split(string value) => value.Split(Separator);
    public override Dictionary<string, string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("a filter is an object of key: value or key: [values]");
        var result = new Dictionary<string, string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString()!; reader.Read();
            if (reader.TokenType == JsonTokenType.String) result[key] = reader.GetString()!;
            else if (reader.TokenType == JsonTokenType.StartArray)
            {
                var items = new List<string>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.String) throw new JsonException($"filter '{key}': a list holds strings");
                    var item = reader.GetString()!;
                    if (item.Contains(Separator)) throw new JsonException($"filter '{key}': '{item}' contains '{Separator}'");
                    items.Add(item);
                }
                if (items.Count == 0) throw new JsonException($"filter '{key}': a list needs at least one value");
                result[key] = string.Join(Separator, items);
            }
            else throw new JsonException($"filter '{key}': a value is a string or a list of strings");
        }
        return result;
    }
    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (k, v) in value)
        {
            writer.WritePropertyName(k);
            if (v.Contains(Separator)) { writer.WriteStartArray(); foreach (var item in Split(v)) writer.WriteStringValue(item); writer.WriteEndArray(); }
            else writer.WriteStringValue(v);
        }
        writer.WriteEndObject();
    }
}

/// <summary>MoveEnergy's `source`: a keyword, or <c>{"ref": id, "of": "target"}</c> - the same shape as its `destination`.</summary>
public sealed class SourceConverter : KeywordOrRefConverter { protected override bool WriteOf => true; }


/// <summary>
/// One option of a Choose effect (docs/authoring-cards-and-effects.md, "Choosing a mode"): `id` names it in the log and the save, `label` is what a client shows the player, `effects` are what
/// it does (an ordinary effect list, which may itself ask the player to choose: it runs in a frame of its own after the question is answered), and `condition`, when present, offers the option
/// only while it holds (it is judged on the acting player's board before the question).
/// </summary>
public sealed record EffectOption
{
    public required string Id { get; init; }
    public LocalizedText? Label { get; init; }
    public List<EffectCondition>? Condition { get; init; }
    public List<EffectData> Effects { get => _effects; init => _effects = value ?? new(); }
    private List<EffectData> _effects = new();
}
