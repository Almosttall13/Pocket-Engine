using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;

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
                throw new InvalidDataException("The local match file has no valid format version.");
            CheckVersion(version);
            return root.Deserialize<LocalMatchFile>(ActionJson.Options)!;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The local match file contains invalid JSON or fields. " + ex.Message, ex);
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
            throw new InvalidDataException("A local match needs two valid seat controllers.");
        if (string.IsNullOrWhiteSpace(RecordingJson)) throw new InvalidDataException("The match file is missing its recording.");
        try { SearchOptions?.Validate(); }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidDataException($"The local match has an invalid search setting ({ex.ParamName}).", ex);
        }
        var recording = RecordedGame.FromJson(RecordingJson);
        if (recording.Players is not { Count: 2 } || recording.InitialSave != null || recording.Rules != DeckRules.Standard)
            throw new InvalidDataException("A local match must be recorded from the opening of a standard two-player game.");
        return recording;
    }

    private static void CheckVersion(int version)
    {
        if (version != CurrentVersion)
            throw new InvalidDataException($"Unsupported local match format version {version}. This client reads version {CurrentVersion}.");
    }
}
