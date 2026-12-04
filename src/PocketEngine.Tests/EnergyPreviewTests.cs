using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The Energy Preview (ruleset <c>turn.energyPreview</c>, on in pocket-v4): each player's Energy Zone shows the type it will generate at the start of that player's next turn,
/// rolled when shown, used when the Zone generates, and the next one rolled only then. Real seeded games check the turn-by-turn sequence and, for every game, that the Energy a Zone
/// makes is always the type it last showed; scenario tables check the two cards that touch it (Porygon-Z, Rainbow Cave) and the random-draw count.
/// </summary>
public static class EnergyPreviewTests
{
    private static Ruleset Named(string id) => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", id + ".json"));

    /// <summary>pocket-v1 with the preview on (the engine tests play v1; the real v4 file is checked on its own below).</summary>
    private static Ruleset On(Action<Ruleset>? edit = null) { var r = World.LoadRuleset(); r.Turn.EnergyPreview = true; edit?.Invoke(r); return r; }

    /// <summary>The deck's own Energy types, padded to at least two so a roll has something to choose between (the baseline decks mostly declare one).</summary>
    private static List<string> TwoOrMore(DeckList deck) => deck.EnergyTypes.Concat(new[] { "fire", "water", "lightning" }).Distinct().Take(Math.Max(2, deck.EnergyTypes.Count)).ToList();

    private static (RulesEngine Engine, EventBus Bus, GameDriver Driver, List<string> TypesA, List<string> TypesB) Start(long seed, Ruleset rules, bool record = false)
    {
        var db = TestData.All;
        var decks = TestData.LoadBaselineDecks();
        var (a, b) = (decks[(int)(seed % decks.Count)], decks[(int)((seed * 5 + 1) % decks.Count)]);
        var (typesA, typesB) = (TwoOrMore(a), TwoOrMore(b));
        var bus = new EventBus();
        var engine = new RulesEngine(rules, db, bus, new Rng(seed)) { VerifyInvariants = true, RecordActions = record };
        engine.StartGame("g", new() { new("A", typesA, a.Resolve(db)), new("B", typesB, b.Resolve(db)) }, seed);
        return (engine, bus, new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" }), typesA, typesB);
    }

    private static List<GameEvent> Events(EventBus bus, params string[] types) => bus.GetLog().Where(e => types.Contains(e.Type)).ToList();
    private static string? Str(GameEvent e, string key) => e.Payload.TryGetValue(key, out var v) ? v?.ToString() : null;

    private static World Mons(Action<Ruleset>? rules = null)
    {
        var w = new World(rules: rules);
        w.Put("p1", "Fire", "active"); w.Put("p1", "Water", "bench");
        w.Put("p2", "Fire", "active");
        w.Engine.RebaselineInvariants();
        return w;
    }

    private static World CardTable(string file, Action<Ruleset>? rules = null) => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", file)), rules: rules);
    private static CardInstance Place(World w, string owner, string name, string zone, params string[] energy)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner); c.AttachedEnergy.AddRange(energy);
        var p = w.S.Player(owner);
        switch (zone) { case "active": p.Active = c; break; case "bench": p.Bench.Add(c); break; default: p.Hand.Add(c); break; }
        w.Engine.RebaselineInvariants();
        return c;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        // ------------------------------------------------------------------ the ruleset
        yield return ("Energy Preview: off by default, left out of the ruleset hash while off, and pocket-v4 is pocket-v3 plus the rule alone", () =>
        {
            Check.False(Named("pocket-v1").Turn.EnergyPreview);
            Check.False(Named("pocket-v2").Turn.EnergyPreview);
            Check.False(Named("pocket-v3").Turn.EnergyPreview);
            Check.Eq("e73a9b1e296cf20f2ed7d8534eb817ec86fb8b3feecede50bfb37a85b057e286", Named("pocket-v1").Identity.Hash, "pocket-v1's identity is the one saves were written under");
            var v3 = Named("pocket-v3"); var v4 = Named("pocket-v4");
            Check.True(v4.Turn.EnergyPreview, "pocket-v4 turns the rule on");
            Check.True(v4.Identity.Id == "pocket-v4" && v4.Identity.Hash != v3.Identity.Hash, "the rule is part of the identity once on");
            v4.Turn.EnergyPreview = false; v4.RulesetId = "pocket-v3";
            Check.Eq(v3.Identity.Hash, v4.Identity.Hash, "v4 differs from v3 in the Energy Preview alone");
            Check.Seq(new List<string>(), Named("pocket-v4").Validate());
        });

