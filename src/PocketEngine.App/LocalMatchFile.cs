using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.App.Presentation;

namespace PocketEngine.App;

/// <summary>A portable local match with its controller settings and engine recording.</summary>
public sealed record LocalMatchFile(int Version, SeatController[] Controllers, MctsOptions? SearchOptions, string RecordingJson)
{
    public const int CurrentVersion = 1;

    public string ToJson() => JsonSerializer.Serialize(this, ActionJson.Options);

    public static LocalMatchFile FromJson(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var value)
                || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int version))
                throw MessageErrors.Invalid(MessageRef.Create("file.version.missing"));
            CheckVersion(version);
            return root.Deserialize<LocalMatchFile>(ActionJson.Options)!;
        }
        catch (JsonException ex)
        {
            throw MessageErrors.Invalid(MessageRef.Create("file.json", new TextArgument("error", ex.Message)), ex);
        }
    }

    public static async Task<LocalMatchFile> ReadAsync(string path) =>
        FromJson(await File.ReadAllTextAsync(path).ConfigureAwait(false));

    public async Task WriteAsync(string path)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, ToJson()).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public RecordedGame ReadRecording()
    {
        CheckVersion(Version);
        if (Controllers is not { Length: 2 } || Controllers.Any(controller => !Enum.IsDefined(controller)))
            throw MessageErrors.Invalid(MessageRef.Create("file.seats"));
        if (string.IsNullOrWhiteSpace(RecordingJson)) throw MessageErrors.Invalid(MessageRef.Create("file.recording.missing"));
        try { SearchOptions?.Validate(); }
        catch (ArgumentOutOfRangeException ex)
        {
            throw MessageErrors.Invalid(MessageRef.Create("file.search", new TextArgument("setting", ex.ParamName ?? "")), ex);
        }
        var recording = RecordedGame.FromJson(RecordingJson);
        if (recording.Players is not { Count: 2 } || recording.InitialSave != null || recording.Rules != DeckRules.Standard)
            throw MessageErrors.Invalid(MessageRef.Create("file.opening"));
        return recording;
    }

    private static void CheckVersion(int version)
    {
        if (version != CurrentVersion)
            throw MessageErrors.Invalid(MessageRef.Create("file.version.unsupported", new NumberArgument("version", version), new NumberArgument("current", CurrentVersion)));
    }
}
