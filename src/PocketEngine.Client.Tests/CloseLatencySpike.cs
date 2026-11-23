using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Client;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Client.Tests;

internal static class CloseLatencySpike
{
    private static string Output = Path.GetFullPath("TestResults/close-latency-spike");
    private sealed record ChildResult(string Mode, long CloseRequestTick, double WindowCloseMs, bool CleanupAtWindowClose,
        bool CleanupAtExit, bool? RetiredSessionCollected, long PrivateAtRequest, long PrivateAtWindowClose,
        long PrivateAfterCleanup, double CpuAfterWindowMs, double? CleanupAfterRequestMs, double ReplacementBoundaryMs,
        double IdleCpuMs, double CollectionProbeMs, double[] PreparationMs, double[] IterationMs, string[] ObservedErrors, string[] EscapedErrors,
        string Runtime, string OS, string CPU, int Dpi, int LogicalProcessors, long Affinity);

    internal static int RunParent(bool production = false)
    {
        if (production) Output = Path.GetFullPath("TestResults/phase2a-journal-lifecycle/close");
        Directory.CreateDirectory(Output);
        CheckOwnership().GetAwaiter().GetResult();
        MatchWindowChecks.Run(CardDatabase.FromDirectory(Path.Combine("data", "cards")), closeSpikeChecksOnly: true);
        var results = new List<object>();
        foreach (string mode in new[] { "wait", "detach-drain", "detach-exit" })
            for (int sample = 0; sample < 3; sample++)
            {
                string path = Path.Combine(Output, $"{mode}-{sample}.json");
                var start = new ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                if (Path.GetFileNameWithoutExtension(Environment.ProcessPath!).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(typeof(CloseLatencySpike).Assembly.Location);
                foreach (string argument in new[] { "--close-spike-child", mode, path }) start.ArgumentList.Add(argument);
                start.Environment["DOTNET_PROCESSOR_COUNT"] = "2";
                using var child = Process.Start(start)!;
                var stdout = child.StandardOutput.ReadToEndAsync();
                var stderr = child.StandardError.ReadToEndAsync();
                try { child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult(); }
                catch { child.Kill(entireProcessTree: true); throw; }
                long exitTick = Stopwatch.GetTimestamp();
                File.WriteAllText(Path.ChangeExtension(path, ".log"), stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
                Require(child.ExitCode == 0, $"child {mode} failed; see {path}");
                var data = JsonSerializer.Deserialize<ChildResult>(File.ReadAllText(path))!;
                double exitMs = Stopwatch.GetElapsedTime(data.CloseRequestTick, exitTick).TotalMilliseconds;
                Require(data.EscapedErrors.Length == 0 && data.ObservedErrors.Length == 0, "no escaped or unexpected worker errors in measured games");
                Require(data.IterationMs.Length > 0, "close happened during an actual searched MCTS decision");
                if (production && mode != "wait")
                {
                    bool reference = data.CPU.Contains("i5-6600K", StringComparison.Ordinal) && data.OS.Contains("19045", StringComparison.Ordinal)
                        && data.Runtime == ".NET 8.0.30" && data.Dpi == 96 && data.LogicalProcessors == 2 && data.Affinity == 3;
                    if (reference) Require(data.WindowCloseMs <= 250, "reference-host interim window close must complete within 250 ms");
                    else Console.WriteLine("# Close timing is report-only: this is not the named reference configuration.");
                }
                if (mode != "detach-exit") Require(data.CleanupAtExit && data.RetiredSessionCollected == true, "joined cleanup releases the retired session");
                results.Add(new { Sample = sample, ProcessExitAfterRequestMs = exitMs, Data = data });
                Console.WriteLine($"# {mode} {sample}: window {data.WindowCloseMs:F3} ms; process {exitMs:F3} ms; cleanup {data.CleanupAfterRequestMs:F3} ms; collected {data.RetiredSessionCollected}");
            }
        File.WriteAllText(Path.Combine(Output, "measurements.json"), JsonSerializer.Serialize(new
        {
            SchemaVersion = 1, Production = production, ReferenceWindowCloseBoundMs = production ? 250 : (int?)null, CapturedUtc = DateTimeOffset.UtcNow,
            Workload = "pocket-v2, honey-gather / mega-greninja-ex, seed 4085175208534514763, default MCTS 200/8/40/1, first searched decision; 2 CPUs",
            Results = results,
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    internal static int RunChild(string mode, string path)
    {
        using var process = Process.GetCurrentProcess();
        process.ProcessorAffinity = (IntPtr)3;
        var cards = CardDatabase.FromDirectory(Path.Combine("data", "cards"));
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }.Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        var observed = new ConcurrentQueue<string>();
        var escaped = new ConcurrentQueue<string>();
        var preparations = new ConcurrentQueue<double>();
        var iterations = new ConcurrentQueue<double>();
        int armed = 0;
        var metrics = new OperationMetrics { Observer = measurement =>
        {
            if (measurement.Stage == "agent.mcts_prepare") preparations.Enqueue(measurement.Value);
            if (measurement.Stage == "agent.mcts_iteration") { iterations.Enqueue(measurement.Value); Interlocked.Exchange(ref armed, 1); }
        }};
        Application.ThreadException += (_, e) => escaped.Enqueue(e.Exception.ToString());
        TaskScheduler.UnobservedTaskException += (_, e) => { escaped.Enqueue(e.Exception.ToString()); e.SetObserved(); };
        var controller = new MatchController(cards, rules, () => 4085175208534514763)
            { Metrics = metrics, WaitForCloseForTest = mode == "wait" };
        DetachedMatchSession? retired = null;
        WeakReference<IMatchSession>? weak = null;
        controller.SessionTransformForSpike = session =>
        {
            weak = new(session);
            return mode == "wait" ? session : retired = new DetachedMatchSession(session, e => observed.Enqueue(e.ToString()));
        };
        using var form = new MatchForm(cards, rules, decks, controller: controller, reportError: (e, _) => escaped.Enqueue(e.ToString()))
            { ShowInTaskbar = false };
        using var timer = new System.Windows.Forms.Timer { Interval = 5 };
        long requestTick = 0, privateRequest = 0, privateWindow = 0;
        TimeSpan cpuWindow = default;
        double windowMs = 0;
        bool cleanupAtWindow = false;
        timer.Tick += (_, _) =>
        {
            if (Volatile.Read(ref armed) == 0 || requestTick != 0) return;
            process.Refresh(); privateRequest = process.PrivateMemorySize64;
            requestTick = Stopwatch.GetTimestamp();
            form.Close();
            form.Close(); // repeated close must share retirement/cleanup
        };
        form.FormClosed += (_, _) =>
        {
            timer.Stop(); windowMs = Stopwatch.GetElapsedTime(requestTick).TotalMilliseconds;
            cleanupAtWindow = mode == "wait" || retired?.Cleanup?.IsCompleted == true;
            process.Refresh(); privateWindow = process.PrivateMemorySize64; cpuWindow = process.TotalProcessorTime;
        };
        form.Shown += async (_, _) =>
        {
            try
            {
                timer.Start();
                await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Mcts));
                var script = new HeuristicAgent("Player 1", cards, GameDriver.AgentRng(4085175208534514763));
                for (int step = 0; step < 100 && !controller.Closing; step++)
                {
                    var decision = controller.Update?.Decision ?? throw new InvalidOperationException("Expected human boundary");
                    var request = decision.Request;
                    PlayerAction action = request.Kind switch
                    {
                        DecisionKind.Setup => script.DecideSetup(request.View),
                        DecisionKind.PendingChoice => script.DecidePendingChoice(request.View, request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                        _ => script.DecideAction(request.View, request.Legal) ?? new EndTurnAction("Player 1"),
                    };
                    await controller.RunAsync(() => controller.SubmitAsync(decision, action));
                }
                if (!controller.Closing) throw new InvalidOperationException("No searched decision found");
            }
            catch (Exception error) { escaped.Enqueue(error.ToString()); form.Close(); }
        };
        Application.Run(form);
        Require(requestTick != 0, "timer requested close during search");
        double replacementMs = 0, idleCpu = 0, collectionProbeMs = 0;
        double? cleanupMs = mode == "detach-exit" ? null : windowMs;
        bool? collected = null;
        if (mode != "detach-exit")
        {
            if (mode == "detach-drain")
            {
                // The process stays alive, as on replacement: an independent session must remain usable while the old one drains.
                var replacementClock = Stopwatch.StartNew();
                var replacement = LocalGameSession.Start(rules, cards, "replacement", 1122,
                    Seat(decks[0], "A", cards), Seat(decks[1], "B", cards));
                var boundary = replacement.AdvanceAsync().GetAwaiter().GetResult();
                Require(boundary.WaitingPlayerId == "A", "replacement can reach its own human decision");
                replacement.DisposeAsync().AsTask().GetAwaiter().GetResult();
                replacementMs = replacementClock.Elapsed.TotalMilliseconds;
                var cleaned = retired!.Cleanup!.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
                cleanupMs = Stopwatch.GetElapsedTime(requestTick, cleaned.CompletedTick).TotalMilliseconds;
            }
            // Completion can wake this thread before the worker has unwound its last stack frame.
            // Probe eventual collection without retaining a target in a JIT-visible local.
            var collectionProbe = Stopwatch.StartNew();
            do
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                collected = !IsAlive(weak!);
                if (collected == true) break;
                Thread.Sleep(50);
            } while (collectionProbe.Elapsed < TimeSpan.FromSeconds(3));
            collectionProbeMs = collectionProbe.Elapsed.TotalMilliseconds;
            process.Refresh(); var cpu = process.TotalProcessorTime;
            int completedIterations = iterations.Count;
            Thread.Sleep(200); process.Refresh(); idleCpu = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            Require(iterations.Count == completedIterations, "no retired search iterations continue after joined cleanup");
        }
        process.Refresh();
        var result = new ChildResult(mode, requestTick, windowMs, cleanupAtWindow,
            mode == "wait" || retired?.Cleanup?.IsCompletedSuccessfully == true, collected,
            privateRequest, privateWindow, process.PrivateMemorySize64, (process.TotalProcessorTime - cpuWindow).TotalMilliseconds,
            cleanupMs, replacementMs, idleCpu, collectionProbeMs, preparations.ToArray(), iterations.ToArray(), observed.ToArray(), escaped.ToArray(),
            System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, Environment.OSVersion.ToString(),
            Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "unknown")?.ToString() ?? "unknown",
            form.DeviceDpi, Environment.ProcessorCount, process.ProcessorAffinity.ToInt64());
        File.WriteAllText(path, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return escaped.IsEmpty && observed.IsEmpty ? 0 : 1;
    }

    private static LocalSeat Seat(DeckList deck, string id, CardDatabase cards) => new(new(id, deck.EnergyTypes, deck.Resolve(cards)), SeatController.Human);
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<IMatchSession> reference) => reference.TryGetTarget(out _);

    private static async Task CheckOwnership()
    {
        var fake = new DelayedSession();
        int reports = 0;
        var wrapper = new DetachedMatchSession(fake, _ => { Interlocked.Increment(ref reports); throw new InvalidOperationException("sink failure"); });
        var operation = wrapper.AdvanceAsync();
        var retired = wrapper.Retire();
        Require(ReferenceEquals(retired, wrapper.Retire()), "repeated retirement returns the same cleanup operation");
        Require(fake.Disposals == 0 && !wrapper.Cleanup!.IsCompleted, "active session resources remain owned");
        try { _ = wrapper.AdvanceAsync(); throw new InvalidOperationException("retired session accepted input"); }
        catch (ObjectDisposedException) { }
        fake.Pending.SetException(new InvalidOperationException("late operation failure"));
        try { await operation; } catch (InvalidOperationException) { }
        var cleanup = await wrapper.Cleanup!;
        await wrapper.DisposeAsync();
        Require(fake.Disposals == 1 && cleanup.OperationFailures == 1 && cleanup.DisposalFailures == 1 && reports == 2,
            "late faults and disposal faults are observed, a throwing reporter cannot escape, disposal occurs once");
        Console.WriteLine("ok - detached ownership, repeated retirement, post-close rejection, operation/disposal/reporting faults");
    }

    private sealed class DelayedSession : IMatchSession
    {
        public SessionId SessionId { get; } = SessionIdentity.Create();
        internal TaskCompletionSource<SessionProgress> Pending { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Disposals;
        public Task<SessionProgress> AdvanceAsync() => Pending.Task;
        public Task<SeatUpdate> ReadSeatAsync(string playerId, int eventSequence = 0) => throw new NotSupportedException();
        public Task<DecisionRefusal?> SubmitDecisionAsync(DecisionToken token, PlayerAction action) => throw new NotSupportedException();
        public Task<LocalMatchFile> CaptureAsync() => throw new NotSupportedException();
        public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => SessionResults.CaptureLegacyAsync(AdvanceAsync, SessionResults.Progress);
        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => SessionResults.CaptureLegacyAsync(() => ReadSeatAsync(viewer, cursor), _ => SessionResults.Success());
        public Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => SessionResults.CaptureLegacyAsync(() => SubmitDecisionAsync(token, action), SessionResults.Refusal);
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => SessionResults.CaptureLegacyAsync(CaptureAsync, _ => SessionResults.Success());
        public ValueTask DisposeAsync() { Disposals++; return ValueTask.FromException(new InvalidOperationException("disposal failure")); }
    }

    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
