using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;

namespace PocketEngine.Tests;

/// <summary>
/// Priors and heuristic choice answers in the search (Phase 2a). Off by default. These tests hold the new modes to the same accounting as any search, and to the one thing a prior is for: the actions it
/// likes are tried first. (That "off" is exactly what the search did before was checked when the modes were added, by playing the same 12 games with the build before and after, and again on the maintainer's
/// machine with patched and unpatched sources. It is not a test: a search's games depend on every card, deck and rule, so a pin of them goes stale with any change to the data. That is what happened on the maintainer's
/// Windows machine: its working tree had different card data from the archive the pin was made on (the card-database hash in the run manifest differed), while a clean extract of that archive played the
/// same games on Windows as on Linux, decision for decision.)
/// </summary>
public static class MctsPriorTests
{
    private static readonly Lazy<List<DeckList>> RealDecks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static Ruleset V2() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));

    private static MctsOptions Options(PriorKind prior = PriorKind.None, ChoicePolicy choices = ChoicePolicy.Random, int iterations = 40, int determinizations = 4, int threads = 1,
        double priorWeight = 1.5, double fpu = 0.1, double temperature = 20) =>
        new() { Iterations = iterations, Determinizations = determinizations, RolloutDepth = 15, Threads = threads, Prior = prior, RolloutChoices = choices, PriorWeight = priorWeight, FirstPlayUrgency = fpu, PriorTemperature = temperature };

    private static (List<MctsDecisionRecord> Decisions, GameOutcome Outcome) Play(MctsOptions options, long seed, int deckA = 0, int deckB = 1)
    {
        var db = TestData.All; var list = new List<MctsDecisionRecord>();
        var outcome = MctsArena.PlayGame(MctsArena.Mcts(db, options, list.Add), MctsArena.Heuristic(db), seed, RealDecks.Value[deckA], RealDecks.Value[deckB], V2(), db, 600);
        return (list, outcome);
    }

    // Stable, discrete search behaviour: includes every chosen action and the reported root visit counts.
    // New telemetry fields and measured timings cannot invalidate the historical behaviour fixture.
    private static string DecisionFingerprint(IReadOnlyList<SearchLogLine> log)
    {
        string transcript = string.Join("\n", log.Select(d => JsonSerializer.Serialize(new
        {
            d.Seat, d.Decision, d.Turn, d.Source, d.ChoiceKind, d.Legal, d.Chosen,
            d.Iterations, d.Failed, d.States, d.Merges,
            Top = d.Top.Select(t => new { t.Action, t.Visits }),
        })));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(transcript))).ToLowerInvariant();
    }
    private static string Fail(string json) => Check.Throws<InvalidDataException>(() => AgentSpec.Parse(json, "test.json")).Message;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Mcts prior: a spec with a prior or heuristic choices has its own canonical form and hash, and leaves the old ones alone", () =>
        {
            var prior = AgentSpec.Parse("{\"id\":\"a\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\"}}", "t");
            Check.Eq("{\"kind\":\"mcts\",\"mcts\":{\"iterations\":200,\"determinizations\":8,\"depth\":40,\"rollout\":\"heuristic\",\"prior\":\"heuristic\",\"priorWeight\":1.5,\"firstPlayUrgency\":0.1,\"priorTemperature\":20}}", prior.CanonicalBehavior(),
                "no exploration with a prior: it is not used");
            Check.Eq("8128bc4aebc4ecbb49da7d067a8bf670ebdd2c19bca44ea1e4e4b1c285eb9e8a", prior.BehaviorHash(), "hash computed independently (python hashlib) from the text above");
            var choices = AgentSpec.Parse("{\"id\":\"b\",\"kind\":\"mcts\",\"mcts\":{\"rolloutChoices\":\"heuristic\"}}", "t");
            Check.Eq("{\"kind\":\"mcts\",\"mcts\":{\"iterations\":200,\"determinizations\":8,\"depth\":40,\"rollout\":\"heuristic\",\"exploration\":1,\"rolloutChoices\":\"heuristic\"}}", choices.CanonicalBehavior());
            Check.Eq("25a196cc2e2177e231e1b6c195f34d836e38dbf3ae295100331293551f01db9a", choices.BehaviorHash());
            var plain = AgentSpec.Parse("{\"id\":\"c\",\"kind\":\"mcts\"}", "t");
            Check.Eq("{\"kind\":\"mcts\",\"mcts\":{\"iterations\":200,\"determinizations\":8,\"depth\":40,\"rollout\":\"heuristic\",\"exploration\":1}}", plain.CanonicalBehavior(), "the form every earlier run was started with");
            Check.Eq(3, new[] { plain, prior, choices }.Select(s => s.BehaviorHash()).Distinct().Count());
            Check.Eq(prior.BehaviorHash(), AgentSpec.Parse("{\"id\":\"z\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorWeight\":1.5,\"priorTemperature\":20,\"firstPlayUrgency\":0.1}}", "t").BehaviorHash(), "the defaults spelled out");
            string H(string mcts) => AgentSpec.Parse("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\"," + mcts + "}}", "t").BehaviorHash();
            foreach (var change in new[] { "\"priorWeight\":2", "\"firstPlayUrgency\":0.2", "\"priorTemperature\":30", "\"rolloutChoices\":\"heuristic\"" }) Check.True(H(change) != prior.BehaviorHash(), change);
        });

        yield return ("Mcts: a simulated game's shortcuts change nothing: the plain view scores every action the same, hides the same, and an action without its transition plays the same", () =>
        {
            var db = TestData.All; var scorer = new Ai.ActionScorer(db); int choices = 0, hidden = 0;
            void Compare(RulesEngine game)
            {
                if (game.State.Status != GameStatus.InProgress) return;
                var who = game.State.PendingChoice?.PlayerId ?? game.State.ActivePlayerId!; var other = game.State.OpponentOf(who).PlayerId;
                var full = game.ViewFor(who); var plain = game.PlainViewFor(who); var legal = game.GenerateLegalActions(who);
                Check.Eq(0, plain.Player(other).Hand.Count); Check.Eq(0, plain.Player(who).Deck.Count); hidden++;
                var answers = legal.OfType<Actions.SubmitChoiceAction>().ToList();
                if (game.State.PendingChoice != null) { choices++; Check.True(scorer.ScoreChoices(full, who, answers).SequenceEqual(scorer.ScoreChoices(plain, who, answers))); }
                else Check.True(scorer.Score(full, who, legal).SequenceEqual(scorer.Score(plain, who, legal)));
                if (legal.Count == 0) return;
                var (a, b) = (game.Fork(), game.Fork());
                Check.True(a.TryPerformAction(legal[^1], out _, out _)); Check.True(b.TryAdvance(legal[^1], out _));
                Check.Eq(a.Save(), b.Save());
            }
            for (int i = 0; i < 6; i++)
            {
                var (deckA, deckB) = (RealDecks.Value[i], RealDecks.Value[i + 6]);
                var engine = new RulesEngine(V2(), db, new Events.EventBus(), new Util.Rng(40 + i));
                engine.StartGame("g", new() { new("A", deckA.EnergyTypes, deckA.Resolve(db)), new("B", deckB.EnergyTypes, deckB.Resolve(db)) }, 40 + i);
                var driver = new Ai.GameDriver(engine, new[] { MctsArena.Heuristic(db)(engine, "A", 40 + i), MctsArena.Heuristic(db)(engine, "B", 40 + i) });
                driver.Setup();
                driver.Run(600, (game, _) => Compare(game));
            }
            Check.True(choices > 5 && hidden > 100, $"{choices} choices in {hidden} positions");
        });

        yield return ("Mcts prior: settings that would do nothing, or contradict each other, are refused", () =>
        {
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"priorWeight\":2}}");                                          // knobs without a prior
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"firstPlayUrgency\":0.3}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"priorTemperature\":5}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"exploration\":2}}");                  // PUCT does not use it
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorWeight\":0}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorWeight\":101}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"firstPlayUrgency\":-0.1}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"firstPlayUrgency\":1.5}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorTemperature\":0}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"magic\"}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"rolloutChoices\":\"clever\"}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"rollout\":\"uniform\",\"rolloutChoices\":\"heuristic\"}}");  // uniform rollouts answer at random
            Check.Throws<ArgumentOutOfRangeException>(() => new MctsOptions { PriorWeight = 0 }.Validate());
            Check.Throws<ArgumentOutOfRangeException>(() => new MctsOptions { FirstPlayUrgency = -1 }.Validate());
            Check.Throws<ArgumentOutOfRangeException>(() => new MctsOptions { PriorTemperature = 0 }.Validate());
        });

        yield return ("Mcts prior: every mode keeps the search's accounting, and a prior's numbers are a probability that the report agrees with", () =>
        {
            var variants = new (string Name, MctsOptions Options)[]
            {
                ("prior", Options(PriorKind.Heuristic)), ("heuristic choices", Options(choices: ChoicePolicy.Heuristic)),
                ("both", Options(PriorKind.Heuristic, ChoicePolicy.Heuristic)), ("wide prior", Options(PriorKind.Heuristic, priorWeight: 5, fpu: 0, temperature: 40)),
            };
            foreach (var (name, options) in variants)
            {
                var (decisions, outcome) = Play(options, 11);
                Check.True(outcome.Turns > 0 && decisions.Count > 5, name);
                int searched = 0;
                foreach (var d in decisions)
                {
                    Check.True(d.Chosen != null, name);
                    if (d.Report == null) { Check.Eq(1, d.Legal); continue; }
                    searched++;
                    var r = d.Report; var st = r.Stats!;
                    Check.Eq(40, r.Iterations + r.Failed, name + ": every iteration finished or failed");
                    Check.Eq((long)r.Iterations, st.ExpansionIterations + st.TerminalInTree, name + ": an iteration adds a node or reaches a finished game");
                    Check.Eq((long)r.Iterations, st.RolloutCutoffs + st.RolloutTerminals, name);
                    Check.True(st.RootTried >= 1 && st.RootTried <= d.Legal && st.ChosenShare > 0 && st.ChosenShare <= 1 && st.VisitEntropy >= 0 && st.VisitEntropy <= 1, name);
                    if (options.Prior == PriorKind.None)
                    {
                        Check.True(r.Root.All(x => x.Prior == 0) && st.PriorOfChosen == 0 && st.PriorEntropy == 0, name + ": no prior, nothing reported");
                        continue;
                    }
                    Check.True(Math.Abs(r.Root.Sum(x => x.Prior) - 1) < 1e-9 && r.Root.All(x => x.Prior > 0), name + ": the root's priors are a probability");
                    Check.Eq(r.Root.First(x => ReferenceEquals(x.Action, r.Chosen)).Prior, st.PriorOfChosen, name + ": the prior of the chosen action is the one in the report");
                    Check.True(st.PriorEntropy >= 0 && st.PriorEntropy <= 1, name);
                }
                Check.True(searched > 3, name);
            }
        });

        yield return ("Mcts prior: the new modes are the same on one thread and on several, and on a second run", () =>
        {
            foreach (var (name, make) in new (string, Func<int, MctsOptions>)[]
            {
                ("prior", t => Options(PriorKind.Heuristic, threads: t)), ("choices", t => Options(choices: ChoicePolicy.Heuristic, threads: t)), ("both", t => Options(PriorKind.Heuristic, ChoicePolicy.Heuristic, threads: t)),
            })
            {
                var one = Play(make(1), 21); var again = Play(make(1), 21); var three = Play(make(3), 21);
                Check.Eq(one.Outcome, again.Outcome, name); Check.Eq(one.Outcome, three.Outcome, name + ": 3 threads");
                Check.Eq(one.Decisions.Count, three.Decisions.Count, name);
                Check.Seq(one.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), three.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), name + ": same counts on 1 and 3 threads");
                Check.Seq(one.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), again.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), name + ": same counts on a second run");
            }
        });

        yield return ("Mcts prior: the first iteration tries the action the prior likes best, the first of equals", () =>
        {
            for (long seed = 1; seed <= 4; seed++)
            {
                var (decisions, _) = Play(Options(PriorKind.Heuristic, iterations: 1, determinizations: 1), seed);
                var searched = decisions.Where(d => d.Report != null).ToList();
                Check.True(searched.Count > 3);
                foreach (var d in searched)
                {
                    var root = d.Report!.Root;
                    var visited = root.Select((x, i) => (x, i)).Where(p => p.x.Visits > 0).ToList();
                    Check.Eq(1, visited.Count, "one iteration visits one root action");
                    double max = root.Max(x => x.Prior);
                    Check.Eq(root.ToList().FindIndex(x => x.Prior == max), visited[0].i, "it is the first action with the highest prior");
                }
            }
        });

        yield return ("Mcts prior: a prior concentrates the visits on fewer root actions than trying everything once", () =>
        {
            double TriedShare(MctsOptions o)
            {
                double sum = 0; int n = 0;
                foreach (long seed in new long[] { 2, 4, 6 })
                    foreach (var d in Play(o, seed).Decisions.Where(d => d.Report != null && d.Legal >= 5))
                    { sum += d.Report!.Stats!.RootTried / (double)d.Legal; n++; }
                Check.True(n >= 5, $"decisions with five or more legal actions: {n}");
                return sum / n;
            }
            double without = TriedShare(Options()), with = TriedShare(Options(PriorKind.Heuristic));
            Check.True(with < without, $"root actions tried: {with:P0} with a prior, {without:P0} without");
        });

        yield return ("Mcts prior: the report shows a prior's numbers only when there is one", () =>
        {
            var s = new SearchSummary { Decisions = 10, Iterations = 400, Determinizations = 40, RootLegalSum = 60, PriorDecisions = 4, PriorOfChosenSum = 2.0, PriorEntropySum = 3.0 };
            var line = SearchLine.From("a", 1, s);
            Check.Eq(0.5, line.PriorOfChosenMean); Check.Eq(0.75, line.PriorEntropyMean);
            Check.True(double.IsNaN(SearchLine.From("b", 1, s with { PriorDecisions = 0, PriorOfChosenSum = 0, PriorEntropySum = 0 }).PriorOfChosenMean));
            var (decisions, _) = Play(Options(PriorKind.Heuristic), 5);
            var summary = SearchSummary.From(decisions);
            Check.Eq(summary.Decisions, summary.PriorDecisions, "every searched decision had a prior");
            Check.True(summary.PriorOfChosenSum > 0 && summary.PriorEntropySum > 0);
            Check.Eq(0L, SearchSummary.From(Play(Options(), 5).Decisions).PriorDecisions);
        });
    }
}
