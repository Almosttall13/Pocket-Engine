using System.Collections.Immutable;
using System.Text.Json;

namespace PocketEngine.Client.Core;

/// <summary>What a step of a <see cref="MotionPlan"/> shows. Each has its time and look in motion.json.</summary>
public enum MotionKind
{
    Deal, Place, Reveal, Turn, Draw, Return, Shuffle, Discard, Play, Evolve, Devolve, Tool, Stadium, Trainer,
    Energy, Switch, Promote, Attack, Hit, Heal, Status, Coins, Knockout, Point,
    /// <summary>What no event told: it changes together with the last step.</summary>
    Settle,
}

/// <summary>How a step looks. The scene has one way of drawing each; no card has its own.</summary>
public enum MotionLook { None, Slide, Land, Trade, Lunge, Shake, Stamp, Show, Flip, Shuffle, Fade }

/// <param name="Time">How long the step takes, in milliseconds.</param>
public readonly record struct MotionStyle(int Time, MotionLook Look);

/// <summary>
/// The times and looks of card motion, parsed from Assets/Layout/motion.json, which lies beside table.json. They are data so that they can be tuned without code.
/// </summary>
public sealed class MotionStyles
{
    private readonly ImmutableDictionary<MotionKind, MotionStyle> _styles;
    /// <summary>How much of a step's time the next one starts before its end: 0 is one after the other.</summary>
    public double Overlap { get; }
    /// <summary>The longest a plan may take, in milliseconds. A longer chain plays faster, so that it stays under the display watchdog.</summary>
    public int Longest { get; }
    public MotionStyle this[MotionKind kind] => _styles[kind];

    private MotionStyles(ImmutableDictionary<MotionKind, MotionStyle> styles, double overlap, int longest) { _styles = styles; Overlap = overlap; Longest = longest; }

    /// <summary>
    /// The same motion at another speed: every time, and the longest a plan may take, is <paramref name="pace"/> times what the data says (0.7 is faster, 1.5 slower).
    /// Above 1 the longest plan can pass the display watchdog, which whoever offers that speed has to allow for.
    /// </summary>
    public MotionStyles AtPace(double pace)
    {
        if (!(pace > 0 && double.IsFinite(pace))) throw new ArgumentOutOfRangeException(nameof(pace));
        return new(_styles.ToImmutableDictionary(s => s.Key, s => s.Value with { Time = (int)Math.Round(s.Value.Time * pace) }), Overlap, (int)Math.Round(Longest * pace));
    }

    public static MotionStyles Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        if (root.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("Unsupported motion data version.");
        double overlap = root.GetProperty("overlap").GetDouble();
        int longest = root.GetProperty("longest").GetInt32();
        if (!(overlap >= 0 && overlap < 1)) throw new InvalidDataException("Motion overlap must be from 0 to less than 1.");
        if (longest <= 0) throw new InvalidDataException("The longest motion must be positive.");
        var styles = ImmutableDictionary.CreateBuilder<MotionKind, MotionStyle>();
        foreach (var step in root.GetProperty("steps").EnumerateObject())
        {
            var kind = Named<MotionKind>(step.Name);
            int time = step.Value.GetProperty("time").GetInt32();
            if (time < 0 || time > longest) throw new InvalidDataException("The time of motion step '" + step.Name + "' is out of range.");
            if (!styles.TryAdd(kind, new(time, Named<MotionLook>(step.Value.GetProperty("look").GetString())))) throw new InvalidDataException("Motion step '" + step.Name + "' is given twice.");
        }
        foreach (var kind in Enum.GetValues<MotionKind>())
            if (!styles.ContainsKey(kind)) throw new InvalidDataException("Motion data has no step '" + Name(kind) + "'.");
        return new(styles.ToImmutable(), overlap, longest);
    }

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
    private static T Named<T>(string? name) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>()) if (Name(value) == name) return value;
        throw new InvalidDataException("Motion data names an unknown " + typeof(T).Name + " '" + name + "'.");
    }
}
