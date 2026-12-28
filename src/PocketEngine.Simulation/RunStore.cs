using System.Text;

namespace PocketEngine.Simulation;

/// <summary>
/// A run's directory: `manifest.json` (written once, atomically) and `games.jsonl` (one record per finished game, appended as each game ends and flushed to disk, so a crash loses at most the games in flight).
/// Records are in the order games finished, not schedule order; their ids say which game each is.
/// </summary>
public sealed class RunStore
{
    public const string ManifestFile = "manifest.json";
    public const string GamesFile = "games.jsonl";
    public const string LockFile = "run.lock";
    public const string SearchLogFile = "search.jsonl";

    public string Directory { get; }
    public string ManifestPath => Path.Combine(Directory, ManifestFile);
    public string GamesPath => Path.Combine(Directory, GamesFile);
    public string SearchLogPath => Path.Combine(Directory, SearchLogFile);

    private RunStore(string directory) => Directory = directory;

    /// <summary>Starts a run in `directory` (created if needed). A directory that already holds a run is refused: continue it, or choose another.</summary>
    public static RunStore Create(string directory, RunManifest manifest)
    {
        directory = Path.GetFullPath(directory);
        if (File.Exists(Path.Combine(directory, ManifestFile)) || File.Exists(Path.Combine(directory, GamesFile)))
            throw new InvalidOperationException($"{directory} already holds a run. Continue it with `tournament resume`, or choose another directory.");
        System.IO.Directory.CreateDirectory(directory);
        var store = new RunStore(directory);
        string tmp = store.ManifestPath + ".tmp";
        File.WriteAllText(tmp, manifest.ToJson() + "\n", new UTF8Encoding(false));
        File.Move(tmp, store.ManifestPath, overwrite: true);
        File.WriteAllBytes(store.GamesPath, Array.Empty<byte>());
        return store;
    }

    public static RunStore Open(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (!File.Exists(Path.Combine(directory, ManifestFile))) throw new FileNotFoundException($"{directory} holds no run (no {ManifestFile})");
        return new RunStore(directory);
    }

    /// <summary>
    /// Joins parts of one run, each played in a directory of its own (`--shard`), into a new run in `directory`. Parts of different runs (another schedule, agent, deck, card or rule) are refused,
    /// and so is a game that two parts hold or that is not in the schedule. Search logs are joined too. The parts are left as they are.
    /// </summary>
    public static RunStore Merge(string directory, IReadOnlyList<RunStore> parts)
    {
        if (parts.Count == 0) throw new ArgumentException("There are no parts to join", nameof(parts));
        var manifest = parts[0].ReadManifest();
        foreach (var part in parts)
            if (part.ReadManifest().Fingerprint != manifest.Fingerprint) throw new InvalidDataException($"{part.Directory} is not a part of the same run as {parts[0].Directory}");
        var planned = manifest.ToSchedule().Games().ToDictionary(g => g.Id);
        var records = new Dictionary<string, GameRecord>();
        foreach (var part in parts)
            foreach (var r in part.ReadRecords())
            {
                if (!planned.TryGetValue(r.Id, out var game) || !r.Matches(game)) throw new InvalidDataException($"{part.GamesPath}: '{r.Id}' is not a game of this run's schedule");
                if (!records.TryAdd(r.Id, r)) throw new InvalidDataException($"{part.GamesPath}: another part already holds '{r.Id}'");
            }
        var store = Create(directory, manifest);
        using (var games = store.OpenAppender()) games.AppendLines(planned.Keys.Where(records.ContainsKey).Select(id => records[id].ToJsonLine()));
        var log = parts.SelectMany(p => p.ReadSearchLog()).ToList();
        if (log.Count > 0) { using var search = store.OpenSearchLogAppender(); search.AppendLines(log.Select(l => l.ToJsonLine())); }
        return store;
    }

    public RunManifest ReadManifest() => RunManifest.Parse(File.ReadAllText(ManifestPath), ManifestPath);

