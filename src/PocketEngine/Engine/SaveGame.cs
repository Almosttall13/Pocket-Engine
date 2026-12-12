using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>
/// A game saved as data: the whole <see cref="GameState"/> (boards, tags, the pending choice and the continuation frames waiting behind it) plus the
/// position of the random-number stream. Loading it into a fresh engine continues the game exactly as the original would have: same legal actions, same
/// draws, same events. Not saved: the card database and ruleset (the loader supplies the same ones) and the event log (a history, not state).
/// </summary>
public sealed record SaveGame(int Version, SaveCompatibility Compatibility, GameState State, string RngState)
{
    /// <summary>
    /// The schema version: bumped whenever the saved shape changes incompatibly. 1 = state + RNG only; 2 = adds <see cref="Compatibility"/> (ruleset, card
    /// database and RNG identity); 3 and 4 change how the cards under a Pokemon are kept; 5 = the Bench by slot, null for a gap (<see cref="BenchSlots"/>). Only the current version is read; an older save is refused by name rather than guessed at (see docs/save-format.md).
    /// </summary>
    public const int CurrentVersion = 5;
}

internal static class SaveGameJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        Converters = { new DefaultableJsonElementConverter() },
    };

    public static string Serialize(SaveGame save) => JsonSerializer.Serialize(save, WriteOptions.Value);

    /// <summary>Builds the writer's contracts ahead of the first save, so a match's start does not pay for them.</summary>
    public static void PrepareWriter() => WriteOptions.Value.GetTypeInfo(typeof(SaveGame));

    private static readonly Lazy<JsonSerializerOptions> WriteOptions = new(() =>
    {
        var context = new CardInstance.SaveWriteContext(new JsonSerializerOptions(Options));
        return new JsonSerializerOptions(Options)
        {
            TypeInfoResolver = context.WithAddedModifier(info =>
            {
                // Writer-only metadata needs no init-only constructor binding.
                // The reflection reader and its defaults are unchanged.
                if (info.Type == typeof(EffectCondition)) info.CreateObject = () => new EffectCondition();
            }),
        };
    });

    public static SaveGame Deserialize(string json)
    {
        // The version is read first, on its own: an older save has a different shape and must be refused by name, not fail somewhere inside deserialization.
        var header = SaveHeader.Read(json);
        if (header.Version != SaveGame.CurrentVersion)
            throw new SaveIncompatibleException(new[]
            {
                header.Version == 1
                    ? $"save format: version 1 predates compatibility metadata, so the rules and cards it was played with are unknown (this engine reads version {SaveGame.CurrentVersion})"
                : header.Version == 2
                    ? $"save format: version 2 identifies cards by definition only, without the per-card (instance-level) card register this engine checks them against (this engine reads version {SaveGame.CurrentVersion})"
                : header.Version == 3
                    ? $"save format: version 3 kept the cards under a Pokemon and its attached Tools as parallel lists of keys and ids; this engine reads one list of cards for each (version {SaveGame.CurrentVersion})"
                : header.Version == 4
                    ? $"save format: version 4 kept the Bench as a list without gaps; this engine keeps the slot each Benched Pokemon is in (version {SaveGame.CurrentVersion})"
                : header.Version < SaveGame.CurrentVersion
                    ? $"save format: version {header.Version} is older than this engine reads (version {SaveGame.CurrentVersion})"
                    : $"save format: version {header.Version} was written by a newer engine (this engine reads version {SaveGame.CurrentVersion})",
            });
        if (header.Compatibility == null) throw new InvalidDataException("The save has no Compatibility section");
        try
        {
            var save = JsonSerializer.Deserialize<SaveGame>(json, Options);
            if (save?.State == null || string.IsNullOrWhiteSpace(save.RngState))
                throw new InvalidDataException("The save needs game state and a random-number state.");
            ActionJson.RequireNonNull(save.Compatibility, "Compatibility");
            return save;
        }
        catch (JsonException ex) { throw new InvalidDataException("The save is damaged: " + ex.Message, ex); }
    }
}

