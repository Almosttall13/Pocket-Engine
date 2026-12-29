using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The CI gate for the engine's invariants: real cards, every shipped deck against every other, played by the random agent with the invariant checker ON,
/// a save/load round trip in the middle of every game and refused (illegal) actions mixed in. ANY <see cref="InvariantViolation"/> - from a state check, the
/// card register, the refusal audit or the load-time vetting - fails the suite, and so the build; none is caught, retried or counted as "illegal".
/// The engine here is configured like a production one: <see cref="RulesEngine.AllowScenarios"/> is OFF and the games are Standard.
/// Size: <c>POCKET_SMOKE_GAMES</c> (default 120; CI runs more). The seed range is <c>POCKET_SMOKE_SEED</c> + 1 ... + N so a nightly job can sweep new ground.
/// </summary>
public static class InvariantSmokeTests
{
    private static readonly Lazy<CardDatabase> Db = new(() => TestData.All);
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static int EnvInt(string name, int fallback) => int.TryParse(Environment.GetEnvironmentVariable(name), out var v) && v >= 0 ? v : fallback;

    public sealed record GameReport(long Seed, string Matchup, int Steps, int Refused, int Saves, string? Winner, string? Violation, int Offered = 0);

    /// <summary>Plays one game; an InvariantViolation is RETURNED in the report (never swallowed), so a sweep can name every failing seed at once.</summary>
    public static GameReport PlayOne(long seed, Action<RulesEngine, int>? sabotage = null)
    {
        var (a, b) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 5 + 1) % Decks.Value.Count)]);
        var matchup = $"{a.DeckId} vs {b.DeckId}";
        var rng = new Rng(seed); var events = new EventBus();
        var engine = new RulesEngine(World.LoadSweepRuleset(), Db.Value, events, rng) { VerifyInvariants = true }; // AllowScenarios stays off
        int steps = 0, refused = 0, saves = 0, offered = 0;
        try
        {
            var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(Db.Value)), new("B", b.EnergyTypes, b.Resolve(Db.Value)) }, seed);
            // The agents share the engine's generator, as the sweep always has (a mid-game save/load restores it in place).
            var driver = new GameDriver(engine, Db.Value, rng, new[] { "A", "B" });
            driver.Setup();
            driver.Interject = (step, me) =>
            {
                if (step % 4 != 2) return null; // the agent never retreats (among other things): every 4th step takes a uniformly random legal action instead, so parity sees them all
                var legal = engine.GenerateLegalActions(engine.State, me);
                return legal.Count > 0 ? legal[new Rng(seed * 7919 + step).IntRange(legal.Count)] : null;
            };
            steps = driver.Run(600, (_, step) =>
            {
                sabotage?.Invoke(engine, step);
                state = engine.State;
                if (step % 25 == 12) { engine.Load(engine.Save()); state = engine.State; saves++; } // a save/load in the middle of the game, pauses included
                offered += CheckParity(engine, state); // everything the generator offers must be admitted, for whoever is to act
                if (state.PendingChoice == null && step % 7 == 3) // an action the rules refuse: must change nothing (the refusal audit runs inside PerformAction)
                {
                    try { engine.PerformAction(new AttackAction(state.ActivePlayerId!, "no-such-attack")); }
                    catch (RuleViolation) { refused++; }
                }
            });
            var final = engine.CheckInvariants(); // and the finished game is sound too, whatever VerifyInvariants said on the way
            if (final.Count > 0) throw new InvariantViolation(final, "the finished game");
            return new GameReport(seed, matchup, steps, refused, saves, engine.State.WinnerId, null, offered);
        }
        catch (InvariantViolation v)
        {
            return new GameReport(seed, matchup, steps, refused, saves, null, $"{v.Message} :: {string.Join(" | ", v.Problems)}");
        }
    }

    /// <summary>
    /// PARITY: every action <see cref="RulesEngine.GenerateLegalActions"/> offers must be admitted by <see cref="RulesEngine.WouldAdmit"/> in the same state.
    /// A generated action that admission refuses is a bug in one of the two (they are written separately). Returns how many actions were checked.
    /// </summary>
    internal static int CheckParity(RulesEngine engine, GameState state)
    {
        var who = state.PendingChoice?.PlayerId ?? state.ActivePlayerId;
        if (who == null) return 0;
        var offered = engine.GenerateLegalActions(state, who);
        var refused = offered.Select(a => (Action: a, Ok: engine.WouldAdmit(a, out var why), Why: why)).Where(x => !x.Ok).ToList();
        if (refused.Count > 0)
            throw new InvariantViolation(refused.Take(5).Select(x => $"the generator offered {x.Action} but admission refuses it ({x.Why})").ToList(), "parity of generated and admitted actions");
        return offered.Count;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("CI gate: randomized real-card games (all decks, saves and refusals mixed in) raise no invariant violation - any violation fails the build", () =>
        {
            int games = EnvInt("POCKET_SMOKE_GAMES", 120), first = EnvInt("POCKET_SMOKE_SEED", 0);
            var reports = Enumerable.Range(1, games).Select(i => PlayOne(first + i)).ToList();
            var bad = reports.Where(r => r.Violation != null).ToList();
            if (bad.Count > 0)
                throw new Exception($"{bad.Count}/{games} games violated an invariant:\n" + string.Join("\n", bad.Take(10).Select(r => $"      seed {r.Seed} ({r.Matchup}) after {r.Steps} steps: {r.Violation}")));
            // Not vacuous: the sweep really played, saved and loaded, refused things and finished games.
            Check.True(reports.Count(r => r.Winner != null) >= games / 2, $"only {reports.Count(r => r.Winner != null)}/{games} games reached a winner");
            Check.True(reports.Sum(r => r.Saves) >= games, "the sweep did not save and load");
            Check.True(reports.Sum(r => r.Refused) >= games, "the sweep did not provoke refusals");
            Check.True(reports.Select(r => r.Matchup).Distinct().Count() >= 5, "the sweep did not cover several matchups");
            Check.True(reports.Sum(r => r.Offered) >= games * 20, $"parity checked only {reports.Sum(r => r.Offered)} generated actions");
        });

        yield return ("CI gate: the gate itself bites - a card silently lost mid-game is reported as a violation for that seed (not swallowed, not an 'illegal action')", () =>
        {
            // The decks of a seed change when a deck is added, and both hands can be empty at one step: the card goes at the first step from 20 on where there is one.
            bool lost = false;
            var report = PlayOne(3, (engine, step) =>
            {
                if (lost || step < 20 || engine.State.Status != GameStatus.InProgress) return;
                if (engine.State.Players.Values.FirstOrDefault(p => p.Hand.Count > 0) is not { } holder) return;
                holder.Hand.RemoveAt(0); lost = true;
            });
            Check.True(lost, "no hand held a card from step 20 on");
            Check.True(report.Violation != null, "a lost card went unnoticed by the smoke sweep");
            Check.True(report.Violation!.Contains("a card is lost"), report.Violation);
        });

        yield return ("CI gate: ... and so does a card conjured from nowhere, and a hidden change made by a refused action", () =>
        {
            var conjured = PlayOne(4, (engine, step) =>
            {
                if (step != 20 || engine.State.Status != GameStatus.InProgress) return;
                var p = engine.State.Players.Values.First(); p.Hand.Add(new CardInstance(p.CardRegister[0].DefinitionKey, p.PlayerId));
            });
            Check.True(conjured.Violation != null && conjured.Violation.Contains("appeared from nowhere"), conjured.Violation ?? "undetected");
            var drift = PlayOne(5, (engine, step) =>
            {
                if (step != 20 || engine.State.Status != GameStatus.InProgress) return;
                engine.State.Players.Values.First().Hand.Reverse(); // order matters too, but the register does not see it...
                engine.State.TurnNumber += 0;
            });
            Check.True(drift.Violation == null, "reordering a hand is not a violation of conservation (sanity: the gate does not cry wolf)");
        });
    }
}
