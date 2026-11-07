using System.Text.Json;

namespace PocketEngine.Continuations;

/// <summary>
/// The engine's pending work, as data. Lives on <see cref="Model.GameState"/> next to PendingChoice.
///
///   Awaiting  - the frame that receives the answer to GameState.PendingChoice (null when no choice is outstanding).
///   Frames    - work that runs once nothing is awaiting; the LAST element runs first.
///   Deferred  - frames created during the step that is running right now, in the order they must run. The engine moves them onto Frames when the step
///               ends, so that frames made by one step run in the order they were created and ahead of everything older (a step's continuation
///               always runs before the step that was waiting on it).
///
/// Nothing ever runs while a choice is outstanding: the driver loop stops as soon as GameState.PendingChoice is set, and what is left waits here.
/// </summary>
public sealed class ContinuationStack
{
    public Continuation? Awaiting { get; set; }
    public List<Continuation> Frames { get; set; } = new();
    public List<Continuation> Deferred { get; set; } = new();

    /// <summary>A copy that can be run or edited without touching this one. Frames are plain data and are shared, except the effect frames, whose snapshot holds dictionaries and lists.</summary>
    public ContinuationStack Clone() => new() { Awaiting = CloneFrame(Awaiting), Frames = Frames.Select(CloneFrame).ToList()!, Deferred = Deferred.Select(CloneFrame).ToList()! };

    private static Continuation? CloneFrame(Continuation? frame) => frame is EffectsFrame e ? e with { Context = e.Context.Copy() } : frame;

    public bool IsEmpty => Awaiting == null && Frames.Count == 0 && Deferred.Count == 0;

    /// <summary>Moves the step-local frames onto the stack so the first-created one runs first.</summary>
    public void Commit()
    {
        for (int i = Deferred.Count - 1; i >= 0; i--) Frames.Add(Deferred[i]);
        Deferred.Clear();
    }

    public void Clear()
    {
        Awaiting = null;
        Frames.Clear();
        Deferred.Clear();
    }
}

/// <summary>JSON form of a <see cref="ContinuationStack"/> (frames are polymorphic, discriminated by "frame").</summary>
public static class ContinuationJson
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string Serialize(ContinuationStack stack) => JsonSerializer.Serialize(stack, Options);

    public static ContinuationStack Deserialize(string json) =>
        JsonSerializer.Deserialize<ContinuationStack>(json, Options) ?? throw new InvalidDataException("Empty continuation stack");
}
