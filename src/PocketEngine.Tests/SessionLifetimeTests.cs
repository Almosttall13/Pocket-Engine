using PocketEngine.Actions;
using PocketEngine.App;

namespace PocketEngine.Tests;

public static class SessionLifetimeTests
{
    private sealed class HeldSession : IMatchSession, ILegacyActionSubmission
    {
        public SessionId SessionId { get; } = SessionIdentity.Create();
        internal readonly TaskCompletionSource<SessionResult<SessionProgress>> Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Disposals;
        internal bool FailDisposal;
        internal TaskCompletionSource? DisposalGate;
        public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => Pending.Task;
        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => throw new NotSupportedException();
        public Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => throw new NotSupportedException();
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => throw new NotSupportedException();
        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref Disposals);
            return FailDisposal ? ValueTask.FromException(new IOException("private cleanup detail"))
                : DisposalGate != null ? new ValueTask(DisposalGate.Task) : ValueTask.CompletedTask;
        }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("bounded shutdown joins disposal and retains timed-out work until its actual completion", () => BoundedJoin().GetAwaiter().GetResult());
        yield return ("bounded shutdown includes late construction and asynchronous disposal", () => BoundedPreparation().GetAwaiter().GetResult());
        yield return ("shutdown counts raw-operation and disposal faults once while retaining both diagnostics", () => RawFailures().GetAwaiter().GetResult());
        yield return ("APP-10 APP-11 LIF-8 retirement retains raw work, rejects new input, bounds replacement accumulation and disposes once", () => Retirement().GetAwaiter().GetResult());
        yield return ("LIF-8 close during candidate construction owns and disposes its late result without a UI continuation", () => Preparation().GetAwaiter().GetResult());
        yield return ("LIF-10 detached typed failures and disposal faults are observed even when the reporter throws", () => Failures().GetAwaiter().GetResult());
        yield return ("LIF-10 late candidate construction failures are observed independently of the UI and preserve the original error", () => PreparationFailure().GetAwaiter().GetResult());
    }

    private static async Task BoundedJoin()
    {
        var lifetime = new MatchSessionLifetime();
        var inner = new HeldSession();
        var owner = await lifetime.PrepareAsync(() => inner);
        var work = owner.AdvanceResultAsync();
        Check.Eq(SessionJoinResult.TimedOut, await lifetime.StopAndJoinAsync(TimeSpan.FromMilliseconds(20)));
        Check.Eq(0, inner.Disposals);
        Check.True(!work.IsCompleted);
        Check.Eq(OutcomeKind.Closed, (await owner.AdvanceResultAsync()).Outcome.Kind);
        inner.Pending.SetResult(new(SessionResults.Progress(new(PocketEngine.Model.GameStatus.InProgress, null)), new(PocketEngine.Model.GameStatus.InProgress, null)));
        await work;
        Check.Eq(SessionJoinResult.Joined, await lifetime.StopAndJoinAsync(TimeSpan.FromSeconds(5)));
        Check.Eq(1, inner.Disposals);
        var empty = new MatchSessionLifetime();
        Check.Eq(SessionJoinResult.Joined, await empty.StopAndJoinAsync(TimeSpan.FromSeconds(5)));
    }

    private static async Task RawFailures()
    {
        int reports = 0;
        var lifetime = new MatchSessionLifetime(_ => Interlocked.Increment(ref reports));
        var inner = new HeldSession { FailDisposal = true };
        var owner = await lifetime.PrepareAsync(() => inner);
        var work = owner.AdvanceResultAsync();
        lifetime.Stop();
        inner.Pending.SetException(new IOException("raw operation fault"));
        try { await work; throw new Exception("Expected raw failure"); }
        catch (IOException) { }
        await lifetime.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Check.Eq(2, lifetime.Failures);
        Check.Eq(2, reports);
        Check.Eq(1, inner.Disposals);
        Check.Eq(SessionJoinResult.Joined, await lifetime.StopAndJoinAsync(TimeSpan.FromSeconds(5)));
        Check.Eq(2, lifetime.Failures);
    }

    private static async Task BoundedPreparation()
    {
        var lifetime = new MatchSessionLifetime();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new HeldSession { DisposalGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var preparation = lifetime.PrepareAsync(() => { entered.SetResult(); release.Wait(); return inner; });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Check.Eq(SessionJoinResult.TimedOut, await lifetime.StopAndJoinAsync(TimeSpan.FromMilliseconds(20)));
            Check.Eq(0, inner.Disposals);
        }
        finally { release.Set(); }
        await preparation;
        try { Check.Eq(SessionJoinResult.TimedOut, await lifetime.StopAndJoinAsync(TimeSpan.FromMilliseconds(20))); }
        finally { inner.DisposalGate.SetResult(); }
        Check.Eq(SessionJoinResult.Joined, await lifetime.StopAndJoinAsync(TimeSpan.FromSeconds(5)));
        Check.Eq(1, inner.Disposals);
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