        // ------------------------------------------------------------------ setup and the first turns, in real games
        yield return ("Energy Preview: both Zones show a first type when the boards are placed, before turn 1, in turn order, from the deck's own Energy types; with the rule off nothing is shown", () =>
        {
            for (long seed = 1; seed <= 8; seed++)
            {
                var (engine, bus, driver, a, b) = Start(seed, On());
                Check.True(engine.State.Player("A").EnergyPreview == null && engine.State.Player("B").EnergyPreview == null, "nothing before the boards are placed");
                driver.Setup();
                var order = engine.State.TurnOrder;
                var shown = Events(bus, "EnergyPreviewUpdated");
                Check.Eq(2, shown.Count, "one preview each");
                Check.Seq(order.ToList(), shown.Select(e => Str(e, "playerId")!).ToList());
                Check.True(shown.All(e => Str(e, "cause") == "setup"));
                Check.True(shown[1].Seq < Events(bus, "TurnStarted")[0].Seq, "both are shown before turn 1 starts");
                Check.True(a.Contains(engine.State.Player("A").EnergyPreview!) && b.Contains(engine.State.Player("B").EnergyPreview!), "rolled from each player's own deck types");
                foreach (var viewer in new string?[] { "A", "B", null })
                    foreach (var id in new[] { "A", "B" })
                        Check.Eq(EnergyTypes.Parse(engine.State.Player(id).EnergyPreview!), engine.ViewFor(viewer).Player(id).EnergyPreview, $"{viewer ?? "host"} sees {id}'s preview");
            }
            var (off, offBus, offDriver, _, _) = Start(3, World.LoadRuleset());
            offDriver.Setup(); offDriver.Run(40);
            Check.Eq(0, Events(offBus, "EnergyPreviewUpdated").Count, "no preview events without the rule");
            Check.True(off.ViewFor("A").Player("A").EnergyPreview == null && off.State.Player("A").EnergyPreview == null && off.State.Player("B").EnergyPreview == null);
        });

        yield return ("Energy Preview: turn 1 generates nothing and leaves the first player's preview alone; turn 2 makes the second player's setup preview and rolls a new one; turn 3 makes the first player's setup preview", () =>
        {
            for (long seed = 1; seed <= 8; seed++)
            {
                var (engine, bus, driver, _, _) = Start(seed, On());
                driver.Setup();
                var (first, second) = (engine.State.TurnOrder[0], engine.State.TurnOrder[1]);
                string firstSetup = engine.State.Player(first).EnergyPreview!, secondSetup = engine.State.Player(second).EnergyPreview!;

                var turn1 = Events(bus, "TurnStarted").Single();
                Check.True(Str(turn1, "energyGenerated") == null, "turn 1 makes no Energy");
                Check.Eq(firstSetup, engine.State.Player(first).EnergyPreview!, "and the preview is as setup left it");
                Check.Eq(2, Events(bus, "EnergyPreviewUpdated").Count, "no new roll on turn 1");

                engine.PerformAction(new EndTurnAction(first));
                var turn2 = Events(bus, "TurnStarted").Last();
                Check.Eq(second, Str(turn2, "playerId"));
                Check.Eq(secondSetup, Str(turn2, "energyGenerated"), "turn 2 makes what the second player's setup preview showed");
                var after2 = Events(bus, "EnergyPreviewUpdated").Last();
                Check.True(Str(after2, "playerId") == second && Str(after2, "cause") == "generated" && after2.Seq > turn2.Seq, "a new preview is shown right after");
                Check.Eq(Str(after2, "energyType")!, engine.State.Player(second).EnergyPreview!);
                Check.Eq(firstSetup, engine.State.Player(first).EnergyPreview!, "the first player's preview is theirs: the second player's turn does not move it");

                engine.PerformAction(new EndTurnAction(second));
                var turn3 = Events(bus, "TurnStarted").Last();
                Check.Eq(first, Str(turn3, "playerId"));
                Check.Eq(firstSetup, Str(turn3, "energyGenerated"), "turn 3 makes what the first player's setup preview showed");
            }
        });

