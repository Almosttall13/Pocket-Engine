using System.Diagnostics;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// What a decision costs, so a search-based AI can be planned against a number and a regression that makes the engine ten times slower fails the build. It plays real seeded games under the
/// 30-turn ruleset (`pocket-v2`, the one the CLI plays: under `pocket-v1` a game nobody can win never ends, and a Pokemon that piles up hundreds of Energy makes every decision slower for a reason
/// no real game has) and times each part of one decision: the legal actions, the player's view, the action itself (which builds the result the caller gets back), a fork and a save.
/// The numbers are printed (`# bench ...`, visible with the rest of the test output); the budgets are deliberately loose - about 20 times what was measured - because machines differ and the
/// point is an order of magnitude, not a percentage.
/// </summary>
public static class DecisionBenchmarkTests
{
    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Benchmark: a decision in real 30-turn games costs well under a millisecond, and the games end", () =>
        {
            var db = TestData.All;
            var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));
            var decks = Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
            var warmStart = Stopwatch.GetTimestamp();
            var ticks = new Dictionary<string, long>(); var calls = new Dictionary<string, int>();
            int games = 0, finished = 0, decisions = 0, maxEnergy = 0;
            void Add(string part, long t) { ticks[part] = ticks.GetValueOrDefault(part) + t; calls[part] = calls.GetValueOrDefault(part) + 1; }
            long Time(Action a) { var s = Stopwatch.GetTimestamp(); a(); return Stopwatch.GetTimestamp() - s; }

            void PlayGame(long seed, bool measured)
            {
                var (a, b) = (decks[(int)(seed % decks.Count)], decks[(int)((seed * 5 + 1) % decks.Count)]);
                var engine = new RulesEngine(rules, db, new EventBus(), new Rng(seed));
                engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
                var rng = GameDriver.AgentRng(seed);
                var agents = new[] { "A", "B" }.ToDictionary(id => id, id => new HeuristicAgent(id, db, rng));
                foreach (var (id, agent) in agents) engine.PerformAction(agent.DecideSetup(engine.ViewFor(id)));
                for (int step = 0; step < 2000 && engine.ViewFor(null).Status == GameStatus.InProgress; step++)
                {
                    var s = engine.State;
                    var who = s.PendingChoice?.PlayerId ?? s.ActivePlayerId!;
                    IReadOnlyList<PlayerAction> legal = null!; GameView view = null!;
                    long tLegal = Time(() => legal = engine.GenerateLegalActions(who));
                    long tView = Time(() => view = engine.ViewFor(who));
                    var action = s.PendingChoice != null ? rng.Pick(legal.OfType<SubmitChoiceAction>().ToList()) : agents[who].DecideAction(view, legal) ?? new EndTurnAction(who);
                    long tFork = step % 10 == 0 ? Time(() => engine.Fork()) : -1, tSave = step % 10 == 0 ? Time(() => engine.Save()) : -1;
                    long tPerform = Time(() => engine.PerformAction(action));
                    if (!measured) continue;
                    decisions++; Add("legal actions", tLegal); Add("view", tView); Add("perform action", tPerform);
                    if (tFork >= 0) { Add("fork", tFork); Add("save", tSave); }
                    maxEnergy = Math.Max(maxEnergy, s.Players.Values.SelectMany(p => p.AllBoardPokemon()).Select(m => m.AttachedEnergy.Count).DefaultIfEmpty(0).Max());
                }
                if (measured) { games++; if (engine.ViewFor(null).Status == GameStatus.Finished) finished++; }
            }

            // Warm-up: the runtime compiles hot code in a second, optimised tier after a short while, and a decision measured before that is several times slower than the steady state a
            // long search runs in. Play unmeasured games for a couple of seconds first.
            for (long seed = 1; Stopwatch.GetElapsedTime(warmStart).TotalSeconds < 2.5; seed++) PlayGame(seed, measured: false);
            for (long seed = 1001; seed <= 1040; seed++) PlayGame(seed, measured: true);

            double Us(string part) => ticks[part] * 1e6 / Stopwatch.Frequency / calls[part];
            foreach (var part in new[] { "legal actions", "view", "perform action", "fork", "save" })
                Console.WriteLine($"# bench decision part {part,-14} {Us(part),8:F1} us  ({calls[part]} calls)");
            double perDecision = Us("legal actions") + Us("view") + Us("perform action");
            Console.WriteLine($"# bench one decision (legal actions + view + action): {perDecision:F1} us = {1e6 / perDecision:F0} decisions/s on one thread; {finished} of {games} games ended; most Energy on one Pokemon: {maxEnergy}");

            Check.True(finished >= games * 9 / 10, $"under the 30-turn ruleset the games end ({finished} of {games})");
            Check.True(perDecision < 2000, $"a decision takes {perDecision:F0} us; the budget is 2000");
            Check.True(Us("fork") < 2000, $"a fork takes {Us("fork"):F0} us; the budget is 2000");
            Check.True(maxEnergy < 100, $"{maxEnergy} Energy on one Pokemon: a real game does not do that (and every decision gets slower with it)");
        });
    }
}