/// <summary>A JsonElement field that was never set is `default` (kind Undefined), which the stock writer refuses; it is saved as null and read back as default.</summary>
internal sealed class DefaultableJsonElementConverter : JsonConverter<JsonElement>
{
    public override JsonElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return default;
        using var doc = JsonDocument.ParseValue(ref reader);
        return doc.RootElement.Clone();
    }

    public override void Write(Utf8JsonWriter writer, JsonElement value, JsonSerializerOptions options)
    {
        if (value.ValueKind == JsonValueKind.Undefined) writer.WriteNullValue();
        else value.WriteTo(writer);
    }
}

public sealed partial class RulesEngine
{
    /// <summary>
    /// The current game and the RNG position as one JSON string (see <see cref="SaveGame"/>). Legal at any time, including while a choice is pending.
    /// A pure read: it serializes exactly what is there and changes nothing - not the game, not the card register, not the invariant monitor, not the RNG. (A
    /// scenario whose table was edited by hand and not re-baselined saves exactly that, and Load will refuse it as unsound: call
    /// <see cref="RebaselineInvariants"/> first if the edit is meant.) Not from an event listener while an action is being carried out: that game is half-changed, and
    /// its save would load stuck (see <see cref="Exclusively{T}"/>).
    /// </summary>
    public string Save()
    {
        RequireGame();
        if (_fault != null) throw new EngineFault("The engine has faulted, so its game may be unsound and is not saved; load an earlier save or start a new game.", _fault);
        return Exclusively(nameof(Save), () => SaveGameJson.Serialize(new SaveGame(SaveGame.CurrentVersion, CurrentCompatibility(), State!, _rng.Snapshot())));
    }

    /// <summary>The ruleset, card database and random-number identity this engine would stamp on a save (and requires of one it loads).</summary>
    public SaveCompatibility CurrentCompatibility() => SaveCompatibility.Of(_ruleset, _cardDB, _rng);

    /// <summary>Replaces the current game with a saved one and puts the RNG where it was. Events emitted from here on are new; the event bus is untouched.</summary>
    public void Load(string json) => Exclusively(nameof(Load), () => { LoadNow(json); return true; });

    private void LoadNow(string json)
    {
        var save = SaveGameJson.Deserialize(json);
        var differences = save.Compatibility.Differences(CurrentCompatibility());
        if (differences.Count > 0) throw new SaveIncompatibleException(differences);

        if (save.State.Scenario && !AllowScenarios)
            throw new SaveIncompatibleException(new[] { "scenario: this save is a hand-built scenario (a test fixture), and this engine does not allow scenarios (RulesEngine.AllowScenarios)" });

        // Nothing of this engine is touched until the save has been fully vetted: a refused load leaves the game in progress exactly as it was.
        var problems = GameInvariants.Check(save.State, _cardDB, _ruleset, m => Modifiers.MaxHp(_ctx.Contexts.Read(save.State, m.OwnerId, m.InstanceId), m));
        if (problems.Count > 0) throw new InvariantViolation(problems, "the save describes an unsound game");
        // The tags in a save carry effects and predicates that will RUN: they get the checks a card gets when it is loaded.
        var tagProblems = SavedTagValidator.Validate(_cardDB.Registries, save.State);
        if (tagProblems.Count > 0) throw new InvalidDataException("The save carries effect data this engine would not accept in a card:\n  " + string.Join("\n  ", tagProblems));
        var previousRng = _rng.Snapshot();
        try { _rng.Restore(save.RngState); }
        catch (FormatException ex) { _rng.Restore(previousRng); throw new InvalidDataException("The save's random-number state is damaged: " + ex.Message, ex); }
        State = save.State;
        _fault = null; // a loaded game replaces whatever a failed resolution left behind
        _monitor.Reset();
        _recorder = RecordActions && !save.State.Scenario ? ActionRecorder.ForSave(json) : null;
    }
}
