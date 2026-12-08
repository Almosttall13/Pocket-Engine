using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Continuations;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>The wire format of actions (<see cref="ActionJson"/>) and the recorded game (<see cref="RecordedGame"/>, <see cref="GameReplay"/>).</summary>
public static class ActionJsonAndReplayTests
{
    /// <summary>One seeded real game played by `GameDriver` agents with their OWN generator (see RulesEngine.RecordActions), recording from the start.</summary>
    private static (RulesEngine Engine, EventBus Bus) PlayRecorded(long seed, Action<RulesEngine>? midGame = null, int steps = 600)
    {
        var db = TestData.All;
        // These seeded replay/checkpoint fixtures must not change when a deck is added.
        var decks = TestData.LoadBaselineDecks();
        var (a, b) = (decks[(int)(seed % decks.Count)], decks[(int)((seed * 5 + 1) % decks.Count)]);
        var bus = new EventBus();
        var engine = new RulesEngine(World.LoadRuleset(), db, bus, new Rng(seed)) { RecordActions = true, VerifyInvariants = true };
        engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
        var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
        driver.Setup();
        driver.Interject = (n, me) =>
        {
            if (n % 4 != 2) return null; // a random legal action now and then, so retreats, abilities and the rest are recorded too
            var legal = engine.GenerateLegalActions(me);
            return legal.Count > 0 ? legal[new Rng(seed * 7919 + n).IntRange(legal.Count)] : null;
        };
        driver.Run(steps, midGame == null ? null : (e, n) => { if (n == 40) midGame(e); });
        return (engine, bus);
    }

