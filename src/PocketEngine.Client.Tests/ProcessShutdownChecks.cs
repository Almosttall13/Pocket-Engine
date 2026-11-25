using PocketEngine.App;
using PocketEngine.Client;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckProcessShutdown(CardDatabase cards)
    {
        ShutdownAcceptanceChecks.CheckArtworkJoin();
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var controller = new MatchController(cards, rules, () => WorkflowSeed);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int services = 0, settings = 0, diagnostics = 0;
        var lifetime = new ClientProcessLifetime(controller, [("faulting-service", async () =>
        {
            Require(controller.ShutdownStatus?.Joined == true, "match join precedes service disposal");
            entered.TrySetResult();
            await release.Task;
            services++;
            throw new IOException("expected service failure");
        })], (_, _) => throw new IOException("expected reporter failure"),
            saveSettings: () => { Require(services == 1, "settings follows services"); settings++; },
            disposeDiagnostics: () => { Require(settings == 1, "diagnostics follows settings checkpoint"); diagnostics++; });
        var first = lifetime.CloseAsync();
        var second = lifetime.CloseAsync();
        try
        {
            WaitForTask(entered.Task, "process service disposal entered");
            Require(ReferenceEquals(first, second) && !first.IsCompleted, "process close shares its active asynchronous join");
        }
        finally { release.TrySetResult(); }
        WaitForTask(first, "process shutdown after a failing service/reporter");
        Require(lifetime.Result == ProcessCloseResult.Faulted && lifetime.Failures == 1
            && services == 1 && settings == 1 && diagnostics == 1, "remaining teardown executes once and retains the original failure");
        Console.WriteLine("ok - process shutdown orders match/services/settings/diagnostics, joins artwork, shares close and tolerates service/reporter faults");
    }
}