        yield return ("Energy Preview: with firstTurnGeneratesEnergy the first player's turn 1 makes the setup preview and rolls the next", () =>
        {
            var (engine, bus, driver, _, _) = Start(5, On(r => r.Turn.FirstTurnGeneratesEnergy = true));
            driver.Setup();
            var first = engine.State.TurnOrder[0];
            var setup = Events(bus, "EnergyPreviewUpdated").First(e => Str(e, "playerId") == first);
            var turn1 = Events(bus, "TurnStarted").Single();
            Check.Eq(Str(setup, "energyType"), Str(turn1, "energyGenerated"), "turn 1 makes the previewed type");
            var next = Events(bus, "EnergyPreviewUpdated").Last();
            Check.True(Str(next, "playerId") == first && Str(next, "cause") == "generated" && next.Seq > turn1.Seq, "and shows a new one");
        });

        // ------------------------------------------------------------------ the Energy a Zone makes is always the one it showed
        yield return ("Energy Preview: over whole seeded games, every Energy a Zone makes is the type it last showed (setup, each generation, Porygon-Z, Rainbow Cave), and a real game always has a preview", () =>
        {
            int generated = 0;
            for (long seed = 1; seed <= 20; seed++)
            {
                var (engine, bus, driver, _, _) = Start(seed, On());
                driver.Setup();
                driver.Interject = (n, me) =>
                {
                    if (n % 4 != 2) return null;
                    var legal = engine.GenerateLegalActions(me);
                    return legal.Count > 0 ? legal[new Rng(seed * 7919 + n).IntRange(legal.Count)] : null;
                };
                driver.Run(300);
                var shown = new Dictionary<string, string>();
                foreach (var e in bus.GetLog())
                {
                    var id = Str(e, "playerId")!;
                    switch (e.Type)
                    {
                        case "EnergyPreviewUpdated": case "NextEnergyChanged": shown[id] = Str(e, "energyType")!; break;
                        case "TurnStarted" when Str(e, "energyGenerated") != null:
                            Check.Eq(shown[id], Str(e, "energyGenerated"), $"seed {seed} event {e.Seq}: {id}'s Zone made what it had shown");
                            generated++; break;
                        case "EnergyZoneRerolled": Check.Eq(shown[id], Str(e, "energyType"), $"seed {seed} event {e.Seq}: Rainbow Cave made the previewed type"); break;
                    }
                }
                foreach (var p in engine.State.Players.Values) Check.True(p.EnergyPreview != null && shown[p.PlayerId] == p.EnergyPreview, $"seed {seed}: {p.PlayerId} ends with the preview the log last showed");
            }
            Check.True(generated > 100, $"the games generated Energy ({generated})");
        });

