using PocketEngine.Actions;
using PocketEngine.App;

namespace PocketEngine.Tests;

public static class SessionLifetimeTests
{
    private sealed class HeldSession : IMatchSession
    {
        public SessionId SessionId { get; } = SessionIdentity.Create();
        internal readonly TaskCompletionSource<SessionResult<SessionProgress>> Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Disposals;
        internal bool FailDisposal;
        public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => Pending.Task;
        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => throw new NotSupportedException();
        public Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => throw new NotSupportedException();
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => throw new NotSupportedException();
        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposals);
            return FailDisposal ? ValueTask.FromException(new IOException("private cleanup detail")) : ValueTask.CompletedTask;
        }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("LIF-8 retirement retains raw work, rejects new input, bounds replacement accumulation and disposes once", () => Retirement().GetAwaiter().GetResult());
        yield return ("LIF-8 close during candidate construction owns and disposes its late result without a UI continuation", () => Preparation().GetAwaiter().GetResult());
        yield return ("LIF-10 detached typed failures and disposal faults are observed even when the reporter throws", () => Failures().GetAwaiter().GetResult());
        yield return ("LIF-10 late candidate construction failures are observed independently of the UI and preserve the original error", () => PreparationFailure().GetAwaiter().GetResult());
    }

    private static async Task Retirement()
    {
        var lifetime = new MatchSessionLifetime();
        var inner = new HeldSession();
        var old = await lifetime.PrepareAsync(() => inner);
        var work = old.AdvanceResultAsync();
        lifetime.Retire(old);
        Check.True(!work.IsCompleted && inner.Disposals == 0);
        Check.Eq(OutcomeKind.Closed, (await old.AdvanceResultAsync()).Outcome.Kind);
        Check.Throws<InvalidDataException>(() => lifetime.PrepareAsync(() => new HeldSession()).GetAwaiter().GetResult());
        inner.Pending.SetResult(new(SessionResults.Progress(new(PocketEngine.Model.GameStatus.InProgress, null)), new(PocketEngine.Model.GameStatus.InProgress, null)));
        await work;
        await lifetime.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check.Eq(1, inner.Disposals);
        var replacement = new HeldSession();
        _ = await lifetime.PrepareAsync(() => replacement);
        lifetime.Stop(); lifetime.Stop();
        await lifetime.DrainAsync();
        Check.Eq(1, replacement.Disposals);
    }

    private static async Task Preparation()
    {
        var lifetime = new MatchSessionLifetime();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new HeldSession();
        var prepare = lifetime.PrepareAsync(() => { entered.SetResult(); release.Wait(); return inner; });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            lifetime.Stop();
            Check.True(!prepare.IsCompleted && inner.Disposals == 0);
            Check.Throws<ObjectDisposedException>(() => lifetime.PrepareAsync(() => new HeldSession()).GetAwaiter().GetResult());
        }
        finally { release.Set(); }
        var late = await prepare;
        await lifetime.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check.Eq(1, inner.Disposals);
        Check.Eq(OutcomeKind.Closed, (await late.CaptureResultAsync()).Outcome.Kind);
    }

    private static async Task PreparationFailure()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reported = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var expected = new IOException("private preparation failure");
        var lifetime = new MatchSessionLifetime(error => { reported.TrySetResult(error); throw new Exception("sink failed"); });
        var preparation = lifetime.PrepareAsync(() => { entered.SetResult(); release.Wait(); throw expected; });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        lifetime.Stop();
        release.Set();
        var diagnostic = await reported.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check.True(diagnostic is AggregateException aggregate && ReferenceEquals(expected, aggregate.InnerException));
        try { await preparation; throw new Exception("Expected the original preparation failure"); }
        catch (IOException error) { Check.True(ReferenceEquals(expected, error)); }
        await lifetime.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task Failures()
    {
        int reports = 0;
        var lifetime = new MatchSessionLifetime(_ => { Interlocked.Increment(ref reports); throw new Exception("sink failed"); });
        var inner = new HeldSession { FailDisposal = true };
        var owner = await lifetime.PrepareAsync(() => inner);
        var work = owner.AdvanceResultAsync();
        lifetime.Stop();
        inner.Pending.SetResult(new(SessionResults.Failure(OutcomeKind.InfrastructureFailure, "test.failure", FailureDomain.Infrastructure,
            StateChange.MayHaveChanged, TokenValidity.Unknown, false, "failure.infrastructure")) { Diagnostic = new Exception("private failure detail") });
        _ = await work;
        await lifetime.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check.Eq(2, reports);
        Check.Eq(1, inner.Disposals);
        Check.Eq(OutcomeKind.Closed, (await ((ISessionDiagnostics)owner).CaptureDiagnosticResultAsync()).Outcome.Kind);
    }
}