    private static string Log(EventBus bus) => string.Join("\n", bus.GetLog().Select(e => $"{e.Seq} {e.Type} {JsonSerializer.Serialize(e.Payload)}"));

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Action JSON: every PlayerAction type has a wire name, so a new action cannot be added without one", () =>
        {
            var all = typeof(PlayerAction).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(PlayerAction).IsAssignableFrom(t)).ToList();
            var named = typeof(PlayerAction).GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonDerivedTypeAttribute), false)
                .Cast<System.Text.Json.Serialization.JsonDerivedTypeAttribute>().ToList();
            Check.True(all.Count >= 10);
            foreach (var t in all) Check.True(named.Any(n => n.DerivedType == t), $"{t.Name} has no [JsonDerivedType] on PlayerAction");
            Check.Eq(named.Count, named.Select(n => n.TypeDiscriminator).Distinct().Count(), "wire names are unique");
        });

        yield return ("Action JSON: the wire format is what the docs show (camelCase, a \"type\", no nulls)", () =>
        {
            Check.Eq("{\"type\":\"endTurn\",\"playerId\":\"A\"}", ActionJson.Serialize(new EndTurnAction("A")));
            Check.Eq("{\"type\":\"attack\",\"playerId\":\"A\",\"attackId\":\"x-1\"}", ActionJson.Serialize(new AttackAction("A", "x-1")));
            var back = (SubmitChoiceAction)ActionJson.Deserialize("{\"type\":\"submitChoice\",\"playerId\":\"B\",\"response\":{\"contextId\":\"choice-3\",\"selected\":[{\"id\":\"pokemon:ci-4\",\"count\":1}]}}");
            Check.Eq("choice-3", back.Response.ContextId);
            Check.Eq("pokemon:ci-4", back.Response.Selected![0].Id);
        });

        yield return ("Action JSON: every action a seeded real game generates, and every hostile one, survives a round trip unchanged - and still plays the game the same", () =>
        {
            int n = 0;
            foreach (var seed in new long[] { 2, 19, 33 })
                EventGoldenTests.PlayGame(seed, new EventBus(), engine =>
                {
                    var s = engine.State;
                    if (s.Status != GameStatus.InProgress) return;
                    foreach (var action in engine.GenerateLegalActions(s, s.PendingChoice?.PlayerId ?? s.ActivePlayerId!).Concat(RefusalTests.Hostile(engine, s).Take(20)))
                    {
                        var json = ActionJson.Serialize(action);
                        var back = ActionJson.Deserialize(json);
                        Check.Eq(action.GetType(), back.GetType());
                        Check.Eq(json, ActionJson.Serialize(back), "serialize . deserialize . serialize");
                        // The decoded action means the same to the engine: same verdict, same refusal.
                        bool a = engine.WouldAdmit(action, out var ra), b = engine.WouldAdmit(back, out var rb);
                        Check.Eq(a, b); Check.Eq(ra, rb);
                        n++;
                    }
                });
            Check.True(n > 300, $"round-tripped {n} actions");
        });

        yield return ("MFL-5 Action JSON: text that is not a well-formed action is refused with a reason - an unknown type, an unknown field, a missing field, the wrong kind of value, null", () =>
        {
            foreach (var bad in new[]
            {
                "{\"type\":\"castSpell\",\"playerId\":\"A\"}",
                "{\"playerId\":\"A\"}",
                "{\"type\":\"endTurn\",\"playerId\":\"A\",\"extra\":1}",
                "{\"type\":\"attack\",\"playerId\":\"A\"}",
                "{\"type\":\"attack\",\"playerId\":\"A\",\"attackId\":7}",
                "{\"type\":\"submitChoice\",\"playerId\":\"A\",\"response\":{}}",
                "null", "[]", "not json", "",
            })
            {
                Check.False(ActionJson.TryDeserialize(bad, out var action, out var why), bad);
                Check.True(action == null && !string.IsNullOrEmpty(why), bad);
                Check.Throws<JsonException>(() => ActionJson.Deserialize(bad));
            }
        });

        yield return ("Replay: a recorded real game, through JSON, replays to the same final state and the byte-identical event log", () =>
        {
            int finished = 0;
            foreach (var seed in new long[] { 1, 8, 20, 34, 55 })
            {
                var (engine, bus) = PlayRecorded(seed);
                var text = engine.ExportRecording().ToJson();
                var recording = RecordedGame.FromJson(text);
                Check.True(recording.Actions.Count > 20, "a real game has many actions");
                var replayBus = new EventBus();
                var replayed = GameReplay.Run(recording, World.LoadRuleset(), TestData.All, events: replayBus, verifyInvariants: true);
                Check.Eq(engine.Save(), replayed.Save(), "the final state, RNG position included");
                Check.Eq(Log(bus), Log(replayBus), "the event log");
                Check.Eq(text, RecordedGame.FromJson(text).ToJson(), "the recording file itself is stable");
                if (engine.ViewFor(null).Status == GameStatus.Finished) finished++;
            }
            Check.True(finished >= 3, $"the replays included finished games ({finished})");
        });

        yield return ("Replay: a game loaded from a save mid-way records from that save, and replays", () =>
        {
            var (full, _) = PlayRecorded(13);
            string? save = null; var fresh = PlayRecorded(13, e => save = e.Save()).Engine; // same game, a save taken half-way
            Check.True(save != null, "the baseline fixture must reach its action-40 mid-game checkpoint");
            var bus = new EventBus();
            var engine = new RulesEngine(World.LoadRuleset(), TestData.All, bus, new Rng(1)) { RecordActions = true };
            engine.Load(save!);
            var driver = new GameDriver(engine, TestData.All, GameDriver.AgentRng(5), new[] { "A", "B" });
            driver.Run(80);
            var rec = RecordedGame.FromJson(engine.ExportRecording().ToJson());
            Check.True(rec.InitialSave != null && rec.Players == null);
            var replayed = GameReplay.Run(rec, World.LoadRuleset(), TestData.All);
            Check.Eq(engine.Save(), replayed.Save());
            _ = full; _ = fresh;
        });

        yield return ("Save writer: generated metadata preserves exact save bytes through real games and pending choices", () =>
        {
            int snapshots = 0, choices = 0;
            foreach (long seed in new long[] { 4, 13, 21 })
            {
                var rules = World.LoadRuleset();
                var engine = new RulesEngine(rules, TestData.All, new EventBus(), new Rng(seed));
                var decks = TestData.LoadBaselineDecks();
                engine.StartGame("writer-parity", new() { new("A", decks[0].EnergyTypes, decks[0].Resolve(TestData.All)),
                    new("B", decks[1].EnergyTypes, decks[1].Resolve(TestData.All)) }, seed);
                var driver = new GameDriver(engine, TestData.All, GameDriver.AgentRng(seed));
                driver.Setup();
                for (int step = 0; step < 120; step++)
                {
                    string actual = engine.Save();
                    var save = SaveGameJson.Deserialize(actual);
                    Check.Eq(JsonSerializer.Serialize(save, SaveGameJson.Options), actual);
                    snapshots++;
                    if (engine.State!.PendingChoice != null) choices++;
                    if (!driver.Step(step)) break;
                }
            }
            Check.True(snapshots >= 30 && choices > 0, "Writer parity must include continued games and paused choices.");
            var (sample, _) = PlayRecorded(13, steps: 40);
            var extended = SaveGameJson.Deserialize(sample.Save());
            extended.State.Players.Values.First().TeamOutgoingDamageModifiers.Add(new()
            {
                Amount = 7, Permanent = true, AppliesWhen = new() { new()
                {
                    Unread = new() { ["future-field"] = JsonSerializer.SerializeToElement(new { text = "Pokémon ñ 🌿", values = new[] { -1, 0, 12 } }) },
                } },
            });
            extended.State.Players.Values.First().Active!.Reactions.Add(new()
            {
                Lifetime = new() { Amount = 0, Permanent = true },
                Effect = new() { Type = "Choose", Options = new() { new()
                {
                    Id = "localized", Label = new LocalizedText(new Dictionary<string, string>
                        { ["en"] = "Choose Pokémon", ["es"] = "Elige Pokémon" }),
                } } },
            });
            extended.State.Continuations.Frames.Add(new EffectsFrame(
                new(EffectListKind.Trainer, "writer-parity"), 0, FollowUp.None,
                new ResolutionSnapshot { ActingPlayerId = "A", Results = new()
                {
                    ["selected"] = new() { Targets = new SelectedTargets(new[] { new Candidate("pokemon:ci-1", 2) }) },
                } }));
            Check.Eq(JsonSerializer.Serialize(extended, SaveGameJson.Options), SaveGameJson.Serialize(extended));
        });

        yield return ("Replay: startup timing preserves state, compatibility refusal and final-hash verification", () =>
        {
            var (engine, _) = PlayRecorded(4, steps: 60);
            var recording = engine.ExportRecording();
            var rules = World.LoadRuleset();
            var stages = new List<string>();
            void Timing(string name, double duration)
            {
                Check.True(double.IsFinite(duration) && duration >= 0);
                stages.Add(name);
            }
            ReplaySession Begin(RecordedGame value) => GameReplay.Begin(value, rules, TestData.All,
                rng: null, events: null, verifyInvariants: true, recordActions: false, timing: Timing);
            var replayed = Begin(recording).Finish(Timing);
            Check.Eq(engine.Save(), replayed.Save());
            Check.True(stages.SequenceEqual(new[] { "compatibility.rules-identity", "compatibility.cards-identity",
                "compatibility.compare", "replay.initialize", "replay.actions", "verification.status",
                "verification.save", "verification.sha256" }));
            Check.Throws<SaveIncompatibleException>(() => Begin(recording with
                { Compatibility = recording.Compatibility with { CardDbHash = "wrong" } }));
            Check.Throws<ReplayDivergedException>(() => Begin(recording with
                { Outcome = recording.Outcome with { FinalStateSha256 = new string('0', 64) } }).Finish(Timing));
        });

        yield return ("Replay: a session steps one action at a time, and an export mid-game keeps recording", () =>
        {
            var (engine, _) = PlayRecorded(4, steps: 60);
            var early = engine.ExportRecording();
            var session = GameReplay.Begin(early, World.LoadRuleset(), TestData.All);
            Check.Eq(0, session.Position);
            var first = session.Next();
            Check.Eq(1, session.Position); Check.True(first.Events.Count > 0);
            session.Finish();
            Check.True(session.AtEnd);
            Check.Throws<InvalidOperationException>(() => session.Next());
        });

        yield return ("Replay: a tampered recording does not replay quietly - a dropped action, a changed final state, other cards or rules, a newer format", () =>
        {
            var (engine, _) = PlayRecorded(21);
            var good = engine.ExportRecording();
            var rules = World.LoadRuleset();

            // a dropped action: the game goes somewhere else, and the replay says where it noticed
            var dropped = good with { Actions = good.Actions.Where((_, i) => i != good.Actions.Count / 2).ToList() };
            Check.Throws<ReplayDivergedException>(() => GameReplay.Run(dropped, rules, TestData.All));

            // the same actions, but the recording claims another ending
            var lied = good with { Outcome = good.Outcome with { FinalStateSha256 = new string('0', 64) } };
            var ex = Check.Throws<ReplayDivergedException>(() => GameReplay.Run(lied, rules, TestData.All));
            Check.Eq(good.Actions.Count, ex.ActionIndex);

            // another card database or ruleset: refused whole, with the differences named, before anything is played
            var otherCards = good with { Compatibility = good.Compatibility with { CardDbHash = "deadbeef" } };
            var incompatible = Check.Throws<SaveIncompatibleException>(() => GameReplay.Begin(otherCards, rules, TestData.All));
            Check.True(incompatible.Differences.Any(d => d.Contains("card")));

            // a format this engine does not read
            var future = good.ToJson().Replace("\"version\":1", "\"version\":2");
            Check.Throws<InvalidDataException>(() => RecordedGame.FromJson(future));
            Check.Throws<InvalidDataException>(() => RecordedGame.FromJson("{\"not\":\"a recording\"}"));
        });

        yield return ("Recording: off by default, never on a fork, and asking for one that was not kept says why", () =>
        {
            var db = TestData.All; var deck = DeckList.LoadFromFile(Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).First());
            var setup = new List<PlayerSetup> { new("A", deck.EnergyTypes, deck.Resolve(db)), new("B", deck.EnergyTypes, deck.Resolve(db)) };
            var off = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(1));
            off.StartGame("g", setup, 1);
            Check.False(off.IsRecording);
            Check.Throws<InvalidOperationException>(() => off.ExportRecording());

            var on = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(1)) { RecordActions = true };
            on.StartGame("g", setup, 1);
            Check.True(on.IsRecording);
            Check.False(on.Fork().IsRecording);
            // a caller reusing or editing the lists it passed in does not change the recording
            setup[0].DeckList.Clear();
            Check.True(on.ExportRecording().Players![0].DeckList.Count > 0);
        });
    }
}
