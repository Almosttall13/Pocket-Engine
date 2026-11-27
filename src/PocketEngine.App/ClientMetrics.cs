using PocketEngine.Util;

namespace PocketEngine.App;

public enum ClientMetricUnit { Milliseconds, Bytes }

/// <summary>Client instrumentation port over the same optional process metrics sink.</summary>
public sealed class ClientMetrics
{
    private readonly OperationMetrics _metrics;
    private ClientMetrics(OperationMetrics metrics) => _metrics = metrics;
    public bool Enabled => _metrics.Enabled;
    public long ObserverFailures => _metrics.ObserverFailures;
    public Scope Measure(string stage) => new(_metrics.Measure(stage));
    public void Record(string stage, double value, ClientMetricUnit unit) => _metrics.Record(stage, value, unit switch
    {
        ClientMetricUnit.Milliseconds => MetricUnit.Milliseconds,
        ClientMetricUnit.Bytes => MetricUnit.Bytes,
        _ => throw new ArgumentOutOfRangeException(nameof(unit)),
    });
    public static implicit operator ClientMetrics(OperationMetrics metrics) => new(metrics);
    public readonly struct Scope : IDisposable
    {
        private readonly OperationMetrics.Scope _scope;
        internal Scope(OperationMetrics.Scope scope) => _scope = scope;
        public void Dispose() => _scope.Dispose();
    }
}
