namespace PocketEngine.App;

public sealed partial class MatchController
{
    public Task StartAsync(DeckHandle first, DeckHandle second, SeatController opponent) =>
        StartAsync(first.Definition, second.Definition, opponent);
    public async Task<ReplayContent> OpenReplayAsync(string path)
    {
        var match = await ReadReplayAsync(path).ConfigureAwait(false);
        return new(match.Recording, RulesFor(match.Recording), cards, match.Viewer);
    }
    public async Task<ReplayContent?> OpenFinishedReplayAsync()
    {
        var match = await ReadFinishedMatchAsync().ConfigureAwait(false);
        return match is { } value ? new(value.Recording, RulesFor(value.Recording), cards, value.Viewer) : null;
    }
}
