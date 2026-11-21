using PocketEngine.App;
using PocketEngine.Model;
using PocketEngine.Engine;
using System.Runtime.CompilerServices;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckQuickFixes(CardDatabase cards)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v3.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }
            .Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        CheckBusyFeedback(cards, rules, decks);
        Console.WriteLine("ok - " + QuickFixCatalog.Busy);
        CheckCloseError(cards, rules, decks, reportingFails: false);
        CheckCloseError(cards, rules, decks, reportingFails: true);
        Console.WriteLine("ok - " + QuickFixCatalog.Close);
        CheckMotionPreference(cards, rules, decks);
        Console.WriteLine("ok - " + QuickFixCatalog.Motion);
        CheckErrorReporting(cards, rules, decks);
        Console.WriteLine("ok - " + QuickFixCatalog.Errors);
    }

    private static void CheckBusyFeedback(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        var controller = new MatchController(cards, rules, () => WorkflowSeed);
        RunWindow(cards, rules, decks, form =>
        {
            Find<Button>(form, "NewMatch").PerformClick();
            WaitFor(() => Find<Button>(form, "Submit").Enabled, "opening before held command");
            var decision = controller.Update!.Decision;
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var command = controller.RunAsync(() => release.Task);
            int duplicateSubmissions = 0;
            try
            {
                WaitForTask(controller.RunAsync(() => { duplicateSubmissions++; return Task.CompletedTask; }), "busy command rejection");
                Require(duplicateSubmissions == 0 && controller.Busy && ReferenceEquals(decision, controller.Update.Decision), "busy input never executes or consumes the decision");
                Require(Find<Label>(form, "MatchMessage").Text.Contains("in progress") && !Find<Button>(form, "Submit").Enabled,
                    "busy feedback is visible on the actual form");
            }
            finally { release.TrySetResult(); WaitForTask(command, "held command release"); }
            Require(Find<Button>(form, "Submit").Enabled && !Find<Label>(form, "MatchMessage").Text.Contains("in progress"),
                "the decision is available and temporary busy feedback clears after completion");
        }, controller: controller);
    }

    private static void CheckCloseError(CardDatabase cards, Ruleset rules, DeckList[] decks, bool reportingFails)
    {
        var controller = new MatchController(cards, rules, () => WorkflowSeed);
        var messages = new List<string>();
        using var reporter = new ClientErrorReporter(messages.Add);
        int closes = 0, reports = 0;
        RunWindow(cards, rules, decks, form =>
        {
            Find<Button>(form, "NewMatch").PerformClick();
            WaitFor(() => Find<Button>(form, "Submit").Enabled, "decision before failing close");
            form.Close();
            form.Close();
            WaitFor(() => form.IsDisposed, "window close despite cleanup failure");
            Require(closes == 1 && reports == 1, "repeated Close neither duplicates cleanup nor escapes the error boundary");
            if (!reportingFails) Require(messages.Count == 1 && !messages[0].Contains("private fault detail"), "close notification is safe");
        }, controller: controller, closeMatch: async () =>
        {
            closes++;
            await Task.Yield();
            await controller.CloseAsync();
            throw new InvalidOperationException("private fault detail");
        }, reportError: (error, operation) =>
        {
            reports++;
            if (reportingFails) throw new InvalidOperationException("Injected reporting failure");
            reporter.Report(error, operation);
        });
    }

    private static void CheckMotionPreference(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        bool systemReduce = true;
        RunWindow(cards, rules, decks, form =>
        {
            var motion = Find<CheckBox>(form, "ReduceMotion");
            var useSystem = Find<Button>(form, "UseSystemMotion");
            Require(motion.Checked && !useSystem.Enabled, "system animation off starts in reduced motion");
            systemReduce = false;
            WaitForTask(Task.Run(form.RefreshSystemMotionPreference), "background system notification");
            WaitFor(() => !motion.Checked, "system animation on updates on the UI thread");
            motion.Checked = true;
            form.RefreshSystemMotionPreference();
            Require(motion.Checked && useSystem.Enabled && motion.AccessibleDescription!.Contains("override"), "explicit override wins over system changes");
            useSystem.PerformClick();
            Require(!motion.Checked && !useSystem.Enabled, "returning to system re-reads its current preference");
            systemReduce = true;
            form.RefreshSystemMotionPreference();
            Require(motion.Checked, "subsequent system changes are followed again");
        }, readSystemReduceMotion: () => systemReduce);
        RunWindow(cards, rules, decks, form => Require(Find<CheckBox>(form, "ReduceMotion").Checked == WindowsMotionPreference.ReadReduceMotion(),
            "production default reads the native client-area animation preference"));
    }

    private static void CheckErrorReporting(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        RunWindow(cards, rules, decks, form =>
        {
            int uiThread = Environment.CurrentManagedThreadId;
            var messages = new List<string>();
            using var reporter = new ClientErrorReporter(message =>
            {
                Require(Environment.CurrentManagedThreadId == uiThread, "error notification is marshalled to the UI context");
                messages.Add(message);
            });
            reporter.BindContext(SynchronizationContext.Current!);
            Application.OnThreadException(new InvalidOperationException("secret opponent card / stack marker"));
            Require(messages.Count == 1 && reporter.Entries.Length == 1, "installed UI exception handler records and notifies");
            var args = new UnobservedTaskExceptionEventArgs(new AggregateException(new InvalidOperationException("secret background marker")));
            WaitForTask(Task.Run(() => reporter.OnUnobservedTaskException(null, args)), "background error handler");
            WaitFor(() => messages.Count == 2, "background error notification");
            Require(args.Observed && reporter.Entries.Length == 2 && messages.All(m => !m.Contains("secret") && !m.Contains("Exception")),
                "task failure is observed and no exception detail is shown");
            Require(reporter.Entries.All(e => messages.Any(m => m.Contains(e.CorrelationId)))
                && reporter.Entries.Select(e => e.CorrelationId).Distinct().Count() == 2, "safe reference IDs correlate with detailed diagnostics");
            var abandoned = AbandonFaultedTask();
            WaitFor(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Application.DoEvents();
                return messages.Count == 3;
            }, "installed unobserved-task event handler");
            Require(!abandoned.IsAlive && reporter.Entries.Length == 3 && !messages[2].Contains("secret"),
                "an actually unobserved task reaches the installed process handler safely");
            for (int i = 0; i < 70; i++) reporter.Report(new InvalidOperationException("bounded detail"), "handling input");
            Require(reporter.Entries.Length == 64, "in-memory diagnostic retention is bounded");
            reporter.Dispose();
            reporter.Dispose();
            int count = messages.Count;
            reporter.Report(new InvalidOperationException("late error"), "closing");
            Require(messages.Count == count, "disposed reporter ignores late reports");
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AbandonFaultedTask() => new(Task.FromException(new InvalidOperationException("secret unobserved task")));
}