        // ------------------------------------------------------------------ randomness: lazy, and at the same pace as without a preview
        yield return ("Energy Preview: a generating turn makes one random pick, as without the rule, and the next-next Energy is not decided early; each player's preview is their own", () =>
        {
            var on = Mons(r => r.Turn.EnergyPreview = true);
            on.P1.EnergyPreview = "water"; on.P2.EnergyPreview = "water";
            int before = on.Rng.PickCalls;
            on.Engine.Act(new EndTurnAction("p1")); // p2's turn 4 starts and generates
            Check.Eq("water", on.P2.NextEnergy, "the Zone made the previewed type, not the scripted pick (fire)");
            Check.Eq("fire", on.P2.EnergyPreview, "and the next one was rolled then");
            Check.Eq(1, on.Rng.PickCalls - before, "exactly one pick, at that moment");
            Check.Eq("water", on.P1.EnergyPreview, "the other player's preview did not move");
            var turn = on.Log("TurnStarted").Last(); var shown = on.Log("EnergyPreviewUpdated").Single();
            Check.True(shown.Seq > turn.Seq && Str(shown, "playerId") == "p2" && Str(shown, "cause") == "generated" && Str(shown, "energyType") == "fire");

            var off = Mons();
            int offBefore = off.Rng.PickCalls;
            off.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(1, off.Rng.PickCalls - offBefore, "without the rule the Zone also made one pick on a generating turn");
            Check.True(off.P2.EnergyPreview == null && off.Log("EnergyPreviewUpdated").Count() == 0);
        });

        yield return ("Energy Preview: with energyPerTurn 2 each Energy a turn takes the preview and rolls a new one, in order", () =>
        {
            var w = Mons(r => { r.Turn.EnergyPreview = true; r.Turn.EnergyPerTurn = 2; });
            w.P2.EnergyPreview = "water";
            int before = w.Rng.PickCalls;
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("water", w.P2.NextEnergy, "the first Energy is the one shown");
            Check.Seq(new List<string> { "fire" }, w.P2.QueuedEnergy.ToList(), "the second is the first roll");
            Check.Eq("fire", w.P2.EnergyPreview, "what is left is the roll after that");
            Check.Eq(2, w.Rng.PickCalls - before, "two Energy, two picks");
        });

        // ------------------------------------------------------------------ the two cards
        yield return ("Energy Preview, Porygon-Z: the opponent's preview becomes the changed type, both players can see it, and that is what their Zone makes next; no separate override is kept", () =>
        {
            var w = CardTable("random-copy-coins.json", r => r.Turn.EnergyPreview = true);
            Place(w, "p1", "Porygon Glitch", "active"); Place(w, "p2", "Twin Claw", "active");
            w.P2.EnergyPreview = "fire";
            ((ScriptedRng)w.Rng).Ints.Enqueue(1); // the second type on the card's list (water)
            w.Engine.Act(new AttackAction("p1", "glitch")); // ends p1's turn: p2's Zone then generates
            var changed = w.Log("NextEnergyChanged").Single();
            Check.True(Str(changed, "playerId") == "p2" && Str(changed, "energyType") == "water", "reported for the opponent");
            Check.Eq("water", w.P2.NextEnergy, "p2's Zone made the changed type, not the 'fire' it had shown");
            Check.True(w.P2.NextEnergyOverride == null, "no override was kept: the preview is the next Energy");
            Check.True(changed.Seq < w.Log("TurnStarted").Last().Seq, "it was changed before the opponent's turn began");
        });

        yield return ("Energy Preview, Porygon-Z: the change is visible in the opponent's view before it is used, and a second change replaces the first", () =>
        {
            var w = CardTable("random-copy-coins.json", r => r.Turn.EnergyPreview = true);
            var pz = Place(w, "p1", "Porygon Glitch", "active"); Place(w, "p2", "Twin Claw", "active");
            w.P2.EnergyPreview = "fire";
            var ctx = w.Ctx("p1", pz.InstanceId);
            var change = w.Db.Get(pz.DefinitionKey).Pokemon!.Attacks.Single(a => a.Id == "glitch").Effects.Single(e => e.Type == "ChangeNextEnergy");
            ((ScriptedRng)w.Rng).Ints.Enqueue(1); // the second type on the card's list (water)
            w.Db.Registries.Effects.Get("ChangeNextEnergy").Execute(ctx, change);
            Check.Eq(EnergyType.Water, w.Engine.ViewFor("p1").Player("p2").EnergyPreview, "the player who changed it sees the new value");
            Check.Eq(EnergyType.Water, w.Engine.ViewFor("p2").Player("p2").EnergyPreview, "and so does its owner");
            ((ScriptedRng)w.Rng).Ints.Enqueue(0);
            w.Db.Registries.Effects.Get("ChangeNextEnergy").Execute(ctx, change);
            Check.Eq("fire", w.P2.EnergyPreview, "the later change is the one that stands");
        });

