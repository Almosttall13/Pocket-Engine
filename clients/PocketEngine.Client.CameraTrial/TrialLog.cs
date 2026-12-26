using System.Diagnostics;
using System.Globalization;
using PocketEngine.Client.DeckCodes;

namespace PocketEngine.Client.CameraTrial;

/// <summary>
/// What the trial measures, as "PocketEngine.CameraTrial" log lines and in trial.log beside the saved frames (Android/data/&lt;app&gt;/files, read with adb).
/// Frames are kept so that a code the reader misses can be worked on afterwards: the first frame that read each code, and some that found a code
/// but could not read it. They hold only the square inside the guide.
/// </summary>
internal sealed class TrialLog(string folder)
{
    private const int MostMissedFrames = 40;
    private readonly string _run = DateTime.UtcNow.ToString("HHmmss", CultureInfo.InvariantCulture);
    private readonly HashSet<string> _codes = [];
    private readonly List<double> _times = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private string? _last;
    private TimeSpan _seen, _lastRead, _lastMissed = TimeSpan.FromSeconds(-10);
    private TimeSpan _batch;
    private int _tried, _misses, _none, _found, _read;

    public int Codes => _codes.Count;

    public void Write(string line)
    {
        global::Android.Util.Log.Info("PocketEngine.CameraTrial", line);
        File.AppendAllText(Path.Combine(folder, "trial.log"), $"{DateTime.UtcNow:HH:mm:ss.fff} {line}\n");
    }

    /// <summary>True when this frame reads a code that the frames just before it did not show.</summary>
    public bool Record(DeckCodeRead result, byte[] gray, int side, double milliseconds)
    {
        if (_times.Count == 0) _batch = _clock.Elapsed;
        _times.Add(milliseconds);
        if (_times.Count == 50) Summarize();
        switch (result.Stage)
        {
            case DeckCodeStage.NoMarks: _none++; break;
            case DeckCodeStage.NotDecoded: _found++; break;
            default: _read++; break;
        }
        var now = _clock.Elapsed;
        if (result.Stage != DeckCodeStage.NoMarks && _tried++ == 0) _seen = now;
        if (result.Text is not { } text)
        {
            if (now - _lastRead > TimeSpan.FromSeconds(1.5)) _last = null;
            if (result.Stage == DeckCodeStage.NotDecoded && _misses < MostMissedFrames && now - _lastMissed > TimeSpan.FromSeconds(1))
            {
                _lastMissed = now;
                Save($"missed-{_run}-{_misses++:00}", gray, side);
            }
            return false;
        }
        _lastRead = now;
        int tries = _tried;
        _tried = 0;
        if (text == _last) return false;
        _last = text;
        bool deck = DeckCodePayload.TryParse(text, out _);
        Write(string.Create(CultureInfo.InvariantCulture,
            $"read deck={deck} dotted={result.Dotted} ms={milliseconds:0} frames={tries} since-seen-ms={(now - _seen).TotalMilliseconds:0} text={text}"));
        if (_codes.Add(text)) Save($"read-{_run}-{_codes.Count:00}", gray, side);
        return true;
    }

    /// <summary>Reads the frames saved by earlier runs again, ten times each: how long a read takes, without anyone holding the phone.</summary>
    public void Replay()
    {
        var times = new List<double>();
        int read = 0;
        var files = Directory.GetFiles(folder, "read-*.pgm").Order(StringComparer.Ordinal).ToList();
        foreach (string file in files)
        {
            byte[] bytes = File.ReadAllBytes(file);
            // The header is this class's own: "P5 side side 255" and a line end.
            int body = Array.IndexOf(bytes, (byte)'\n') + 1, side = (int)Math.Sqrt(bytes.Length - body);
            byte[] gray = bytes[body..];
            for (int k = 0; k < 10; k++)
            {
                var watch = Stopwatch.StartNew();
                bool ok = DeckCodeReader.Read(gray, side, side).Stage == DeckCodeStage.Read;
                times.Add(watch.Elapsed.TotalMilliseconds);
                if (ok && k == 0) read++;
            }
        }
        if (times.Count == 0) { Write("replay: no saved frames"); return; }
        times.Sort();
        Write(string.Create(CultureInfo.InvariantCulture, $"replay frames={files.Count} read={read} read-ms median={times[times.Count / 2]:0} p95={times[times.Count * 95 / 100]:0} max={times[^1]:0}"));
    }

    private void Summarize()
    {
        _times.Sort();
        Write(string.Create(CultureInfo.InvariantCulture,
            $"frames={_times.Count} frame-every-ms={(_clock.Elapsed - _batch).TotalMilliseconds / _times.Count:0} read-ms median={_times[_times.Count / 2]:0} p95={_times[_times.Count * 95 / 100]:0} no-code={_none} not-read={_found} read={_read} codes={_codes.Count}"));
        _times.Clear();
        _none = _found = _read = 0;
    }

    private void Save(string name, byte[] gray, int side)
    {
        using var file = File.Create(Path.Combine(folder, name + ".pgm"));
        file.Write(System.Text.Encoding.ASCII.GetBytes($"P5 {side} {side} 255\n"));
        file.Write(gray);
    }
}
