using System.Text.Json.Serialization;
using PocketEngine.Engine;
using PocketEngine.Targeting;

namespace PocketEngine.Model;

public sealed partial class CardInstance
{
    // The generator needs access to CardInstance's private JSON constructor even
    // for metadata used only to write. Nesting preserves that constructor's
    // visibility. Readers keep their established reflection/default contracts.
    [JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, WriteIndented = false)]
    [JsonSerializable(typeof(SaveGame))]
    // LocalizedText's converter writes this contract directly; it is not
    // discoverable by walking its converter-decorated model property.
    [JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
    [JsonSerializable(typeof(IReadOnlyList<Candidate>))]
    internal partial class SaveWriteContext : JsonSerializerContext;
}
