using PocketEngine.App;
using PocketEngine.Client;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckPreferencePurity(CardDatabase cards)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }.Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        var controller = new MatchController(cards, rules, () => WorkflowSeed);
        string first = Path.GetTempFileName(), second = Path.GetTempFileName();
        try
        {
            RunWindow(cards, rules, decks, form =>
            {
                WaitForTask(controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic)), "preference fixture");
                WaitForTask(controller.SaveAsync(first), "save before preferences");
                foreach (string name in new[] { "ReduceMotion", "ShowHistory", "ShowInspector" })
                {
                    var check = Find<CheckBox>(form, name);
                    check.Checked = !check.Checked;
                }
                WaitForTask(controller.SaveAsync(second), "save after preferences");
                Require(File.ReadAllText(first) == File.ReadAllText(second), "preferences never alter recording, legality inputs or RNG");
            }, controller: controller);
        }
        finally { File.Delete(first); File.Delete(second); }
        Console.WriteLine("ok - " + QuickFixCatalog.Preferences);
    }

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
