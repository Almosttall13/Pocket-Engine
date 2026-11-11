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

    public static LocalMatchFile FromJson(string json) =>
        JsonSerializer.Deserialize<LocalMatchFile>(json, ActionJson.Options)
        ?? throw new InvalidDataException("The match file is empty.");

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
        if (Version != CurrentVersion) throw new InvalidDataException($"Unsupported local match format version {Version}.");
        if (Controllers is not { Length: 2 } || Controllers.Any(controller => !Enum.IsDefined(controller)))
            throw new InvalidDataException("A local match needs two valid seat controllers.");
        if (string.IsNullOrWhiteSpace(RecordingJson)) throw new InvalidDataException("The match file is missing its recording.");
        var recording = RecordedGame.FromJson(RecordingJson);
        if (recording.Compatibility == null || recording.Actions == null || recording.Outcome == null)
            throw new InvalidDataException("The match recording is missing its compatibility, actions, or outcome.");
        if (recording.Players is not { Count: 2 } || recording.InitialSave != null || recording.Rules != DeckRules.Standard)
            throw new InvalidDataException("A local match must be recorded from the opening of a standard two-player game.");
        return recording;
    }
}
