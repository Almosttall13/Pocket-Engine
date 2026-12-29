using System.Text;
using PocketEngine.Ai.Mcts;
using PocketEngine.Cli;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;

namespace PocketEngine.Tests;

/// <summary>Runs: game records, the manifest that pins what a run was played with, the directory a run lives in, and the runner that plays, stops and resumes.</summary>
public static class SimulationRunTests
{
    private static readonly Lazy<List<string>> RealDeckFiles = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).ToList());
    private static readonly Lazy<List<DeckList>> RealDecks = new(() => RealDeckFiles.Value.Select(DeckList.LoadFromFile).ToList());

    private static Ruleset Rules(string id = "pocket-v2") => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", id + ".json"));

    private static AgentSpec Spec(string id, string kind) => AgentSpec.Parse($"{{\"id\":\"{id}\",\"kind\":\"{kind}\"}}", "t");

    private static SimulationEnvironment Env(params AgentSpec[] specs) =>
        new(specs.Length > 0 ? specs : new[] { Spec("heuristic", "heuristic"), Spec("uniform", "uniform") }, RealDecks.Value, Rules(), TestData.All);

    /// <summary>6 matchups x 2 pairs x 2 = 24 cheap games: heuristic against uniform over three decks.</summary>
    private static Schedule SmallSchedule(long seed = 5) =>
        Schedule.RoundRobin(new[] { "heuristic", "uniform" }, RealDecks.Value.Take(3).Select(d => d.DeckId).ToList(), DeckPairs.Unordered, 2, seed);

    private static string Temp() => Directory.CreateTempSubdirectory("simrun").FullName;

    private static void WithTemp(Action<string> body)
    {
        var dir = Temp();
        try { body(dir); } finally { Directory.Delete(dir, true); }
    }

    private static RunStore NewRun(string dir, SimulationEnvironment env, Schedule? schedule = null) =>
        RunStore.Create(Path.Combine(dir, "run"), RunManifest.Create(schedule ?? SmallSchedule(), "test", env, 600));

    private static List<GameRecord> Sorted(RunStore s) => s.ReadRecords().Select(r => r.WithoutTiming()).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();

    public static IEnumerable<(string, Action)> All()
    {
        // ---- parts of a run ----
        yield return ("Run parts: a schedule played as three --shard parts and merged is the run played in one go", () => WithTemp(dir =>
        {
            string root = World.RepoRoot();
            string At(string name) => Path.Combine(dir, name);
            int Tournament(params string[] args) => TournamentCommand.Run(args, root, TextWriter.Null);
            string[] run = ["run", "--gauntlet", "heuristic", "--agents", "uniform", "--decks", "pikachu-ex,rabbit-jumping", "--pairs", "2", "--ruleset", "pocket-v4", "--out"];
            Check.Eq(0, Tournament([.. run, At("whole")]));
            for (int part = 1; part <= 3; part++) Check.Eq(0, Tournament([.. run, At("p" + part), "--shard", part + "/3"]), "part " + part);
            var parts = Enumerable.Range(1, 3).Select(i => RunStore.Open(At("p" + i))).ToList();
            foreach (var part in parts)
                Check.True(part.ReadRecords().GroupBy(r => r.Id[..r.Id.LastIndexOf('.')]).All(pair => pair.Count() == 2), "the two games of a pair are in one part");
            Check.Eq(3, Tournament("merge", At("some"), At("p1"), At("p2")), "a part is missing");
            Check.Eq(0, Tournament("merge", At("merged"), At("p1"), At("p2"), At("p3")));
            Check.True(Sorted(RunStore.Open(At("whole"))).SequenceEqual(Sorted(RunStore.Open(At("merged")))));
            Check.Throws<InvalidDataException>(() => RunStore.Merge(At("twice"), [parts[0], parts[0]]));
            Check.Eq(1, Tournament([.. run, At("bad"), "--shard", "4/3"]));
        }));

        yield return ("Deck sets: tuning has 12 decks and held-out 6 others, all of them real", () =>
        {
            var env = SimulationEnvironment.Load(World.RepoRoot(), "pocket-v4");
            var tuning = env.DeckSets["tuning"]; var kept = env.DeckSets["held-out"];
            Check.Eq(12, tuning.Count); Check.Eq(6, kept.Count);
            Check.Eq(18, tuning.Concat(kept).Distinct().Count());
            Check.True(tuning.Concat(kept).All(id => env.Decks.Any(d => d.DeckId == id)));
        });

        // ---- records ----
        yield return ("Run records: a game's record round-trips, matches its planned game, and is one JSON line", () =>
        {
            var env = Env(); var player = env.Player(600);
            var game = SmallSchedule().Games().First();
            var rec = GameRecord.From(player.Play(game), TimeSpan.FromMilliseconds(1234));
            var line = rec.ToJsonLine();
            Check.True(!line.Contains('\n'));
            Check.Eq(rec, GameRecord.Parse(line));
            Check.True(rec.Matches(game));
            Check.True(!rec.Matches(game with { Seed = game.Seed + 1 }), "a different seed is a different game");
            Check.True(!rec.Matches(game with { SeatAAgent = "uniform", SeatBAgent = "heuristic" }));
            Check.Eq(1234L, rec.ElapsedMs);
            Check.Eq(0L, rec.WithoutTiming().ElapsedMs);
            Check.True(rec.Status is RecordStatus.Finished or RecordStatus.StepLimit);
            Check.True(!line.Contains("null"), "absent values are left out, not written as null");
        });

        yield return ("Run records: a record that is wrong in any way is refused", () =>
        {
            var good = GameRecord.From(Env().Player(600).Play(SmallSchedule().Games().First()), TimeSpan.Zero).ToJsonLine();
            GameRecord.Parse(good);
            Check.Throws<System.Text.Json.JsonException>(() => GameRecord.Parse(good.Replace("}", ",\"extra\":1}")));
            Check.Throws<System.Text.Json.JsonException>(() => GameRecord.Parse(good.Replace("\"status\":\"finished\"", "\"status\":\"won\"").Replace("\"status\":\"stepLimit\"", "\"status\":\"won\"")));
            Check.Throws<System.Text.Json.JsonException>(() => GameRecord.Parse("{\"matchup\":\"x\"}"));
            Check.Throws<System.Text.Json.JsonException>(() => GameRecord.Parse(good[..^5]));
            Check.Throws<System.Text.Json.JsonException>(() => GameRecord.Parse("[]"));
        });

        // ---- manifest ----
        yield return ("Run manifest: it round-trips, its fingerprint ignores the date and description, and a hand-edited file is refused", () =>
        {
            var env = Env(); var schedule = SmallSchedule();
            var m = RunManifest.Create(schedule, "one", env, 600, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var again = RunManifest.Parse(m.ToJson(), "t");
            Check.Eq(m.Fingerprint, again.Fingerprint);
            Check.Eq(schedule.GameCount, again.ToSchedule().GameCount);
            Check.Seq(schedule.Games(), again.ToSchedule().Games());
            Check.Eq(m.Fingerprint, RunManifest.Create(schedule, "another description", env, 600, DateTimeOffset.UtcNow).Fingerprint);
            Check.True(m.Fingerprint != RunManifest.Create(schedule, "one", env, 601).Fingerprint, "the step limit is part of the run");
            Check.True(m.Fingerprint != RunManifest.Create(SmallSchedule(6), "one", env, 600).Fingerprint, "so is the master seed");
            Check.Eq(2, m.Agents.Count); Check.Eq(3, m.Decks.Count);
            Check.Throws<InvalidDataException>(() => RunManifest.Parse(m.ToJson().Replace("\"maxSteps\": 600", "\"maxSteps\": 999"), "t"));
            Check.Throws<InvalidDataException>(() => RunManifest.Parse(m.ToJson().Replace("\"format\": 1", "\"format\": 2"), "t"));
            Check.Throws<InvalidDataException>(() => RunManifest.Parse("{\"nonsense\":1}", "t"));
        });

        yield return ("Run manifest: only the agents and decks a schedule uses are recorded, and an unknown one is refused", () =>
        {
            var env = Env();
            var m = RunManifest.Create(new Schedule(new[] { new Matchup("heuristic", "uniform", RealDecks.Value[2].DeckId, RealDecks.Value[2].DeckId) }, 1, 1), "x", env, 600);
            Check.Eq(1, m.Decks.Count);
            Check.Throws<ArgumentException>(() => RunManifest.Create(new Schedule(new[] { new Matchup("heuristic", "ghost", RealDecks.Value[0].DeckId, RealDecks.Value[0].DeckId) }, 1, 1), "x", env, 600));
            Check.Throws<ArgumentException>(() => RunManifest.Create(new Schedule(new[] { new Matchup("heuristic", "uniform", "no-deck", "no-deck") }, 1, 1), "x", env, 600));
        });

        yield return ("Run manifest: a changed agent, deck or ruleset is named, an unchanged environment has no differences", () =>
        {
            var env = Env(); var m = RunManifest.Create(SmallSchedule(), "t", env, 600);
            Check.Eq(0, m.Differences(env).Count);
            var agent = m.Differences(Env(Spec("heuristic", "heuristic"), AgentSpec.Parse("{\"id\":\"uniform\",\"kind\":\"heuristic\"}", "t")));
            Check.Eq(1, agent.Count); Check.True(agent[0].Contains("agent 'uniform'"), agent[0]);
            // DeckId is logical identity; it need not match the source filename or its case.
            var deck = RealDecks.Value.Select((d, i) => i == 1 ? DeckList.LoadFromFile(RealDeckFiles.Value[i]) : d).ToList();
            deck[1].Cards[0].Count += 1;
            var changedDeck = m.Differences(new SimulationEnvironment(env.Specs, deck, env.Ruleset, env.Cards));
            Check.Eq(1, changedDeck.Count); Check.True(changedDeck[0].Contains($"deck '{deck[1].DeckId}'"), changedDeck[0]);
            var rules = m.Differences(new SimulationEnvironment(env.Specs, env.Decks, Rules("pocket-v1"), env.Cards));
            Check.True(rules.Count == 1 && rules[0].Contains("ruleset"), string.Join(";", rules));
            var e = Check.Throws<RunIncompatibleException>(() => m.RequireCompatible(new SimulationEnvironment(env.Specs, env.Decks, Rules("pocket-v1"), env.Cards)));
            Check.Eq(1, e.Differences.Count);
        });

        // ---- the run directory ----
        yield return ("Run store: a run is created once, the manifest is written whole, and a directory with a run is refused", () => WithTemp(dir =>
        {
            var env = Env(); var store = NewRun(dir, env);
            Check.True(File.Exists(store.ManifestPath) && File.Exists(store.GamesPath));
            Check.True(!File.Exists(store.ManifestPath + ".tmp"), "no temporary file is left");
            Check.Eq(0, store.ReadRecords().Count);
            Check.Eq(SmallSchedule().GameCount, store.ReadManifest().ToSchedule().GameCount);
            Check.Throws<InvalidOperationException>(() => NewRun(dir, env));
            Check.Throws<FileNotFoundException>(() => RunStore.Open(Path.Combine(dir, "nothing-here")));
            Check.Eq(store.Directory, RunStore.Open(store.Directory).Directory);
        }));

        yield return ("Run store: a half-written last line is not a record and is cut off on repair; a damaged complete line is refused", () => WithTemp(dir =>
        {
            var env = Env(); var store = NewRun(dir, env);
            TournamentRunner.Run(store, env.Player(600), new RunOptions(1, 3));
            Check.Eq(3, store.ReadRecords().Count);
            long whole = new FileInfo(store.GamesPath).Length;
            File.AppendAllText(store.GamesPath, "{\"id\":\"heuristic|uniform|x#0.0\",\"matchup\":\"hal", new UTF8Encoding(false));
            Check.Eq(3, store.ReadRecords().Count, "reading ignores the partial line");
            Check.True(new FileInfo(store.GamesPath).Length > whole, "a plain read leaves the file alone");
            Check.Eq(3, store.ReadRecords(repair: true).Count);
            Check.Eq(whole, new FileInfo(store.GamesPath).Length, "repair cuts it off");
            File.AppendAllText(store.GamesPath, "this is not a record\n");
            var e = Check.Throws<InvalidDataException>(() => store.ReadRecords());
            Check.True(e.Message.Contains("line 4"), e.Message);
        }));

        yield return ("Run store: two writers on one run are refused, a reader is not, and the lock is released afterwards", () => WithTemp(dir =>
        {
            var env = Env(); var store = NewRun(dir, env);
            using (store.AcquireWriterLock())
            {
                var e = Check.Throws<IOException>(() => store.AcquireWriterLock());
                Check.True(e.Message.Contains("another run"), e.Message);
                Check.Throws<IOException>(() => TournamentRunner.Run(store, env.Player(600), new RunOptions(1, 1)));
                using var appender = store.OpenAppender();
                appender.Append(GameRecord.From(env.Player(600).Play(SmallSchedule().Games().First()), TimeSpan.Zero));
                Check.Eq(1, store.ReadRecords().Count, "status can read a run that is being written");
            }
            Check.True(!File.Exists(Path.Combine(store.Directory, RunStore.LockFile)), "the lock file is gone");
            using (store.AcquireWriterLock()) { }
        }));

        // ---- the runner ----
        yield return ("Runner: plays every game of a schedule once, each record is the game its id names, and a finished run plays nothing more", () => WithTemp(dir =>
        {
            var env = Env(); var store = NewRun(dir, env); var schedule = SmallSchedule();
            var s = TournamentRunner.Run(store, env.Player(600), new RunOptions(2));
            Check.True(s.Complete && s.Errors == 0 && !s.Cancelled, s.ToString());
            Check.Eq((24, 0, 24), (s.Total, s.AlreadyDone, s.PlayedNow));
            var records = store.ReadRecords();
            Check.Eq(24, records.Select(r => r.Id).Distinct().Count());
            var planned = schedule.Games().ToDictionary(g => g.Id);
            Check.True(records.All(r => r.Matches(planned[r.Id])));
            var again = TournamentRunner.Run(store, env.Player(600), new RunOptions(2));
            Check.Eq((24, 0), (again.AlreadyDone, again.PlayedNow));
        }));

        yield return ("Runner: stopping and resuming in pieces gives the same records as one run, on any number of threads", () => WithTemp(dir =>
        {
            var env = Env(); var player = env.Player(600);
            var whole = RunStore.Create(Path.Combine(dir, "whole"), RunManifest.Create(SmallSchedule(), "t", env, 600));
            TournamentRunner.Run(whole, player, new RunOptions(1));
            var pieces = RunStore.Create(Path.Combine(dir, "pieces"), RunManifest.Create(SmallSchedule(), "t", env, 600));
            Check.Eq(5, TournamentRunner.Run(pieces, player, new RunOptions(3, 5)).Done);
            Check.Eq(11, TournamentRunner.Run(pieces, player, new RunOptions(1, 6)).Done);
            Check.True(TournamentRunner.Run(pieces, player, new RunOptions(4)).Complete);
            Check.Seq(Sorted(whole), Sorted(pieces));
            var many = RunStore.Create(Path.Combine(dir, "many"), RunManifest.Create(SmallSchedule(), "t", env, 600));
            TournamentRunner.Run(many, player, new RunOptions(4));
            Check.Seq(Sorted(whole), Sorted(many));
        }));

        yield return ("Runner: after a crash in the middle of a line the run is repaired and finishes as an uninterrupted one would", () => WithTemp(dir =>
        {
            var env = Env(); var player = env.Player(600);
            var whole = RunStore.Create(Path.Combine(dir, "whole"), RunManifest.Create(SmallSchedule(), "t", env, 600));
            TournamentRunner.Run(whole, player, new RunOptions(2));
            var crashed = RunStore.Create(Path.Combine(dir, "crashed"), RunManifest.Create(SmallSchedule(), "t", env, 600));
            TournamentRunner.Run(crashed, player, new RunOptions(1, 9));
            var lastGame = SmallSchedule().Games().ElementAt(9);
            var partial = GameRecord.From(player.Play(lastGame), TimeSpan.Zero).ToJsonLine();
            File.AppendAllText(crashed.GamesPath, partial[..(partial.Length / 2)], new UTF8Encoding(false));
            var s = TournamentRunner.Run(crashed, player, new RunOptions(2));
            Check.True(s.Complete, s.ToString());
            Check.Eq(9, s.AlreadyDone, "the half line was not counted");
            Check.Eq(24, crashed.ReadRecords().Count);
            Check.Seq(Sorted(whole), Sorted(crashed));
        }));

        yield return ("Runner: a record that is not a game of the schedule is refused and nothing is played", () => WithTemp(dir =>
        {
            var env = Env(); var player = env.Player(600);
            var store = NewRun(dir, env);
            TournamentRunner.Run(store, player, new RunOptions(1, 4));
            var first = store.ReadRecords()[0];
            void Append(GameRecord r) => File.AppendAllText(store.GamesPath, r.ToJsonLine() + "\n", new UTF8Encoding(false));
            Append(first);
            var dup = Check.Throws<InvalidDataException>(() => TournamentRunner.Run(store, player, new RunOptions(1)));
            Check.True(dup.Message.Contains("two records"), dup.Message);
            File.WriteAllLines(store.GamesPath, store.ReadRecords().Take(4).Select(r => r.ToJsonLine()));
            Append(first with { Id = "heuristic|uniform|nowhere|nowhere#0.0" });
            var unknown = Check.Throws<InvalidDataException>(() => TournamentRunner.Run(store, player, new RunOptions(1)));
            Check.True(unknown.Message.Contains("not a game of this run"), unknown.Message);
            File.WriteAllLines(store.GamesPath, store.ReadRecords().Take(4).Select(r => r.ToJsonLine()));
            File.WriteAllLines(store.GamesPath, store.ReadRecords().Select((r, i) => i == 2 ? r with { Seed = r.Seed + 1 } : r).Select(r => r.ToJsonLine()));
            var wrong = Check.Throws<InvalidDataException>(() => TournamentRunner.Run(store, player, new RunOptions(1)));
            Check.True(wrong.Message.Contains("does not match"), wrong.Message);
            Check.Eq(4, store.ReadRecords().Count, "no game was played on a damaged run");
        }));

        yield return ("Runner: asking it to stop finishes the games in progress, records them, and the run resumes to the end", () => WithTemp(dir =>
        {
            var env = Env(); var player = env.Player(600);
            var store = NewRun(dir, env);
            using var cts = new CancellationTokenSource();
            var s = TournamentRunner.Run(store, player, new RunOptions(1, null, cts.Token, p => { if (p.Done == 3) cts.Cancel(); }));
            Check.True(s.Cancelled && !s.Complete, s.ToString());
            Check.Eq(3, s.PlayedNow);
            Check.Eq(3, store.ReadRecords().Count, "every game that was played is on disk");
            var rest = TournamentRunner.Run(store, player, new RunOptions(2));
            Check.True(rest.Complete && !rest.Cancelled);
            Check.Eq(24, store.ReadRecords().Count);
        }));

        yield return ("Runner: a game that throws is recorded as an error, the run goes on, and a resume does not replay it", () => WithTemp(dir =>
        {
            var env = Env(Spec("heuristic", "heuristic"), Spec("boom", "uniform"));
            var factories = new Dictionary<string, AgentFactory>
            {
                ["heuristic"] = MctsArena.Heuristic(TestData.All),
                ["boom"] = (_, _, _) => throw new InvalidOperationException("this agent cannot be built"),
            };
            var player = new GamePlayer(factories, env.Decks, env.Ruleset, env.Cards, 600);
            var schedule = Schedule.RoundRobin(new[] { "heuristic", "boom" }, new[] { env.Decks[0].DeckId, env.Decks[1].DeckId }, DeckPairs.Unordered, 1, 1);
            var store = RunStore.Create(Path.Combine(dir, "run"), RunManifest.Create(schedule, "t", env, 600));
            var seen = 0;
            var s = TournamentRunner.Run(store, player, new RunOptions(2, null, default, p => seen = p.Errors));
            Check.Eq((schedule.GameCount, schedule.GameCount), (s.Errors, s.PlayedNow));
            Check.Eq(schedule.GameCount, seen);
            Check.True(s.Complete);
            var r = store.ReadRecords();
            Check.True(r.All(x => x.Status == RecordStatus.Error && x.Error!.Contains("cannot be built") && x.Winner == null));
            var again = TournamentRunner.Run(store, player, new RunOptions(1));
            Check.Eq((0, schedule.GameCount), (again.PlayedNow, again.Errors));
        }));

        // ---- the command ----
        yield return ("Tournament command: run, stop, status and resume, and a changed agent is refused", () => WithTemp(dir =>
        {
            var root = World.RepoRoot();
            var agents = Path.Combine(dir, "agents"); Directory.CreateDirectory(agents);
            File.WriteAllText(Path.Combine(agents, "heuristic.json"), "{\"id\":\"heuristic\",\"kind\":\"heuristic\"}");
            File.WriteAllText(Path.Combine(agents, "uniform.json"), "{\"id\":\"uniform\",\"kind\":\"uniform\"}");
            var run = Path.Combine(dir, "r");
            var d = RealDecks.Value;
            string[] schedule = { "--agents", "heuristic,uniform", "--decks", $"{d[0].DeckId},{d[1].DeckId}", "--pairs", "2", "--agents-dir", agents, "--out", run, "--games-parallel", "2" };

            var o = new StringWriter();
            Check.Eq(3, TournamentCommand.Run(new[] { "run" }.Concat(schedule).Concat(new[] { "--limit", "5" }).ToArray(), root, o));
            Check.True(o.ToString().Contains("5/12 games done") && o.ToString().Contains("tournament resume"), o.ToString());

            o = new StringWriter();
            Check.Eq(0, TournamentCommand.Run(new[] { "status", run }, root, o));
            Check.True(o.ToString().Contains("5/12 games") && o.ToString().Contains("heuristic") && o.ToString().Contains("uniform"), o.ToString());

            o = new StringWriter();
            Check.Eq(1, TournamentCommand.Run(new[] { "run" }.Concat(schedule).ToArray(), root, o));
            Check.True(o.ToString().Contains("already holds a run"), o.ToString());

            // Resume under a changed agent: refused, and the run is untouched.
            var changed = Path.Combine(dir, "changed"); Directory.CreateDirectory(changed);
            File.WriteAllText(Path.Combine(changed, "heuristic.json"), "{\"id\":\"heuristic\",\"kind\":\"heuristic\"}");
            File.WriteAllText(Path.Combine(changed, "uniform.json"), "{\"id\":\"uniform\",\"kind\":\"heuristic\"}");
            long before = new FileInfo(Path.Combine(run, RunStore.GamesFile)).Length;
            o = new StringWriter();
            Check.Eq(1, TournamentCommand.Run(new[] { "resume", run, "--agents-dir", changed }, root, o));
            Check.True(o.ToString().Contains("agent 'uniform'"), o.ToString());
            Check.Eq(before, new FileInfo(Path.Combine(run, RunStore.GamesFile)).Length);

            o = new StringWriter();
            Check.Eq(0, TournamentCommand.Run(new[] { "resume", run, "--agents-dir", agents, "--games-parallel", "2" }, root, o));
            Check.True(o.ToString().Contains("12/12 games done (7 played now, 5 already there)"), o.ToString());
            Check.Eq(12, RunStore.Open(run).ReadRecords().Count);

            Check.Eq(1, TournamentCommand.Run(new[] { "resume", Path.Combine(dir, "nothing") }, root, new StringWriter()));
            Check.Eq(1, TournamentCommand.Run(new[] { "resume" }, root, new StringWriter()));
        }));
    }
}
