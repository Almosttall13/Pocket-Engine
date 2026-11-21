using System.Collections.Concurrent;
using System.Diagnostics;

namespace PocketEngine.Simulation;

/// <param name="Parallelism">Games played at the same time (each on its own engine).</param>
/// <param name="GameLimit">Play at most this many games in this call (the run can be continued): for chunking a long run and for tests.</param>
/// <param name="Progress">Called after every game, from the thread that played it, one call at a time.</param>
/// <param name="SearchLog">Also write every decision of the search agents to `search.jsonl` (the per-game summaries in the records are always written).</param>
/// <param name="Where">Play only the games this accepts (the rest stay unplayed): a sequential comparison plays one round of pairs at a time.</param>
public sealed record RunOptions(int Parallelism = 1, int? GameLimit = null, CancellationToken Cancel = default, Action<RunProgress>? Progress = null, Func<PlannedGame, bool>? Where = null, bool SearchLog = false);

public sealed record RunProgress(int Done, int Total, int Errors, TimeSpan Elapsed, GameRecord Last);

/// <param name="Total">Games in the schedule.</param>
/// <param name="AlreadyDone">Records the run already held when this call started.</param>
/// <param name="PlayedNow">Games this call played (errors included).</param>
/// <param name="Errors">Records in the whole run that are errors.</param>
/// <param name="Cancelled">The call stopped early because it was asked to; the games in progress were finished and recorded.</param>
public sealed record RunSummary(int Total, int AlreadyDone, int PlayedNow, int Errors, bool Cancelled, TimeSpan Elapsed)
{
    public int Done => AlreadyDone + PlayedNow;
    public int Remaining => Total - Done;
    public bool Complete => Remaining == 0;
}

/// <summary>Plays the games a run has not played yet, in schedule order, on many threads, writing each result as it ends.</summary>
public static class TournamentRunner
{
    /// <summary>
    /// Continues (or, on a new run, starts) the run in `store`. Records already there are checked against the schedule first - an unknown game, a duplicate, or a record that is not the game its id names is refused -
    /// and a half-written last line from a crash is cut off. The result of every game depends only on the game, so any `Parallelism`, any number of interruptions and any chunking give the same records.
    /// A game that throws is recorded as an error and the run goes on.
    /// </summary>
    public static RunSummary Run(RunStore store, GamePlayer player, RunOptions options)
    {
        var clock = Stopwatch.StartNew();
        using var writerLock = store.AcquireWriterLock();
        var schedule = store.ReadManifest().ToSchedule();
        var planned = schedule.Games().ToList();
        var byId = planned.ToDictionary(g => g.Id);
        var existing = store.ReadRecords(repair: true);
        if (options.SearchLog) store.ReadSearchLog(repair: true);
        var done = new HashSet<string>();
        foreach (var r in existing)
        {
            if (!byId.TryGetValue(r.Id, out var g)) throw new InvalidDataException($"{store.GamesPath} has a record for '{r.Id}', which is not a game of this run's schedule");
            if (!r.Matches(g)) throw new InvalidDataException($"{store.GamesPath}: the record for '{r.Id}' does not match the schedule's game of that id (seed, seats or decks differ)");
            if (!done.Add(r.Id)) throw new InvalidDataException($"{store.GamesPath} has two records for '{r.Id}'");
        }
        int errors = existing.Count(r => r.Status == RecordStatus.Error);
        var pending = planned.Where(g => !done.Contains(g.Id) && (options.Where?.Invoke(g) ?? true)).ToList();
        if (options.GameLimit is { } limit) pending = pending.Take(Math.Max(0, limit)).ToList();

        int played = 0; var gate = new object();
        bool cancelled = false;
        if (pending.Count > 0)
        {
            using var appender = store.OpenAppender();
            using var searchAppender = options.SearchLog ? store.OpenSearchLogAppender() : null;
            var po = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.Parallelism), CancellationToken = options.Cancel };
            try
            {
                Parallel.ForEach(Partitioner.Create(pending, EnumerablePartitionerOptions.NoBuffering), po, game =>
                {
                    var t = Stopwatch.StartNew();
                    GameRecord record;
                    try
                    {
                        var result = player.Play(game, options.SearchLog);
                        if (result.Log is { Count: > 0 }) searchAppender!.AppendLines(result.Log.Select(l => l.ToJsonLine())); // before the record: a game with a record has all its lines
                        record = GameRecord.From(result, t.Elapsed);
                    }
                    catch (Exception e) when (e is not OperationCanceledException) { record = GameRecord.Failed(game, e, t.Elapsed); }
                    appender.Append(record);
                    lock (gate)
                    {
                        played++;
                        if (record.Status == RecordStatus.Error) errors++;
                        options.Progress?.Invoke(new RunProgress(existing.Count + played, planned.Count, errors, clock.Elapsed, record));
                    }
                });
            }
            catch (OperationCanceledException) { cancelled = true; }
        }
        return new RunSummary(planned.Count, existing.Count, played, errors, cancelled, clock.Elapsed);
    }
}
