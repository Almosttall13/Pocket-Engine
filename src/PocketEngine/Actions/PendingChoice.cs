using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Actions;

/// <summary>
/// Describes a decision that effect resolution is currently paused on -
/// "what is being asked, and of whom." Set on GameState.PendingChoice
/// whenever resolution can't proceed synchronously (e.g. Misty needs to
/// know which Water Pokemon to keep attaching Energy to; a knockout needs
/// the affected player to promote a new Active). Only one PendingChoice can
/// be outstanding at a time - PerformAction rejects every action except
/// SubmitChoiceAction while one is set.
///
/// Choices raised by the targeting pipeline (targeting-schema §14.1) are Kind "select" or
/// "distribute" and carry the canonical, frozen `Candidates`. `Options`/`MinCount`/`MaxCount`
/// remain populated as a legacy VIEW of the same data (raw instance ids for pokemon/card
/// candidates; canonical ids for Energy), so existing clients keep working.
/// </summary>
public sealed class PendingChoice
{
    /// <summary>Deterministic per-game counter ("choice-17"), assigned by RulesEngine.NextChoiceContextId. Never a GUID or timestamp - either breaks replay determinism. Empty only for choices built outside the engine.</summary>
    public string ContextId { get; init; } = "";

    /// <summary>Who must answer. This is always the player the choice logically belongs to - e.g. even for a "choose one of your opponent's Pokemon" effect, the ACTING player picks (they're choosing a target from the opponent's board, the opponent isn't choosing anything).</summary>
    public required string PlayerId { get; init; }

    /// <summary>"select" | "distribute" (targeting pipeline: pick a sub-multiset of Candidates / allocate units across them) | "instance" (pick from Options, which are CardInstance ids) | "energyType" (pick from Options, which are energy type names) | "order" (arrange ALL of Options into a sequence - a permutation, not a subset) | "attack" (pick from Options, which are attack ids - Mew ex's Genome Hacking; answered with InstanceIds like "instance"). The last three are the legacy kinds still used by Search/ArrangeDeckTop. | "mode" (pick one of the options of a Choose - "Choose 1: ① ... ②": Options are the option ids, OptionLabels their texts, answered like "instance") | "confirm" (a yes/no question: Options are "yes" and "no", answered like "instance" - a triggered ability being offered, see RulesEngine.Triggers.cs).</summary>
    public required string Kind { get; init; }

    /// <summary>The legal choices, precomputed - a ChoiceResponse must draw only from these.</summary>
    public required IReadOnlyList<string> Options { get; init; }

    public int MinCount { get; init; } = 1;
    public int MaxCount { get; init; } = 1;

    /// <summary>Optional human-readable description of what's being asked (e.g. from TargetSelector.ToString()).</summary>
    public string? Prompt { get; init; }

    /// <summary>
    /// The same question as a message key and arguments, for a client to word in its own language. Presentation only, so never saved: a save, its hash and a
    /// replay's final-state check are unchanged, and a choice read back from a save is worded from <see cref="Prompt"/> (English) instead.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ChoicePrompt? PromptMessage { get; init; }

    /// <summary>The CandidateSet frozen at the moment the choice was raised - never re-derived when the response arrives, so mutating GameState afterwards can't change what was offered.</summary>
    public IReadOnlyList<Candidate> Candidates { get; init; } = Array.Empty<Candidate>();

    /// <summary>The effective cardinality (bounds already clamped to what exists, §7.4). Null for the legacy kinds.</summary>
    public Cardinality? Cardinality { get; init; }

    /// <summary>For a "mode" choice: the text a client shows for each of <see cref="Options"/>, in the same order (omitted when null, so existing saves are unchanged).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? OptionLabels { get; init; }

    /// <summary>For a "mode" choice: each of <see cref="OptionLabels"/> in every locale the card data wrote it in. Presentation only, never saved (like <see cref="PromptMessage"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<LocalizedText>? LocalizedOptionLabels { get; init; }

    /// <summary>
    /// For a "confirm" about using an Ability on some coins: that Ability and the coins. Presentation only, never saved (like <see cref="PromptMessage"/>): a choice
    /// read back from a save is the plain yes or no it always was.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public AbilityOffer? AbilityOffer { get; init; }

    /// <summary>"public" | "chooserOnly" (§14.3): chooserOnly candidates (deck/hand contents) must not be shown to other viewers.</summary>
    public string Visibility { get; init; } = "public";
}

/// <summary>An Ability a "confirm" choice asks about ("yes" uses it): the Pokemon it is on, and the coins it would ignore, in the order they were flipped (true = heads).</summary>
public sealed record AbilityOffer(string InstanceId, string AbilityId, IReadOnlyList<bool> Coins);