        yield return ("Energy Preview, Rainbow Cave: the discarded Energy is replaced by the previewed type and a new preview is rolled; a queued Energy moves up and leaves the preview alone; an empty Zone cannot use it", () =>
        {
            (World, CardInstance) WithCave(Action<World> setup)
            {
                var w = CardTable("stadium-effects.json", r => r.Turn.EnergyPreview = true);
                Place(w, "p1", "Leafling", "active"); Place(w, "p2", "Wavelet", "active");
                var st = Place(w, "p1", "Rainbow Cave", "hand");
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                w.Engine.Act(new PlayTrainerAction("p1", st.InstanceId));
                setup(w);
                return (w, st);
            }
            bool CanUse(World w, CardInstance st) => w.Engine.GenerateLegalActions("p1").OfType<UseAbilityAction>().Any(a => a.SourceInstanceId == st.InstanceId);

            var (w1, st1) = WithCave(w => { w.P1.NextEnergy = "fire"; w.P1.EnergyPreview = "water"; });
            int before = w1.Rng.PickCalls;
            w1.Engine.Act(new UseAbilityAction("p1", st1.InstanceId, "cave"));
            Check.Eq("water", w1.P1.NextEnergy, "the new Energy is the one that was previewed");
            Check.Eq("fire", w1.P1.EnergyPreview, "and a fresh preview was rolled");
            Check.Eq(1, w1.Rng.PickCalls - before);
            var rerolled = w1.Log("EnergyZoneRerolled").Single(); var shown = w1.Log("EnergyPreviewUpdated").Single();
            Check.True(Str(rerolled, "discarded") == "fire" && Str(rerolled, "energyType") == "water" && shown.Seq > rerolled.Seq && Str(shown, "cause") == "rainbowCave" && Str(shown, "energyType") == "fire");

            var (w2, st2) = WithCave(w => { w.P1.NextEnergy = "fire"; w.P1.QueuedEnergy.Add("water"); w.P1.EnergyPreview = "water"; });
            before = w2.Rng.PickCalls;
            w2.Engine.Act(new UseAbilityAction("p1", st2.InstanceId, "cave"));
            Check.True(w2.P1.NextEnergy == "water" && w2.P1.QueuedEnergy.Count == 0 && w2.P1.EnergyPreview == "water", "the queued Energy moved up; the preview is untouched");
            Check.Eq(0, w2.Rng.PickCalls - before);
            Check.Eq(0, w2.Log("EnergyPreviewUpdated").Count());

            var (w3, st3) = WithCave(w => { w.P1.NextEnergy = null; w.P1.EnergyPreview = "water"; });
            Check.False(CanUse(w3, st3), "no Energy in the Zone, nothing to discard");
        });

        // ------------------------------------------------------------------ the invariant, the view, saves, forks, replay, the search player
        yield return ("Energy Preview: the invariant refuses a preview without the rule, an unknown type, and a real game past setup that has none", () =>
        {
            var w = Mons();
            w.P1.EnergyPreview = "fire";
            Check.True(GameInvariants.Check(w.S, w.Db, World.LoadRuleset()).Any(p => p.Contains("Energy Preview") && p.Contains("ruleset has none")), "a preview under a ruleset without one");
            w.P1.EnergyPreview = "plasma";
            Check.True(GameInvariants.Check(w.S, w.Db, On()).Any(p => p.Contains("not an Energy type")), "an unknown type");
            w.P1.EnergyPreview = "grass"; // Porygon-Z may name a type the deck does not have: that is fine
            Check.False(GameInvariants.Check(w.S, w.Db, On()).Any(p => p.Contains("Energy Preview")), "any known type is allowed (and a scenario need not have one)");
            w.P1.EnergyPreview = null; w.S.Scenario = false;
            Check.True(GameInvariants.Check(w.S, w.Db, On()).Any(p => p.Contains("no Energy Preview")), "a real game past setup always shows one");
        });

