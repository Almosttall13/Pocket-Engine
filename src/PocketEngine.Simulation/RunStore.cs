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

    public string Directory { get; }
    public string ManifestPath => Path.Combine(Directory, ManifestFile);
    public string GamesPath => Path.Combine(Directory, GamesFile);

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

    public sealed class Appender : IDisposable
    {
        private readonly FileStream _stream;
        private readonly object _gate = new();
        internal Appender(FileStream stream) => _stream = stream;

        /// <summary>Writes the record as one line and flushes it to disk before returning.</summary>
        public void Append(GameRecord record)
        {
            var bytes = Encoding.UTF8.GetBytes(record.ToJsonLine() + "\n");
            lock (_gate)
            {
                _stream.Write(bytes, 0, bytes.Length);
                _stream.Flush(flushToDisk: true);
            }
        }

        public void Dispose() => _stream.Dispose();
    }
}
