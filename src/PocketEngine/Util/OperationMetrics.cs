using System.Diagnostics;

namespace PocketEngine.Util;

public enum MetricUnit { Milliseconds, Bytes }
public readonly record struct OperationMeasurement(string Stage, double Value, MetricUnit Unit);

/// <summary>Optional local diagnostics. Disabled scopes allocate nothing and do not read the clock. Sink failures never affect play.</summary>
public sealed class OperationMetrics
{
    private Action<OperationMeasurement>? _observer;
    private long _observerFailures;
    public Action<OperationMeasurement>? Observer { get => Volatile.Read(ref _observer); set => Volatile.Write(ref _observer, value); }
    public long ObserverFailures => Interlocked.Read(ref _observerFailures);
    public bool Enabled => Observer != null;

    public Scope Measure(string stage) => Observer is { } observer ? new(this, observer, stage) : default;
    public void Record(string stage, double value, MetricUnit unit)
    {
        if (Observer is { } observer) Emit(observer, new(stage, value, unit));
    }
    private void Emit(Action<OperationMeasurement> observer, OperationMeasurement measurement)
    {
        try { observer(measurement); }
        catch (Exception) { Interlocked.Increment(ref _observerFailures); }
    }

    // An in-flight scope finishes on the observer captured at its start, even if instrumentation is subsequently switched off.
    public readonly struct Scope : IDisposable
    {
        private readonly OperationMetrics? _owner;
        private readonly Action<OperationMeasurement>? _observer;
        private readonly string? _stage;
        private readonly long _start;
        internal Scope(OperationMetrics owner, Action<OperationMeasurement> observer, string stage)
        { _owner = owner; _observer = observer; _stage = stage; _start = Stopwatch.GetTimestamp(); }
        public void Dispose()
        {
            if (_owner != null) _owner.Emit(_observer!, new(_stage!, Stopwatch.GetElapsedTime(_start).TotalMilliseconds, MetricUnit.Milliseconds));
        }
    }
}