        yield return ("Energy Preview: save and load carry both previews (and a save is refused by a ruleset without the rule); a fork has its own copy", () =>
        {
            var (engine, _, driver, _, _) = Start(11, On());
            driver.Setup(); driver.Run(60);
            var json = engine.Save();
            var loaded = new RulesEngine(On(), TestData.All, new EventBus(), new Rng(999)) { VerifyInvariants = true };
            loaded.Load(json);
            Check.Eq(json, loaded.Save(), "a loaded game saves as it was");
            foreach (var id in new[] { "A", "B" }) Check.Eq(engine.State.Player(id).EnergyPreview, loaded.State.Player(id).EnergyPreview);
            Check.True(engine.State.Player("A").EnergyPreview != null && json.Contains("EnergyPreview"), "it is in the save");
            Check.Throws<SaveIncompatibleException>(() => new RulesEngine(World.LoadRuleset(), TestData.All, new EventBus(), new Rng(1)).Load(json));

            var fork = engine.Fork();
            Check.Eq(engine.State.Player("A").EnergyPreview, fork.State.Player("A").EnergyPreview);
            fork.State.Player("A").EnergyPreview = engine.State.Player("A").EnergyPreview == "fire" ? "water" : "fire"; // (a test may write it; the engine may not)
            Check.True(fork.State.Player("A").EnergyPreview != engine.State.Player("A").EnergyPreview, "editing the copy leaves the original alone");
        });

        yield return ("Energy Preview: a game saved mid-way and loaded plays on exactly as the original, and a recorded game replays to the same end", () =>
        {
            var (engine, bus, driver, _, _) = Start(7, On(), record: true);
            driver.Setup(); driver.Run(80);
            var copy = new RulesEngine(On(), TestData.All, new EventBus(), new Rng(0)) { VerifyInvariants = true };
            copy.Load(engine.Save());
            var original = engine.Fork(); // both continue under agents with the same stream
            var (e1, e2) = (original, copy);
            var (d1, d2) = (new GameDriver(e1, TestData.All, GameDriver.AgentRng(77), new[] { "A", "B" }), new GameDriver(e2, TestData.All, GameDriver.AgentRng(77), new[] { "A", "B" }));
            d1.Run(120); d2.Run(120);
            Check.Eq(e1.Save(), e2.Save(), "same previews, same Energy, same game");
            var recording = engine.ExportRecording();
            GameReplay.Run(recording, On(), TestData.All);
            Check.True(Events(bus, "EnergyPreviewUpdated").Count > 2, "the recorded game rolled previews");
        });

        yield return ("Energy Preview: the search player's samples keep both previews as they are (they are public) and never roll them again", () =>
        {
            var (engine, _, driver, _, _) = Start(4, On());
            driver.Setup(); driver.Run(30);
            var determinizer = new Determinizer(engine, "A");
            for (int i = 0; i < 5; i++)
            {
                var sample = determinizer.Sample(new Rng(100 + i));
                foreach (var id in new[] { "A", "B" }) Check.Eq(engine.State.Player(id).EnergyPreview, sample.State.Player(id).EnergyPreview, $"sample {i}: {id}'s preview");
            }
        });

        yield return ("Energy Preview: a hidden-information twin differs from its original only in hands and decks, so both players see the same previews in each", () =>
        {
            var (engine, _, driver, _, _) = Start(9, On());
            driver.Setup(); driver.Run(30);
            var a = engine.ViewFor("A"); var b = engine.ViewFor("B");
            Check.True(a.Player("B").EnergyPreview != null && a.Player("B").EnergyPreview == b.Player("B").EnergyPreview, "the opponent's preview is public");
            Check.True(a.Player("A").EnergyPreview != null && a.Player("A").EnergyPreview == b.Player("A").EnergyPreview, "and so is your own");
        });
    }
}
