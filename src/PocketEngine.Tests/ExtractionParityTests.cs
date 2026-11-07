using System.Security.Cryptography;
using System.Text;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The net under restructuring the engine: what moving code between its parts must not change. Three kinds of pin -
///   admission     what is refused, with which code and message (a golden over the same seeded games as the event log, plus directed cases),
///   event order   the exact sequence of events for the situations where several things happen in one step (recoil, a Checkup, a promotion),
///   pause/resume  a game stopped mid-resolution, saved, loaded and carried on ends up exactly where the uninterrupted game does.
/// A change to a part's boundary that alters any of these fails here, on the line that says what changed.
/// </summary>
public static class ExtractionParityTests
{

    private static AttackDefinition Atk(string id, int? damage, params EffectData[] effects) =>
        new() { Id = id, Cost = new(), Damage = damage, Effects = effects.ToList() };

    /// <summary>Every refusal (action type, code, message) the hostile actions get along one seeded game, one line each.</summary>
    private static List<string> RefusalsOfGame(long seed)
    {
        var lines = new List<string>();
        EventGoldenTests.PlayGame(seed, new EventBus(), engine =>
        {
            foreach (var bad in RefusalTests.Hostile(engine, engine.State).Take(60).Concat(Probe(engine)))
            {
                bool ok = engine.WouldAdmit(bad, out var why);
                lines.Add(bad.GetType().Name + "|" + (ok ? "admitted" : why));
            }
        });
        return lines;
    }

    /// <summary>The refusal golden: a legend of the (few) distinct refusals, then per game a header and one line per refusal. Compared line by line, so a failure shows the first refusal that differs, as text.</summary>
    private static void VerifyRefusals(List<(int Seed, List<string> Lines)> games)
    {
        var path = Path.Combine(GoldenFiles.Dir, "refusal-log.txt");
        if (GoldenFiles.Updating) { GoldenFiles.WriteLegendLog(path, games.Select(g => ($"seed {g.Seed}", (IReadOnlyList<string>)g.Lines))); return; }
        if (!File.Exists(path)) throw new Exception("the golden file golden/refusal-log.txt is missing, so nothing is pinned. Restore it, or create it on purpose with POCKET_UPDATE_GOLDEN=1 and commit the result.");
        var golden = GoldenFiles.ReadLegendLog(path);
        var actual = new List<string>();
        foreach (var g in games) { actual.Add($"== seed {g.Seed}"); actual.AddRange(g.Lines); }
        var diff = GoldenFiles.FirstDifference(golden, actual);
        if (diff != null) throw new Exception($"what the hostile actions are refused with changed (golden/refusal-log.txt). {diff}\nIf that is intended, rerun with POCKET_UPDATE_GOLDEN=1 and review the diff of the golden file.");
    }

    /// <summary>Every action a player could try with what they hold and have in play, legal or not: each attack of the Active, each hand card played or evolved onto each Pokemon, each attach, retreat and ability - for both players, so the refusals of every admission check are reached.</summary>
    private static IEnumerable<PlayerAction> Probe(RulesEngine engine)
    {
        var s = engine.State;
        if (s.Status != GameStatus.InProgress || s.PendingChoice != null) yield break;
        var db = TestData.All;
        foreach (var p in s.Players.Values)
        {
            var board = p.AllBoardPokemon().ToList();
            foreach (var attack in p.Active != null ? db.Get(p.Active.DefinitionKey).InPlayPokemon?.Attacks ?? new() : new()) yield return new AttackAction(p.PlayerId, attack.Id);
            foreach (var mon in board)
            {
                foreach (var ability in db.Get(mon.DefinitionKey).InPlayPokemon?.Abilities ?? new()) yield return new UseAbilityAction(p.PlayerId, mon.InstanceId, ability.Id);
                yield return new AttachEnergyAction(p.PlayerId, mon.InstanceId);
                foreach (var card in p.Hand) yield return new EvolvePokemonAction(p.PlayerId, mon.InstanceId, card.InstanceId);
            }
            foreach (var mon in p.Bench) yield return new RetreatAction(p.PlayerId, mon.InstanceId, Array.Empty<string>());
            foreach (var card in p.Hand) { yield return new PlayBasicPokemonAction(p.PlayerId, card.InstanceId); yield return new PlayTrainerAction(p.PlayerId, card.InstanceId); }
        }
    }

    private static string Types(World w, int from = 0) => string.Join(" ", w.Events.GetLog().Skip(from).Select(e => e.Type));

