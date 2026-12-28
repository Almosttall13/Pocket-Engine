using Avalonia.Controls;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>How long the computer opponent thinks on this phone (Milestone 10): whole matches at a level, played without the table, each decision timed.</summary>
public sealed partial class MotionTrialHost
{
    private const int ThinkingMatches = 3;

    public async Task MeasureThinkingAsync(string level, int matches = ThinkingMatches)
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _controls.IsVisible = false;
        try
        {
            var catalog = _scenes!.Catalog ?? throw new InvalidOperationException("The prepared scenes have no decks.");
            int decisions = 0;
            for (int match = 1; match <= matches; match++)
            {
                var times = await catalog.MeasureThinkingAsync(level, match);
                decisions += times.Count;
                // The reference phone cuts a log line at 1,023 characters.
                foreach (var part in times.Select(t => Math.Round(t)).Chunk(100)) Log(new { Event = "thinking", Level = level, Match = match, Cores = Environment.ProcessorCount, Ms = part });
            }
            Log(new { Event = "done", Runs = decisions });
        }
        catch (Exception error) { Fail(error); }
        finally { _controls.IsVisible = true; _busy = false; }
    }
}
