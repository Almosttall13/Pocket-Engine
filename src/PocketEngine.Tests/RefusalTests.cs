using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The refusal contract (docs/refusal-contract.md). ENFORCED by the engine: a RuleViolation can only come from admission; a failure once resolution has begun is
/// an EngineFault and stops the engine; a source scan keeps RuleViolation out of resolution code. DIAGNOSED by the audit (VerifyInvariants): admission itself
/// changed nothing - shown by leaking on purpose from the one place admission calls into effect code (CanResolve), and by thousands of hostile actions thrown at
/// real games and compared independently of the engine's own audit.
/// </summary>
public static class RefusalTests
{
    private static readonly HashSet<string> EngineParts = new() { "Engine/AttackResolver.cs", "Engine/TurnManager.cs", "Engine/KnockoutResolver.cs", "Engine/ChoiceManager.cs", "Engine/AdmissionChecks.cs", "Engine/EffectRuntime.cs" };

    private static readonly Lazy<CardDatabase> RealDb = new(() => TestData.All);
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());


    /// <summary>
    /// A primitive that does something observable. `status` picks what: state, event, rng, card, counter, handbuilt. Registered twice, to leak from the two places
    /// code runs: <c>TestLeakyAdmission</c> leaks in CanResolve (which admission consults, then refuses), <c>TestLeakyResolution</c> leaks in Execute and then
    /// raises a RuleViolation (which resolution must never do).
    /// </summary>
    private static void Leak(EffectData e, ResolutionContext ctx)
    {
        switch (e.Id)
        {
            case "state": ctx.State.Player(ctx.ActingPlayerId).Points += 1; break;
            case "event": ctx.Events.Emit(new Mulligan("p1", 0)); break;
            case "rng": ctx.Rng.Chance(0.5); break;
            case "card": ctx.State.NewCard(K("Fire"), ctx.ActingPlayerId); break;
            case "counter": ctx.State.ChoiceSequence++; break;
            case "handbuilt": _ = new CardInstance(K("Fire"), ctx.ActingPlayerId); break;
        }
    }

    /// <summary>Adds the two primitives that misbehave on purpose to ONE database's registries (no other game sees them).</summary>
    private static void RegisterLeaky(CardDatabase db)
    {
        db.Registries.Effects.Register(new EffectPrimitive
        {
            Type = "TestLeakyAdmission",
            CanResolve = (ctx, e) => { Leak(e, ctx); return false; },   // admission asks "can this do anything?": a careless answer changes the game, then refuses
            Execute = (ctx, e) => EffectResult.None,
        });
        db.Registries.Effects.Register(new EffectPrimitive
        {
            Type = "TestLeakyResolution",
            Execute = (ctx, e) => { Leak(e, ctx); throw new RuleViolation("refused after the fact", "TEST_REFUSAL"); },
        });
    }

    private static (World W, PlayTrainerAction Play) LeakyWorld(string primitive, string mode, bool verify)
    {
        var w = new World(db => { RegisterLeaky(db); db.Add(TrainerCard("Leaky", E(primitive, id: mode))); });
        w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
        var card = w.Put("p1", "Leaky", "hand");
        w.Engine.VerifyInvariants = verify;
        return (w, new PlayTrainerAction("p1", card.InstanceId));
    }

    /// <summary>Near-misses and nonsense: variants of what is legal now, and of what is not.</summary>
    internal static IEnumerable<PlayerAction> Hostile(RulesEngine engine, GameState s)
    {
        string me = s.PendingChoice?.PlayerId ?? s.ActivePlayerId ?? s.TurnOrder[0], other = s.OpponentOf(me).PlayerId;
        var mine = s.Player(me); var theirs = s.Player(other);
        string theirCard = theirs.Hand.FirstOrDefault()?.InstanceId ?? theirs.Active?.InstanceId ?? "ci-1";
        var bogus = new ChoiceData { TargetInstanceId = "ci-nope", InstanceIds = new[] { "ci-nope" }, EnergyType = "nothing" };

        yield return new EndTurnAction(other);
        yield return new AttachEnergyAction(me, "ci-nope");
        yield return new AttachEnergyAction(me, theirs.Active?.InstanceId ?? "ci-nope");
        yield return new PlayBasicPokemonAction(me, theirCard);
        yield return new PlayBasicPokemonAction(me, "ci-nope");
        yield return new EvolvePokemonAction(me, "ci-nope", "ci-nada");
        yield return new PlayTrainerAction(me, "ci-nope");
        yield return new PlayTrainerAction(me, theirCard, bogus);
        yield return new RetreatAction(me, "ci-nope", new[] { "ci-nope" });
        yield return new AttackAction(me, "no-such-attack", bogus);
        yield return new UseAbilityAction(me, "ci-nope", "nothing", bogus);
        yield return new SetupPlacementAction(me, mine.Active?.InstanceId ?? "ci-1", new string[0]);
        yield return new SubmitChoiceAction(me, new ChoiceResponse { ContextId = "x" });
        yield return new SubmitChoiceAction(other, ChoiceResponse.ForInstance("choice-nope", "ci-nope"));

        if (s.PendingChoice is { } pending)
        {
            yield return new EndTurnAction(me);                                              // nothing but the answer is allowed
            yield return new SubmitChoiceAction(other, new ChoiceResponse { ContextId = pending.ContextId });
            yield return new SubmitChoiceAction(me, new ChoiceResponse { ContextId = "choice-9999" });
            yield return new SubmitChoiceAction(me, new ChoiceResponse { ContextId = pending.ContextId });
            yield return new SubmitChoiceAction(me, new ChoiceResponse { ContextId = pending.ContextId, InstanceIds = new[] { "ci-nope" } });
            yield return new SubmitChoiceAction(me, new ChoiceResponse { ContextId = pending.ContextId, EnergyType = "nothing" });
            yield return new SubmitChoiceAction(me, new ChoiceResponse { ContextId = pending.ContextId, Selected = new[] { new Candidate("ci-nope", 1) } });
            yield return new SubmitChoiceAction(me, new ChoiceResponse { ContextId = pending.ContextId, InstanceIds = pending.Options.Concat(pending.Options).Concat(new[] { "ci-nope" }).ToList() });
            yield break;
        }

        // The near misses: each legal action, made wrong in one way.
        foreach (var legal in engine.GenerateLegalActions(s, me).Take(60))
        {
            yield return legal with { PlayerId = other };
            switch (legal)
            {
                case AttachEnergyAction a: yield return a with { TargetInstanceId = theirs.Active?.InstanceId ?? "ci-nope" }; break;
                case PlayBasicPokemonAction a: yield return a with { InstanceId = theirCard }; break;
                case EvolvePokemonAction a: yield return a with { TargetInstanceId = a.HandCardInstanceId, HandCardInstanceId = a.TargetInstanceId }; break;
                case PlayTrainerAction a: yield return a with { Choice = bogus }; break;
                case RetreatAction a: yield return a with { BenchInstanceId = mine.Active?.InstanceId ?? "ci-nope" }; yield return a with { EnergyToDiscard = new[] { "ci-nope", "ci-nope" } }; break;
                case AttackAction a: yield return a with { AttackId = a.AttackId + "-x" }; yield return a with { Choice = bogus }; break;
                case UseAbilityAction a: yield return a with { AbilityId = a.AbilityId + "-x" }; yield return a with { SourceInstanceId = "ci-nope" }; break;
            }
        }
    }

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- DIAGNOSTIC: the audit catches an admission that changed something
        foreach (var (mode, symptom) in new[]
        {
            ("state", "the game state changed"), ("event", "event(s) were emitted"), ("rng", "random-number stream moved"),
            ("card", "card-id counter moved"), ("counter", "choice counter moved"), ("handbuilt", "built outside the game's own numbering"),
        })
        {
            yield return ($"Admission audit: a check that {mode switch { "state" => "changes state", "event" => "emits an event", "rng" => "draws randomness", "card" => "creates a card", "counter" => "bumps a counter", _ => "builds a card by hand" }} and then refuses is caught", () =>
            {
                var (w, play) = LeakyWorld("TestLeakyAdmission", mode, verify: true);
                var ex = Check.Throws<InvariantViolation>(() => w.Engine.PerformAction(play));
                Check.True(ex.Problems.Any(p => p.Contains(symptom)), $"expected '{symptom}', got: {string.Join(" | ", ex.Problems)}");
                Check.True(ex.Problems.All(p => p.Contains("NO_VALID_TARGET")), "each problem says which refusal it followed");
            });
            yield return ($"Admission audit: with VerifyInvariants off, the same leak ({mode}) goes unnoticed - the audit is a diagnostic, it finds the leak but never prevents it", () =>
            {
                var (w, play) = LeakyWorld("TestLeakyAdmission", mode, verify: false);
                var ex = Check.Throws<RuleViolation>(() => w.Engine.PerformAction(play));
                Check.Eq("NO_VALID_TARGET", ex.Code);
                Check.False(w.Engine.IsFaulted, "a refusal never faults the engine");
            });
        }

        // ---------------------------------------------------------------- ENFORCED: resolution cannot refuse
        foreach (var verify in new[] { true, false })
            yield return ($"Refusal contract (VerifyInvariants={verify}): a RuleViolation raised during resolution is an EngineFault, never a refusal - and the engine stops", () =>
            {
                var (w, play) = LeakyWorld("TestLeakyResolution", "state", verify);
                var fault = Check.Throws<EngineFault>(() => w.Engine.PerformAction(play));
                Check.True(fault.InnerException is RuleViolation { Code: "TEST_REFUSAL" }, "the original is kept as InnerException");
                Check.True(w.Engine.IsFaulted);
                var again = Check.Throws<EngineFault>(() => w.Engine.PerformAction(new EndTurnAction("p1")));
                Check.True(again.Message.Contains("faulted"), again.Message);
            });

        yield return ("Refusal contract: any failure during resolution - not only a RuleViolation - is an EngineFault", () =>
        {
            var w = new World(db => { db.Registries.Effects.Register(new EffectPrimitive { Type = "TestExplodes", Execute = (ctx, e) => throw new InvalidOperationException("boom") }); db.Add(TrainerCard("Boom", E("TestExplodes"))); });
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var card = w.Put("p1", "Boom", "hand");
            var fault = Check.Throws<EngineFault>(() => w.Engine.PerformAction(new PlayTrainerAction("p1", card.InstanceId)));
            Check.True(fault.InnerException is InvalidOperationException);
            Check.True(w.Engine.IsFaulted);
        });

        yield return ("Refusal contract: a fault lasts until a game is loaded or started, and a load restores a working engine", () =>
        {
            var (w, play) = LeakyWorld("TestLeakyResolution", "state", verify: true);
            var save = w.Engine.Save();
            Check.Throws<EngineFault>(() => w.Engine.PerformAction(play));
            Check.True(w.Engine.IsFaulted);
            w.Engine.Load(save);
            Check.False(w.Engine.IsFaulted, "Load replaces the half-changed game");
            w.Engine.PerformAction(new EndTurnAction("p1"));
        });

        // ---------------------------------------------------------------- an unsound game faults the engine too
        yield return ("Fault boundary: a post-action invariant failure faults the engine, and no further action is accepted", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var saved = w.Engine.Save();
            w.P1.Hand.Add(w.P1.Active!); // a duplicate, introduced behind the engine's back
            var ex = Check.Throws<InvariantViolation>(() => w.Engine.PerformAction(new EndTurnAction("p1")));
            Check.True(ex.Problems.Any());
            Check.True(w.Engine.IsFaulted);
            var again = Check.Throws<EngineFault>(() => w.Engine.PerformAction(new EndTurnAction("p2")));
            Check.True(again.Message.Contains("faulted"), again.Message);
            Check.False(w.Engine.WouldAdmit(new EndTurnAction("p2"), out _));
            Check.Eq(0, w.Engine.GenerateLegalActions(w.Engine.State!, "p2").Count);
            Check.Throws<EngineFault>(() => w.Engine.Save());
            Check.True(w.Engine.CheckInvariants().Any(), "State and CheckInvariants stay readable while faulted");
            w.Engine.Load(saved);
            Check.False(w.Engine.IsFaulted);
            w.Engine.PerformAction(new EndTurnAction("p1"));
        });
        yield return ("Fault boundary: a refusal on an unsound game faults the engine as well", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.P1.Hand.Add(w.P1.Active!);
            Check.Throws<InvariantViolation>(() => w.Engine.PerformAction(new AttackAction("p1", "no-such-attack")));
            Check.True(w.Engine.IsFaulted);
            Check.Throws<EngineFault>(() => w.Engine.PerformAction(new EndTurnAction("p1")));
        });
        yield return ("Fault boundary: with VerifyInvariants off an unsound game is not noticed, so nothing faults", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.Engine.VerifyInvariants = false; w.P1.Points = -1;
            w.Engine.PerformAction(new EndTurnAction("p1"));
            Check.False(w.Engine.IsFaulted);
        });
        foreach (var mode in new[] { "state", "event", "rng", "card", "counter", "handbuilt" })
            yield return ($"Fault boundary: an admission that leaked ({mode}) faults the engine", () =>
            {
                var (w, play) = LeakyWorld("TestLeakyAdmission", mode, verify: true);
                Check.Throws<InvariantViolation>(() => w.Engine.PerformAction(play));
                Check.True(w.Engine.IsFaulted);
                Check.Throws<EngineFault>(() => w.Engine.PerformAction(new EndTurnAction("p1")));
            });

        yield return ("Refusal contract: an ordinary refusal never faults the engine, however many there are", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            for (int i = 0; i < 20; i++) Check.Throws<RuleViolation>(() => w.Engine.PerformAction(new AttackAction("p1", "no-such-attack")));
            Check.False(w.Engine.IsFaulted);
        });

        yield return ("Refusal contract: RuleViolation is constructed only by admission code (source scan: rules engine (the RulesEngine files and the parts it is made of) Admit*/Assert*, choice validation, setup validation) - never in resolution, effects or primitives", () =>
        {
            var root = Path.Combine(World.RepoRoot(), "src", "PocketEngine");
            var allowed = new (string File, Func<string, bool> Method)[]
            {
                ("Engine/RulesEngine.cs", m => m.StartsWith("Admit") || m.StartsWith("Assert") || m == "RequireActingPlayer" || m == "StartGame" || m == "StartGameState" || m == "StartGameNow"),
                ("Actions/ChoiceResolver.cs", _ => true),
                ("Engine/SetupValidation.cs", _ => true),
            };
            var offenders = new List<string>();
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                // The engine is one partial class across several files plus the parts it delegates to (turns, attacks, knockouts, choices, admission checks): the rule is about the engine.
                if ((rel.StartsWith("Engine/RulesEngine.") && rel.EndsWith(".cs")) || EngineParts.Contains(rel)) rel = "Engine/RulesEngine.cs";
                string method = "";
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var header = System.Text.RegularExpressions.Regex.Match(lines[i], @"^    (?:public|private|internal|protected)[^=;(]*?\b(\w+)\s*(?:<[^>]*>)?\(");
                    if (header.Success) method = header.Groups[1].Value;
                    if (!lines[i].Contains("new RuleViolation(")) continue;
                    if (lines[i].TrimStart().StartsWith("//") || lines[i].TrimStart().StartsWith("///")) continue;
                    if (rel == "Engine/RuleViolation.cs") continue;
                    var ok = allowed.Any(a => a.File == rel && a.Method(method));
                    if (!ok) offenders.Add($"{rel}:{i + 1} in {method}()");
                }
            }
            Check.Eq(0, offenders.Count, "RuleViolation outside admission code: " + string.Join("; ", offenders));
        });

        yield return ("RefusalAudit: unchanged means no differences; each kind of change is named on its own", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active");
            RefusalAudit Now() => RefusalAudit.Capture(w.S, w.Rng, w.Events);
            var before = Now();
            Check.Eq(0, before.Differences(Now()).Count);

            w.Events.Emit(new Mulligan("p1", 0));
            Check.Seq(new[] { "1 event(s) were emitted" }, before.Differences(Now()));

            before = Now(); w.Rng.Chance(0.5);
            Check.True(before.Differences(Now()).Single().Contains("random-number stream moved"));

            before = Now(); w.S.NewCard(K("Fire"), "p1");
            Check.True(before.Differences(Now()).Any(d => d.Contains("card-id counter moved")));

            before = Now(); w.S.ChoiceSequence++;
            Check.True(before.Differences(Now()).Any(d => d.Contains("choice counter moved")));

            before = Now(); w.P1.Points++;
            Check.True(before.Differences(Now()).Single().StartsWith("the game state changed, near:"));

            before = Now(); _ = new CardInstance(K("Fire"), "p1");
            Check.True(before.Differences(Now()).Single().Contains("built outside the game's own numbering"));
        });

        // ---------------------------------------------------------------- hostile actions against real games
        yield return ("Refusal: thousands of hostile actions against real games leave state, events, RNG and counters untouched (checked independently of the audit)", () =>
        {
            int refused = 0, accepted = 0, pendingRefusals = 0;
            var codes = new HashSet<string>();
            for (int seed = 1; seed <= 10; seed++)
            {
                var (a, b) = (Decks.Value[seed % Decks.Value.Count], Decks.Value[(seed * 7 + 1) % Decks.Value.Count]);
                var rng = new Rng(seed); var events = new EventBus();
                var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, events, rng) { AllowScenarios = true }; // the audit is OFF: this test does its own comparing
                var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(RealDb.Value)), new("B", b.EnergyTypes, b.Resolve(RealDb.Value)) }, seed);
                var driver = new GameDriver(engine, RealDb.Value, GameDriver.AgentRng(seed));

                // refusals during setup, too
                foreach (var bad in Hostile(engine, state)) Attempt(bad);
                driver.Setup(); // a hostile placement may have been legal, so only those still waiting place theirs

                driver.Run(400, (_, _) => { foreach (var bad in Hostile(engine, state).Take(80)) Attempt(bad); }); // a hostile action that happened to be legal can end the game: Run notices

                void Attempt(PlayerAction bad)
                {
                    var save = engine.Save(); int logged = events.Count; long handBuilt = CardInstance.HandBuiltCount;
                    bool paused = state.PendingChoice != null;
                    try { engine.PerformAction(bad); accepted++; }
                    catch (RuleViolation ex)
                    {
                        refused++; if (paused) pendingRefusals++; codes.Add((ex.Code ?? "") + ": " + (ex.Message.Length > 30 ? ex.Message[..30] : ex.Message));
                        Check.True(save == engine.Save(), $"seed {seed}: refused {bad} ({ex.Message}) but the saved game changed");
                        Check.Eq(logged, events.Count, $"seed {seed}: refused {bad} but events were emitted");
                        Check.Eq(handBuilt, (long)CardInstance.HandBuiltCount);
                    }
                }
            }
            Check.True(refused > 4000, $"only {refused} refusals exercised ({accepted} hostile actions happened to be legal)");
            Check.True(pendingRefusals > 100, $"only {pendingRefusals} refusals while a choice was pending");
            Check.True(codes.Count >= 12, $"only {codes.Count} distinct refusal reasons: {string.Join(" | ", codes)}");
        });

        yield return ("Refusal: the engine's own audit agrees on the same hostile games (VerifyInvariants on, nothing thrown but RuleViolation)", () =>
        {
            int refused = 0;
            for (int seed = 11; seed <= 16; seed++)
            {
                var (a, b) = (Decks.Value[seed % Decks.Value.Count], Decks.Value[(seed + 2) % Decks.Value.Count]);
                var rng = new Rng(seed);
                var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, new EventBus(), rng) { VerifyInvariants = true, AllowScenarios = true };
                var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(RealDb.Value)), new("B", b.EnergyTypes, b.Resolve(RealDb.Value)) }, seed);
                var driver = new GameDriver(engine, RealDb.Value, GameDriver.AgentRng(seed));
                driver.Setup();
                driver.Run(300, (_, _) =>
                {
                    foreach (var bad in Hostile(engine, state).Take(40))
                        try { engine.PerformAction(bad); } catch (RuleViolation) { refused++; }   // an InvariantViolation would escape and fail the test
                });
            }
            Check.True(refused > 1500, $"only {refused} refusals");
        });
    }
}
