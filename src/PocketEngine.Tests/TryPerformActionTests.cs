using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// <c>TryPerformAction</c> is <c>PerformAction</c> with the refusal as a value. These tests hold the two to the same behaviour: same admission, same resolution, same state, events
/// and random numbers afterwards, and a refusal that does not cost an exception.
/// </summary>
public static class TryPerformActionTests
{
    private static readonly long[] Seeds = { 3, 11, 24, 47, 90 };

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("TryPerformAction: on every hostile and every legal action of seeded real games it agrees with PerformAction - accepted or refused, the refusal's code and message, the game afterwards, the events", () =>
        {
            int refused = 0, accepted = 0;
            foreach (var seed in Seeds)
                EventGoldenTests.PlayGame(seed, new EventBus(), engine =>
                {
                    var s = engine.State;
                    if (s.Status != GameStatus.InProgress) return;
                    var candidates = RefusalTests.Hostile(engine, s).Take(40).Concat(engine.GenerateLegalActions(s, s.PendingChoice?.PlayerId ?? s.ActivePlayerId!).Take(3)).ToList();
                    foreach (var action in candidates)
                    {
                        var viaPerform = engine.Fork(); var viaTry = engine.Fork();
                        string? performRefusal = null; StateTransition? performed = null;
                        try { performed = viaPerform.PerformAction(action); }
                        catch (RuleViolation rv) { performRefusal = $"{rv.Code}: {rv.Message}"; }

                        bool ok = viaTry.TryPerformAction(action, out var tried, out var refusal);
                        Check.Eq(performed != null, ok, $"{action} accepted by one and not the other");
                        Check.Eq(performRefusal, refusal?.ToString(), "the refusal");
                        Check.Eq(performed == null, tried == null, "a transition exactly when accepted");
                        Check.Eq(viaPerform.Save(), viaTry.Save(), "the game afterwards (state and RNG position)");
                        if (ok) { accepted++; Check.Eq(performed!.Events.Count, tried!.Events.Count, "events"); Check.Eq(performed.IsPaused, tried.IsPaused, "paused"); }
                        else refused++;
                    }
                });
            Check.True(refused > 100 && accepted > 20, $"the sweep must cover both outcomes (refused {refused}, accepted {accepted})");
        });

        yield return ("TryPerformAction: a refusal is a return value - no exception is thrown for it, even a first-chance one", () =>
        {
            int firstChance = 0;
            void Count(object? _, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs __) => Interlocked.Increment(ref firstChance);
            int refused = 0;
            EventGoldenTests.PlayGame(7, new EventBus(), engine =>
            {
                var s = engine.State;
                if (s.Status != GameStatus.InProgress) return;
                var hostile = RefusalTests.Hostile(engine, s).Take(15).ToList();
                AppDomain.CurrentDomain.FirstChanceException += Count;
                try { foreach (var a in hostile) if (!engine.Fork().TryPerformAction(a, out _, out var why)) { refused++; Check.True(why != null && why.Code.Length > 0); } }
                finally { AppDomain.CurrentDomain.FirstChanceException -= Count; }
            });
            Check.True(refused > 50, "enough refusals were tried");
            Check.Eq(0, firstChance, "exceptions thrown while refusing");
        });

        yield return ("TryPerformAction: a refused action leaves the game exactly as it was, with the refusal audit on", () =>
        {
            var live = EventGoldenTests.PlayGame(5, new EventBus(), null).Fork();
            live.VerifyInvariants = true;
            var before = live.Save();
            Check.False(live.TryPerformAction(new EndTurnAction("nobody"), out var t, out var why));
            Check.True(t == null && why != null);
            Check.Eq(before, live.Save());
        });

        yield return ("TryPerformAction: calling it with no game still throws - misuse is not a move the player can retry", () =>
        {
            var engine = new RulesEngine(World.LoadRuleset(), TestData.All, new EventBus(), new PocketEngine.Util.Rng(1));
            Check.Throws<InvalidOperationException>(() => engine.TryPerformAction(new EndTurnAction("A"), out _, out _)); // no game yet
        });
    }
}
