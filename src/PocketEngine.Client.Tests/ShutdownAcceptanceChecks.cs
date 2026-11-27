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

internal static class ShutdownAcceptanceChecks
{
    private static readonly string[] Cases = ["cold", "preparing", "prepare-fault", "match-fault", "service-fault",
        "settings-fault", "reporter-fault", "service-timeout", "match-timeout", "mcts"];
    private sealed record Report(string Case, long RequestTick, double WindowMs, string Result, int Failures,
        bool CleanupAtWindow, bool CleanupAtExit, string[] Stages, string[] Reports, string[] Escaped,
        int SessionDisposals, int ServiceDisposals, int SettingsSaves, ArtworkMemorySnapshot Artwork,
        string CPU, string Runtime, string OS, int Dpi, int Processors, long Affinity, ShutdownStage[] Timeline);

    internal static int Run(bool nativeCpu)
    {
        var output = Path.GetFullPath(Environment.GetEnvironmentVariable("POCKET_SHUTDOWN_OUTPUT")
            ?? Path.Combine("TestResults/phase2b/shutdown", DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss")));
        Directory.CreateDirectory(output);
        CheckArtworkJoin();
        CheckPostLoopCleanup();
        var results = new List<object>();
        int timingMisses = 0;
        foreach (var scenario in Cases)
            for (int sample = 0; sample < 2; sample++)
            {
                string path = Path.Combine(output, $"{scenario}-{sample}.json");
                var start = new ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                if (Path.GetFileNameWithoutExtension(Environment.ProcessPath!).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                    start.ArgumentList.Add(typeof(ShutdownAcceptanceChecks).Assembly.Location);
                foreach (var arg in new[] { "--shutdown-child", scenario, path }) start.ArgumentList.Add(arg);
                if (nativeCpu) start.Environment.Remove("DOTNET_PROCESSOR_COUNT");
                else start.Environment["DOTNET_PROCESSOR_COUNT"] = "2";
                start.Environment["POCKET_CLOSE_TWO_CPU"] = nativeCpu ? "0" : "1";
                using var child = Process.Start(start)!;
                var stdout = child.StandardOutput.ReadToEndAsync();
                var stderr = child.StandardError.ReadToEndAsync();
                try { child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult(); }
                catch { child.Kill(entireProcessTree: true); throw; }
                long exited = Stopwatch.GetTimestamp();
                File.WriteAllText(Path.ChangeExtension(path, ".log"), stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
                Require(child.ExitCode == 0, $"shutdown child {scenario} failed; see {path}");
                var data = JsonSerializer.Deserialize<Report>(File.ReadAllText(path))!;
                double processMs = Stopwatch.GetElapsedTime(data.RequestTick, exited).TotalMilliseconds;
                bool reference = data.CPU.Contains("i5-6600K", StringComparison.Ordinal) && data.OS.Contains("19045", StringComparison.Ordinal)
                    && data.Runtime == ".NET 8.0.30" && data.Dpi == 96 && data.Processors == 2 && data.Affinity == 3;
                // A new matrix: reference-only provisional gates; other machines require evidence review.
                bool timeout = scenario.EndsWith("timeout", StringComparison.Ordinal);
                bool timingPassed = !reference || data.WindowMs <= (timeout ? 750 : 250) && processMs <= (timeout ? 1500 : 1000);
                if (!timingPassed) timingMisses++;
                Require(data.CleanupAtExit && data.Escaped.Length == 0 && data.Artwork.TotalBytes == 0
                    && data.Artwork.ActiveRequests == 0 && data.Artwork.QueuedRequests == 0 && data.Artwork.ActiveDecodes == 0,
                    "all owned resources released without escaped errors");
                results.Add(new { Sample = sample, ProcessExitMs = processMs, NamedReference = reference, TimingPassed = timingPassed, Data = data });
                Console.WriteLine($"# {scenario} {sample}: window {data.WindowMs:F3} ms; process {processMs:F3} ms; {data.Result}; failures {data.Failures}; timing {(timingPassed ? "pass/report" : "MISS")}");
            }
        File.WriteAllText(Path.Combine(output, "measurements.json"), JsonSerializer.Serialize(new
        {
            SchemaVersion = 1, CapturedUtc = DateTimeOffset.UtcNow, NativeCpu = nativeCpu, TimingMisses = timingMisses,
            StopwatchFrequency = Stopwatch.Frequency,
            Startup = "Fresh processes; OS file caches uncontrolled. No GC or idle probes after close.",
            HealthyWindowBoundMs = 250, HealthyProcessBoundMs = 1000, FallbackWindowBoundMs = 750, FallbackProcessBoundMs = 1500,
            ProvisionalReference = "i5-6600K / Win10 19045 / .NET 8.0.30 / 2 CPUs / affinity 3 / 96 DPI; other configurations report-only",
            Results = results,
        }, new JsonSerializerOptions { WriteIndented = true }));
        return timingMisses == 0 ? 0 : 1;
    }

    internal static int Child(string scenario, string path)
    {
        Require(Cases.Contains(scenario), "known shutdown scenario");
        using var process = Process.GetCurrentProcess();
        if (Environment.GetEnvironmentVariable("POCKET_CLOSE_TWO_CPU") != "0") process.ProcessorAffinity = (IntPtr)3;
        var cards = CardDatabase.FromDirectory(Path.Combine("data", "cards"));
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }.Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        var escaped = new ConcurrentQueue<string>();
        var reports = new ConcurrentQueue<string>();
        using var factoryRelease = new ManualResetEventSlim();
        var operationRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int armed = 0;
        bool ready = scenario == "cold";
        ProbeSession? session = null;
        LocalGameSession? source = null;
        var metrics = new OperationMetrics { Observer = metric => { if (metric.Stage == "agent.mcts_iteration") Interlocked.Exchange(ref armed, 1); } };
        var controller = new MatchController(cards, rules, () => 4085175208534514763) { Metrics = metrics };
        controller.SessionTransformForSpike = inner =>
        {
            source = inner as LocalGameSession;
            if (scenario == "mcts") return inner; // Exercise production cancellation, without a test decorator.
            if (scenario is "preparing" or "prepare-fault")
            {
                Interlocked.Exchange(ref armed, 1);
                factoryRelease.Wait();
                if (scenario == "prepare-fault") throw new IOException("expected.preparation");
            }
            return session = new ProbeSession(inner, scenario, operationRelease, () => Interlocked.Exchange(ref armed, 1));
        };
        var artwork = new LocalCardArtwork(Path.Combine("data", "images"));
        var errors = new ClientErrorReporter(_ => escaped.Enqueue("unexpected shutdown notification"));
        int services = 0, saves = 0;
        var lifetime = new ClientProcessLifetime(controller, [("artwork", async () =>
        {
            Require(session == null || session.Disposals == 1, "session disposal precedes process services");
            Require(source == null || source.State == SessionState.Disposed, "production session is disposed before process services");
            if (scenario == "service-timeout") await Task.Delay(450).ConfigureAwait(false);
            await artwork.DisposeAsync().ConfigureAwait(false);
            Interlocked.Increment(ref services);
            if (scenario is "service-fault" or "reporter-fault") throw new IOException("expected.service");
        })], (error, operation) =>
        {
            errors.ReportShutdown(error, operation);
            reports.Enqueue(error.GetType().Name);
            if (scenario == "reporter-fault") throw new IOException("expected.reporter");
        }, saveSettings: () =>
        {
            Require(services == 1 && artwork.MemoryUsage.ActiveRequests == 0, "settings checkpoint follows service release");
            Interlocked.Increment(ref saves);
            if (scenario == "settings-fault") throw new IOException("expected.settings");
        }, disposeDiagnostics: errors.Dispose);
        using var form = new MatchForm(new ContentCatalog(cards, rules, decks), controller: controller, artwork: artwork,
            closeMatch: lifetime.CloseAsync, reportError: (error, _) => escaped.Enqueue(error.ToString())) { ShowInTaskbar = false };
        using var timer = new System.Windows.Forms.Timer { Interval = 5 };
        long request = 0;
        double window = 0;
        bool cleanupAtWindow = false;
        timer.Tick += (_, _) =>
        {
            if (request != 0) return;
            bool search = scenario == "mcts" && Volatile.Read(ref armed) == 1 && controller.IsAiThinking;
            bool held = scenario is "preparing" or "prepare-fault" or "match-timeout" && Volatile.Read(ref armed) == 1;
            if (!ready && !search && !held) return;
            request = Stopwatch.GetTimestamp();
            if (scenario is "preparing" or "prepare-fault" or "match-timeout")
                _ = Task.Run(async () => { await Task.Delay(scenario == "match-timeout" ? 450 : 20); factoryRelease.Set(); operationRelease.TrySetResult(); });
            form.Close(); form.Close();
        };
        form.FormClosed += (_, _) =>
        {
            timer.Stop(); window = Stopwatch.GetElapsedTime(request).TotalMilliseconds;
            cleanupAtWindow = lifetime.Cleanup?.IsCompletedSuccessfully == true;
            lifetime.Mark("window.closed");
        };
        Task? command = null;
        form.Shown += (_, _) => { timer.Start(); command = DriveAsync(); };
        async Task DriveAsync()
        {
            try
            {
                if (scenario == "cold") return;
                await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], scenario == "mcts" ? SeatController.Mcts : SeatController.Human));
                if (scenario != "mcts") { ready = true; return; }
                var agent = new HeuristicAgent("Player 1", cards, GameDriver.AgentRng(4085175208534514763));
                for (int i = 0; i < 100 && !controller.Closing; i++)
                {
                    var decision = controller.Update!.Decision!;
                    var r = decision.Request;
                    PlayerAction action = r.Kind switch
                    {
                        DecisionKind.Setup => agent.DecideSetup(r.View),
                        DecisionKind.PendingChoice => agent.DecidePendingChoice(r.View, r.Legal.OfType<SubmitChoiceAction>().ToArray()),
                        _ => agent.DecideAction(r.View, r.Legal) ?? new EndTurnAction("Player 1"),
                    };
                    await controller.RunAsync(() => controller.SubmitAsync(decision, action));
                }
                Require(controller.Closing, "searched decision reached");
            }
            catch (Exception error) { escaped.Enqueue(error.ToString()); form.Close(); }
        }
        Application.Run(form);
        Require(request != 0, "measured close request");
        // Fault fallbacks explicitly retain unfinished work; controlled releases prove eventual cleanup.
        lifetime.Cleanup!.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        if (command != null) _ = command.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        // Obsolete UI continuations are not resource joins and need not run after the message loop exits.
        Require(escaped.IsEmpty && services == 1 && saves == 1,
            $"all teardown stages complete once: services={services}, settings={saves}, escaped={string.Join(";", escaped)}");
        bool timeout = scenario.EndsWith("timeout", StringComparison.Ordinal);
        bool fault = scenario.EndsWith("fault", StringComparison.Ordinal);
        Require(lifetime.Result == (timeout ? ProcessCloseResult.Deferred : fault ? ProcessCloseResult.Faulted : ProcessCloseResult.Complete), "truthful shutdown classification");
        Require(lifetime.Failures == (timeout || fault ? 1 : 0), "exact expected shutdown failure count");
        Require(errors.Entries.Length == (timeout || fault ? 1 : 0), "shutdown failures retain correlated diagnostics without modal UI");
        Require(timeout || cleanupAtWindow, "normal/fault-completed cleanup precedes window close");
        var data = new Report(scenario, request, window, lifetime.Result.ToString()!, lifetime.Failures, cleanupAtWindow,
            lifetime.Cleanup.IsCompletedSuccessfully, lifetime.Stages.ToArray(), reports.ToArray(), escaped.ToArray(), session?.Disposals ?? (source?.State == SessionState.Disposed ? 1 : 0),
            services, saves, artwork.MemoryUsage,
            Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "unknown")?.ToString() ?? "unknown",
            System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, Environment.OSVersion.ToString(), form.DeviceDpi,
            Environment.ProcessorCount, process.ProcessorAffinity.ToInt64(), lifetime.Timeline.ToArray());
        File.WriteAllText(path, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    internal static void CheckArtworkJoin()
    {
        var provider = new LocalCardArtwork(Path.Combine("data", "images"));
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        provider.DecodeReservedForTest = () => { entered.Set(); release.Wait(); };
        var load = provider.LoadAsync("missing", new Size(32, 32), CancellationToken.None);
        Require(entered.Wait(TimeSpan.FromSeconds(5)), "actual artwork decode entered");
        var close = provider.DisposeAsync().AsTask();
        try { Require(!close.IsCompleted, "provider owns an active decode until it actually finishes"); }
        finally { release.Set(); }
        load.GetAwaiter().GetResult()?.Dispose();
        close.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        Require(provider.MemoryUsage.TotalBytes == 0 && provider.MemoryUsage.ActiveRequests == 0, "artwork drains without a UI continuation");
    }

    private static void CheckPostLoopCleanup()
    {
        var previous = SynchronizationContext.Current;
        using var context = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var cards = CardDatabase.FromDirectory(Path.Combine("data", "cards"));
            var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
            var controller = new MatchController(cards, rules, () => 1);
            int disposed = 0, settings = 0;
            var lifetime = new ClientProcessLifetime(controller, [("startup-service", () =>
            {
                disposed++;
                return ValueTask.FromException(new IOException("expected startup cleanup fault"));
            })], (_, _) => throw new IOException("expected reporter fault"), saveSettings: () => settings++);
            lifetime.CompleteAfterMessageLoop();
            Require(lifetime.Result == ProcessCloseResult.Faulted && disposed == 1 && settings == 1 && lifetime.Failures == 1,
                "startup/host-loop cleanup pumps safely and completes remaining stages after a fault");
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private sealed class ProbeSession(IMatchSession inner, string scenario, TaskCompletionSource release, Action entered) : IMatchSession, ILegacyActionSubmission
    {
        internal int Disposals;
        public SessionId SessionId => inner.SessionId;
        public bool IsAiThinking => inner.IsAiThinking;
        public async Task<SessionResult<SessionProgress>> AdvanceResultAsync()
        {
            var result = await inner.AdvanceResultAsync().ConfigureAwait(false);
            if (scenario == "match-timeout") { entered(); await release.Task.ConfigureAwait(false); }
            return result;
        }
        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => inner.ReadResultAsync(viewer, cursor);
        public Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => inner.SubmitResultAsync(token, action);
        public Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) => inner.ValidateResponseResultAsync(token, draft);
        public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) => inner.SubmitResponseResultAsync(token, response);
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => inner.CaptureResultAsync();
        public async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            Interlocked.Increment(ref Disposals);
            if (scenario == "match-fault") throw new IOException("expected.match");
        }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
