using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckOutcomeRecovery(CardDatabase cards)
    {
        var rules = Model.Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }.Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        int advances = 0;
        IMatchSession? session = null;
        var controller = new MatchController(cards, rules, () => WorkflowSeed, s => { session = s; advances++; return s.AdvanceAsync(); });
        controller.ProjectForTest = (_, _, _) => throw new InvalidOperationException("private projection details");
        RunWindow(cards, rules, decks, form =>
        {
            var start = Find<Button>(form, "NewMatch"); var retry = Find<Button>(form, "RetryOperation");
            var submit = Find<Button>(form, "Submit"); var save = Find<Button>(form, "SaveMatch");
            start.PerformClick();
            WaitFor(() => retry.Visible && retry.Enabled, "projection recovery to become available");
            Require(controller.ProjectionStale && !controller.Faulted && !submit.Enabled && save.Enabled
                && !Find<Label>(form, "MatchMessage").Text.Contains("private"), "display failure blocks gameplay without losing the live match or leaking exception details");
            var before = session!.CaptureAsync(); WaitForTask(before, "capture before view repair"); int steps = advances;
            controller.ProjectForTest = null; retry.PerformClick();
            WaitFor(() => submit.Enabled && !controller.ProjectionStale, "fresh view to restore input");
            var after = session!.CaptureAsync(); WaitForTask(after, "capture after view repair");
            Require(advances == steps && before.Result.ToJson() == after.Result.ToJson(), "retrying the display never advances the engine");
            var old = controller.Presentation!;
            controller.ProjectForTest = (_, _, _) => throw new InvalidOperationException("late private projection details");
            submit.PerformClick();
            WaitFor(() => retry.Enabled && controller.ProjectionStale, "stale last-good view");
            Require(controller.Presentation is { IsStale: true } && controller.Presentation.EventCursor == old.EventCursor
                && !submit.Enabled && save.Enabled && Program.Children<Label>(form).Any(label => label.Text.Contains("View out of date")),
                "a failed refresh labels the last good board stale and disables gameplay");
            controller.ProjectForTest = null;
        }, controller: controller);
        Console.WriteLine("ok - SES-18 PRS-17 stale display recovery is visible, input-safe and never submits or advances");

        bool fail = true; int decisions = 0;
        var agentController = new MatchController(cards, rules, () => WorkflowSeed)
        {
            SessionTransformForSpike = s =>
            {
                ((LocalGameSession)s).BeforeAgentDecisionForTest = () =>
                {
                    decisions++;
                    return fail ? Task.FromException(new TimeoutException("private opponent details")) : Task.CompletedTask;
                };
                return s;
            },
        };
        RunWindow(cards, rules, decks, form =>
        {
            var submit = Find<Button>(form, "Submit"); var retry = Find<Button>(form, "RetryOperation");
            Find<Button>(form, "NewMatch").PerformClick(); WaitFor(() => submit.Enabled, "opening before agent timeout");
            submit.PerformClick(); WaitFor(() => retry.Visible && retry.Enabled, "agent recovery");
            Require(decisions == 1 && !agentController.Faulted && !submit.Enabled && Find<Button>(form, "SaveMatch").Enabled
                && agentController.LastOutcome?.Domain == FailureDomain.Agent && !Find<Label>(form, "MatchMessage").Text.Contains("private"),
                "a pre-submission agent timeout stays savable, safe and distinct from an engine fault");
            fail = false; retry.PerformClick(); WaitFor(() => submit.Enabled && !agentController.InputBlocked, "explicit agent retry");
        }, controller: agentController);
        Console.WriteLine("ok - SES-22 SES-23 agent timeout offers an explicit retry while preserving save and recovery commands");
    }
}