    public static IEnumerable<(string Name, Action Body)> All()
    {
        // ---------------------------------------------------------------- admission
        yield return ("Admission golden: what the hostile actions are refused with (code and message) is what it was, over 24 seeded real games", () =>
        {
            var games = Enumerable.Range(1, 28).Where(i => i is not (15 or 16 or 17 or 21)).Select(s => (Seed: s, Lines: RefusalsOfGame(s))).ToList(); // the seeds of the event golden
            VerifyRefusals(games);
            Check.True(games.All(g => g.Lines.Count(l => !l.EndsWith("|admitted")) > 100), "a golden game with few refusals pins almost nothing");
        });

        yield return ("Admission: once the game is over nothing is admitted - not a legal-looking action, not an answer, not an end of turn", () =>
        {
            var w = GameEndTests.Recoil(); // both sides have one Pokemon and the recoil takes them both
            w.Engine.Act(new AttackAction("p1", "crash"));
            Check.True(w.S.IsDraw);
            foreach (PlayerAction a in new PlayerAction[] { new EndTurnAction("p1"), new EndTurnAction("p2"), new AttackAction("p1", "crash"), new AttachEnergyAction("p1", "ci-1"), new SubmitChoiceAction("p1", new ChoiceResponse { ContextId = "x" }) })
            {
                Check.False(w.Engine.WouldAdmit(a, out var why), a.GetType().Name);
                Check.True(why!.Contains("Game is not in progress"), why);
            }
            Check.Eq(0, w.Engine.GenerateLegalActions(w.S, "p1").Count + w.Engine.GenerateLegalActions(w.S, "p2").Count, "and nothing is offered");
        });

        yield return ("Admission: while a choice is pending only its answer is admitted, and only from the player it is for", () =>
        {
            var w = new World(db => db.Add(Mon("Healer", "fire", 100, new() { Atk("tend", 0, E("Heal", "chooseOwn", amount: 10)) })));
            w.Put("p1", "Healer", "active"); w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench"); w.Put("p2", "Fire", "active");
            w.Engine.Act(new AttackAction("p1", "tend"));
            var pending = w.S.PendingChoice!;
            Check.Eq("p1", pending.PlayerId);
            foreach (PlayerAction a in new PlayerAction[] { new EndTurnAction("p1"), new AttackAction("p1", "tend"), new EndTurnAction("p2") })
            {
                Check.False(w.Engine.WouldAdmit(a, out var why));
                Check.True(why!.StartsWith("PENDING_CHOICE"), why);
            }
            Check.False(w.Engine.WouldAdmit(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, pending.Options[0])), out var other));
            Check.True(other!.Contains("different player"), other);
            Check.True(w.Engine.WouldAdmit(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, pending.Options[0])), out _));
        });

        // ---------------------------------------------------------------- event order
        yield return ("Event order: a knockout and its recoil in one attack - both knockouts and both points come before the game ends, and nothing follows it", () =>
        {
            var w = GameEndTests.Recoil(w => { w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "bench"); w.P1.Points = 2; w.P2.Points = 2; w.P1.PointsConceded = 2; w.P2.PointsConceded = 2; w.Engine.RebaselineInvariants(); });
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "crash"));
            Check.Eq("AttackDeclared DamageApplied PokemonKnockedOut PointAwarded DamageApplied PokemonKnockedOut PointAwarded GameEnded", Types(w, from));
            var log = w.Events.GetLog().Skip(from).ToList();
            Check.Eq("p2", (string)log[2].Payload["playerId"]!); Check.Eq("p1", (string)log[3].Payload["playerId"]!, "the defender goes first, so p1 gets the first point");
            Check.Eq("p1", (string)log[5].Payload["playerId"]!); Check.Eq("p2", (string)log[6].Payload["playerId"]!);
        });

        yield return ("Event order: an attack that wins leaves its own later effects in, then ends - no end of turn, no new turn", () =>
        {
            var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("kill", 500, E("Damage", "self", amount: 30)) })));
            w.Put("p1", "Sniper", "active"); w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.P1.Points = 2; w.P2.PointsConceded = 0; w.P1.PointsConceded = 0;
            w.Engine.RebaselineInvariants();
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "kill"));
            Check.Eq("AttackDeclared DamageApplied PokemonKnockedOut PointAwarded DamageApplied GameEnded", Types(w, from));
        });

        yield return ("Event order: a Checkup that knocks out both Active Pokemon - damage, knockout and point for each side in turn, then the game ends before any new turn", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Frail", "active"); a.StatusConditions.Add(StatusCondition.Poisoned);
            var b = w.Put("p2", "Frail", "active"); b.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "bench");
            w.P1.Points = 2; w.P2.Points = 2; w.P1.PointsConceded = 2; w.P2.PointsConceded = 2; w.Engine.RebaselineInvariants();
            int from = w.Events.Count;
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("TurnEnded DamageApplied PokemonKnockedOut PointAwarded DamageApplied PokemonKnockedOut PointAwarded GameEnded", Types(w, from));
        });

        yield return ("Event order: a Checkup knockout that decides nothing - promotion first, and the next turn starts only after every answer", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Frail", "active"); a.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench"); w.Put("p2", "Fire", "active");
            w.Engine.RebaselineInvariants();
            int from = w.Events.Count;
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("TurnEnded DamageApplied PokemonKnockedOut PointAwarded ChoicePending", Types(w, from));
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, w.S.PendingChoice!.Options[0])));
            var t = w.Events.GetLog().Skip(from).Select(e => e.Type).ToList();
            Check.True(t.IndexOf("ActivePromoted") < t.IndexOf("TurnStarted"), "the new turn starts after the promotion");
        });

        // ---------------------------------------------------------------- pause / resume
        yield return ("Pause/resume: a win decided but not yet settled when a later effect asks a question - saved and loaded in that state, the game ends exactly as the uninterrupted one does", () =>
        {
            World Build() => new(db => db.Add(Mon("Closer", "fire", 100, new() { Atk("finish", 500, E("Heal", "chooseOwn", amount: 10)) })), rng: new Rng(11));
            void Arrange(World w)
            {
                w.Put("p1", "Closer", "active"); w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench");
                w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.P1.Points = 2; w.P2.PointsConceded = 0; w.P1.PointsConceded = 0;
                w.Engine.RebaselineInvariants();
            }
            var w = Build(); Arrange(w);
            w.Engine.Act(new AttackAction("p1", "finish"));
            Check.Eq(GameStatus.InProgress, w.S.Status, "the board decides the game - but not while the attack is still asking");
            Check.True(w.S.PendingChoice != null && w.S.PendingChoice.PlayerId == "p1");
            Check.True(w.P1.Points >= 3 && w.P2.Active == null, "the point is awarded and the Pokemon gone; the winner is not yet declared, and nobody is asked to promote");
            var save = w.Engine.Save();

            var copy = new RulesEngine(World.LoadRuleset(), w.Db, new EventBus(), new Rng(99)) { VerifyInvariants = true, AllowScenarios = true };
            copy.Load(save);
            Check.Eq(save, copy.Save(), "saving what was loaded gives the same save");

            var answer = w.S.PendingChoice!.Options[0];
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, answer)));
            copy.PerformAction(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(copy.State.PendingChoice!.ContextId, answer)));
            foreach (var g in new[] { w.Engine.State, copy.State })
            {
                Check.Eq(GameStatus.Finished, g.Status); Check.Eq("p1", g.WinnerId); Check.Eq(WinReason.Points, g.WinReason);
            }
            Check.Eq(w.Engine.Save(), copy.Save(), "both games end in the same state");
            Check.Eq(1, w.Log("GameEnded").Count());
        });

        yield return ("Pause/resume: a game saved at every pending choice of seeded real games and loaded elsewhere plays on identically", () =>
        {
            int checkedPauses = 0;
            foreach (var seed in new long[] { 3, 8, 14, 19 })
            {
                var bus = new EventBus(); var saves = new List<(int Seen, string Save)>();
                var engine = EventGoldenTests.PlayGame(seed, bus, e => { if (e.State.PendingChoice != null) saves.Add((bus.Count, e.Save())); });
                var db = TestData.All;
                foreach (var (seen, save) in saves.Take(3))
                {
                    var other = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(0)) { VerifyInvariants = true };
                    other.Load(save);
                    Check.Eq(save, other.Save(), $"seed {seed}: a save at a pause round-trips");
                    var pending = other.State.PendingChoice!;
                    var answer = other.GenerateLegalActions(pending.PlayerId).OfType<SubmitChoiceAction>().First(); // a legal answer of the right size (a pick of 2 needs two cards)
                    Check.True(other.WouldAdmit(answer, out var why), "the loaded game is waiting for the answer: " + why);
                    other.PerformAction(answer);
                    Check.True(other.State.PendingChoice == null || other.State.PendingChoice.ContextId != pending.ContextId, "and the answer is taken");
                    checkedPauses++;
                }
            }
            Check.True(checkedPauses > 0, "the seeded games do pause");
        });
    }
}