    /// <summary>
    /// Every complete record. A record is complete once its line ends in a newline; a last line that does not (the machine stopped in the middle of writing it) is not a record, and with
    /// `repair` it is cut off the file so the next record starts cleanly. That game is simply played again: games are reproducible. A line that ends properly but is not a valid record is
    /// damage, not a crash, and is refused with its line number.
    /// </summary>
    public IReadOnlyList<GameRecord> ReadRecords(bool repair = false)
    {
        var records = new List<GameRecord>();
        if (!File.Exists(GamesPath)) return records;
        byte[] bytes;
        // Shared for reading and writing, so `status` can look at a run that is being played (on Windows a reader must allow the writer's open handle).
        using (var fs = new FileStream(GamesPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
        }
        int start = 0, lineNo = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != (byte)'\n') continue;
            lineNo++;
            var line = Encoding.UTF8.GetString(bytes, start, i - start);
            try { records.Add(GameRecord.Parse(line)); }
            catch (System.Text.Json.JsonException e) { throw new InvalidDataException($"{GamesPath} line {lineNo} is not a game record: {e.Message}", e); }
            start = i + 1;
        }
        if (start < bytes.Length && repair)
        {
            using var fs = new FileStream(GamesPath, FileMode.Open, FileAccess.Write, FileShare.Read);
            fs.SetLength(start);
        }
        return records;
    }

    /// <summary>
    /// Takes the right to write to this run, for as long as the returned object lives: a second run (or resume) in the same directory is refused instead of interleaving lines or racing on a repair.
    /// A lock file is used, not sharing flags on the games file, because on Linux file sharing is only advisory; readers (`status`) are not affected.
    /// </summary>
    public IDisposable AcquireWriterLock()
    {
        try { return new FileStream(Path.Combine(Directory, LockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException e) { throw new IOException($"{Directory} is in use: another run is writing to it", e); }
    }

    /// <summary>Opens the games file for appending. Hold the writer lock first.</summary>
    public Appender OpenAppender() => new(new FileStream(GamesPath, FileMode.Append, FileAccess.Write, FileShare.Read));

    /// <summary>Opens the search log (`search.jsonl`, made if absent) for appending. Hold the writer lock first.</summary>
    public Appender OpenSearchLogAppender() => new(new FileStream(SearchLogPath, FileMode.Append, FileAccess.Write, FileShare.Read));

    /// <summary>
    /// The search log's lines, one per decision. A game's lines are written just before its record, so a game that was cut short has all or none of its lines in a complete game's place and may have them twice after
    /// it is played again: the last line for each (game, seat, decision) wins. As in `games.jsonl` a last line without its newline is not a line (and with `repair` is cut off); a damaged complete line is refused with its number.
    /// </summary>
    public IReadOnlyList<SearchLogLine> ReadSearchLog(bool repair = false)
    {
        if (!File.Exists(SearchLogPath)) return new List<SearchLogLine>();
        byte[] bytes;
        using (var fs = new FileStream(SearchLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { bytes = new byte[fs.Length]; fs.ReadExactly(bytes); }
        var lines = new Dictionary<(string, string, int), SearchLogLine>(); var order = new List<(string, string, int)>();
        int start = 0, lineNo = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != (byte)'\n') continue;
            lineNo++;
            SearchLogLine line;
            try { line = SearchLogLine.Parse(Encoding.UTF8.GetString(bytes, start, i - start)); }
            catch (System.Text.Json.JsonException e) { throw new InvalidDataException($"{SearchLogPath} line {lineNo} is not a search log line: {e.Message}", e); }
            var key = (line.Game, line.Seat, line.Decision);
            if (!lines.ContainsKey(key)) order.Add(key);
            lines[key] = line;
            start = i + 1;
        }
        if (start < bytes.Length && repair)
        {
            using var fs = new FileStream(SearchLogPath, FileMode.Open, FileAccess.Write, FileShare.Read);
            fs.SetLength(start);
        }
        return order.Select(k => lines[k]).ToList();
    }

    public sealed class Appender : IDisposable
    {
        private readonly FileStream _stream;
        private readonly object _gate = new();
        internal Appender(FileStream stream) => _stream = stream;

        /// <summary>Writes the record as one line and flushes it to disk before returning.</summary>
        public void Append(GameRecord record) => AppendLines(new[] { record.ToJsonLine() });

        /// <summary>Writes the lines, each ended by a newline, in one write (so another writer's lines never fall between them), and flushes them to disk before returning.</summary>
        public void AppendLines(IEnumerable<string> lines)
        {
            var bytes = Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\n")));
            if (bytes.Length == 0) return;
            lock (_gate)
            {
                _stream.Write(bytes, 0, bytes.Length);
                _stream.Flush(flushToDisk: true);
            }
        }

        public void Dispose() => _stream.Dispose();
    }
}
