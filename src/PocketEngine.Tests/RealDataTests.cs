using System.Text.Json;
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
/// Tests against the REAL card data, ruleset, decks and HeuristicAgent - and against targeting authored as JSON, going through
/// CardDatabase / EffectTargetConverter exactly as a card author would.
/// </summary>
public static class RealDataTests
{
    /// <summary>A text file read with LF line endings, whatever the checkout did to it (git's autocrlf on Windows): generated data is LF.</summary>
    private static string ReadLf(string path) => File.ReadAllText(path).Replace("\r\n", "\n");
    private static string DataDir(string sub) => Path.Combine(World.RepoRoot(), "data", sub);

    private static string WriteTempSet(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pe-targeting-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }

    private static CardDatabase LoadJson(string json, CardDatabase? into = null)
    {
        var path = WriteTempSet(json);
        try { return (into ?? new CardDatabase()).LoadSetFile(path); }
        finally { File.Delete(path); }
    }

    private static string TrainerJson(string id, string effectsJson) =>
        "{\"setId\":\"j\",\"setVersion\":1,\"cards\":[{\"id\":\"" + id + "\",\"name\":\"" + id +
        "\",\"cardType\":\"trainer\",\"trainer\":{\"kind\":\"item\",\"effects\":[" + effectsJson + "]}}]}";

    private const string SnipeTarget = """
        {"query":{"entity":"pokemon","zone":{"location":"bench"},"owner":"opponent"},
         "selection":{"cardinality":{"mode":"exactly","value":1},"selectionMode":"choose","chooser":"controller","required":true}}
        """;

    private static (List<string> Log, string? Winner, int Steps, int Illegal) PlayRealGame(long seed, string cardsDir = "cards")
    {
        CardInstance.ResetInstanceCounterForTests();
        var cardDB = CardDatabase.FromDirectory(DataDir(cardsDir));
        var events = new EventBus(); var rng = new Rng(seed);
        var engine = new RulesEngine(World.LoadRuleset(), cardDB, events, rng) { VerifyInvariants = true, AllowScenarios = true };
        var deckA = DeckList.LoadFromFile(Path.Combine(DataDir("decks"), "pikachu-ex.json"));
        var deckB = DeckList.LoadFromFile(Path.Combine(DataDir("decks"), "mega-greninja-ex.json"));
        var state = engine.StartGameState("real", new()
        {
            new("A", deckA.EnergyTypes, deckA.Resolve(cardDB)), new("B", deckB.EnergyTypes, deckB.Resolve(cardDB)),
        }, seed, DeckRules.Standard);
        var driver = new GameDriver(engine, cardDB, GameDriver.AgentRng(seed));
        driver.Setup();
        int safety = driver.Run(600), illegal = 0; // strict: a refused agent action throws, so `illegal` stays 0 unless the test itself changes
        // There is no wall-clock field on events any more; everything - types, payloads, contextIds, order - must replay identically.
        var log = events.GetLog().Select(e => e.Type + JsonSerializer.Serialize(e.Payload)).ToList();
        return (log, state.WinnerId, safety, illegal);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("REAL Misty card: every heads attaches exactly one Water Energy to the SAME chosen Pokemon (regression: FlipCoins nested ref)", () =>
        {
            // The existing Misty test asserts only All(e => e == "water"), which is vacuously true when NOTHING was attached.
            // Here the Energy count must equal the heads count reported by the CoinsFlipped event.
            int gamesWithHeads = 0;
            for (long seed = 1; seed <= 40; seed++)
            {
                CardInstance.ResetInstanceCounterForTests();
                var db = TestData.Released;
                var events = new EventBus();
                var engine = new RulesEngine(World.LoadRuleset(), db, events, new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
                var rattata = db.All().First(d => d.Name == "Rattata").Key;
                var state = engine.StartGameState("g", new()
                {
                    new("A", new() { "water" }, new() { new(rattata, 5) }), new("B", new() { "water" }, new() { new(rattata, 5) }),
                }, seed, DeckRules.Scenario);
                var squirtle = new CardInstance(db.All().First(d => d.Name == "Squirtle").Key, "A");
                state.Player("A").Active = squirtle; state.Player("B").Active = new CardInstance(rattata, "B");
                state.Status = GameStatus.InProgress; foreach (var ps_ in state.Players.Values) ps_.SetupReady = true; state.ActivePlayerId = "A"; state.Phase = TurnPhase.Action; state.TurnNumber = 5;
                var misty = new CardInstance(db.All().First(d => d.Name == "Misty").Key, "A");
                state.Player("A").Hand.Add(misty);

                engine.Act(new PlayTrainerAction("A", misty.InstanceId));

                int heads = Convert.ToInt32(events.GetLog().First(e => e.Type == "CoinsFlipped").Payload["heads"]);
                if (heads > 0) gamesWithHeads++;
                Assert.Equal(heads, squirtle.AttachedEnergy.Count(e => e == "water"), $"seed {seed}: heads vs Water Energy attached");
            }
            Assert.True(gamesWithHeads >= 10, $"only {gamesWithHeads}/40 seeds flipped a heads - the test wouldn't be meaningful");
        });

        yield return ("REAL data: every shipped card loads through the new load-time targeting validation", () =>
        {
            var db = TestData.Released;
            Assert.True(db.All().Count >= 30, "expected the full A1 card set to load");
            int effects = 0;
            foreach (var card in db.All())
            {
                var lists = (card.Trainer?.Effects != null ? new[] { card.Trainer.Effects } : Array.Empty<List<EffectData>>())
                    .Concat(card.Pokemon?.Attacks.Select(a => a.Effects) ?? Enumerable.Empty<List<EffectData>>())
                    .Concat(card.Pokemon?.Abilities.Select(a => a.Effects) ?? Enumerable.Empty<List<EffectData>>());
                foreach (var list in lists) effects += list.Count;
            }
            Assert.True(effects >= 15, $"sanity: expected the card set's top-level effects to be validated, saw {effects}");
        });

        yield return ("REAL games (real cards, decks, HeuristicAgent): 8 seeds each replay to an identical event log, contextIds included, with no illegal actions", () =>
        {
            for (long seed = 1; seed <= 8; seed++)
            {
                var first = PlayRealGame(seed); var second = PlayRealGame(seed);
                Assert.Equal(0, first.Illegal, $"seed {seed}: GenerateLegalActions offered something PerformAction rejected");
                Assert.True(first.Winner != null, $"seed {seed}: game did not finish");
                Assert.DeepEqualJson(first.Log, second.Log, $"seed {seed}: replay diverged");
            }
        });

        yield return ("JSON: a canonical {query, selection} target loads through EffectTargetConverter and is what the engine resolves", () =>
        {
            var db = LoadJson(TrainerJson("snipe", "{\"type\":\"Damage\",\"amount\":30,\"target\":" + SnipeTarget + "}"));
            var effect = db.Get("j:snipe").Trainer!.Effects.Single();
            var spec = (QueryTarget)effect.Target!.Spec!;
            Assert.Equal("bench", spec.Query.Zone.Locations.Single());
            Assert.True(spec.Selection.Required);
            Assert.True(EffectTargets.For(effect.Target, "activeOpponent") == spec, "the parsed spec wins over the default keyword");
        });

        yield return ("JSON: `required` makes an action illegal without a target - not offered by GenerateLegalActions, rejected by PerformAction (legality parity)", () =>
        {
            var w = new World(db => LoadJson(TrainerJson("snipe", "{\"type\":\"Damage\",\"amount\":30,\"target\":" + SnipeTarget + "}"), db));
            var me = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var snipe = new CardInstance("j:snipe", "p1"); w.P1.Hand.Add(snipe);

            bool Offered() => w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == snipe.InstanceId);
            Assert.False(Offered(), "opponent has no Benched Pokemon: nothing to target");
            var e = Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", snipe.InstanceId)));
            Assert.Equal("NO_VALID_TARGET", e.Message.Length > 0 ? ((RuleViolation)e).Code : "");
            Assert.True(w.P1.Hand.Contains(snipe), "a rejected action changes nothing");

            var benched = w.Put("p2", "Water", "bench");
            Assert.True(Offered(), "now a target exists");
            w.Engine.Act(new PlayTrainerAction("p1", snipe.InstanceId));
            Assert.Equal(30, benched.Damage);
            Assert.Equal(1, w.Log("TargetsSelected").Count());
        });

        yield return ("JSON: malformed or invalid targeting is rejected AT LOAD with the card key and path, not mid-game", () =>
        {
            var badZone = Check.Throws<InvalidDataException>(() => LoadJson(TrainerJson("bad",
                """{"type":"Damage","amount":1,"target":{"query":{"entity":"pokemon","zone":{"location":"moon"}},"selection":{"cardinality":{"mode":"all"}}}}""")));
            Assert.True(badZone.Message.Contains("j:bad") && badZone.Message.Contains("unknown zone 'moon'"), badZone.Message);

            var dangling = Check.Throws<InvalidDataException>(() => LoadJson(TrainerJson("dangling",
                """{"type":"Heal","amount":10,"target":{"ref":"nope","of":"target"}}""")));
            Assert.True(dangling.Message.Contains("j:dangling") && dangling.Message.Contains("'nope'"), dangling.Message);

            var noChooser = Check.Throws<InvalidDataException>(() => LoadJson(TrainerJson("nochooser",
                """{"type":"Damage","amount":1,"target":{"query":{"entity":"pokemon","zone":{"location":"bench"}},"selection":{"cardinality":{"mode":"exactly","value":1},"selectionMode":"choose"}}}""")));
            Assert.True(noChooser.Message.Contains("requires chooser"), noChooser.Message);

            var retired = Check.Throws<JsonException>(() => LoadJson(TrainerJson("retired",
                """{"type":"Damage","amount":1,"target":{"query":{"entity":"pokemon","zone":{"location":"bench"},"controller":"self"},"selection":{"cardinality":{"mode":"all"}}}}""")));
            Assert.True(retired.Message.Contains("controller"), retired.Message);
        });

        yield return ("JSON: a two-step id/ref card (pick a Pokemon, then discard its Energy) authored as data works end to end, pausing once", () =>
        {
            var db = LoadJson(TrainerJson("drain", """
                {"type":"Heal","amount":0,"id":"who","target":"chooseOwn"},
                {"type":"EnergyDiscard","target":{"ref":"who","of":"target"},"energyType":"fire","amount":1}
                """));
            var w = new World(d => LoadJson(TrainerJson("drain", """
                {"type":"Heal","amount":0,"id":"who","target":"chooseOwn"},
                {"type":"EnergyDiscard","target":{"ref":"who","of":"target"},"energyType":"fire","amount":1}
                """), d));
            var a = w.Put("p1", "Fire", "active", "fire"); var b = w.Put("p1", "Water", "bench", "fire", "fire"); w.Put("p2", "Fire", "active");
            var card = new CardInstance("j:drain", "p1"); w.P1.Hand.Add(card);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.Equal("select", w.S.PendingChoice!.Kind);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b.InstanceId)));
            Assert.True(w.S.PendingChoice == null);
            Assert.Equal(1, b.AttachedEnergy.Count); Assert.Equal(1, a.AttachedEnergy.Count);
        });

        yield return ("EventBus.GetLogFor: a Search choice's candidates are hidden from the other player but visible to the chooser (hidden information)", () =>
        {
            var w = new World(db => db.Add(TrainerCard("Finder", E("Search", count: 1, destination: "hand", filter: new() { ["cardType"] = "pokemon" }))));
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.P1.Deck.Clear(); for (int i = 0; i < 3; i++) w.Put("p1", "Water", "deck");
            var finder = new CardInstance(K("Finder"), "p1"); w.P1.Hand.Add(finder);
            w.Engine.Act(new PlayTrainerAction("p1", finder.InstanceId));

            var mine = w.Events.GetLogFor("p1").First(e => e.Type == "ChoicePending");
            var theirs = w.Events.GetLogFor("p2").First(e => e.Type == "ChoicePending");
            Assert.True(mine.Payload.ContainsKey("options") && mine.Payload.ContainsKey("candidates"));
            Assert.False(theirs.Payload.ContainsKey("options") || theirs.Payload.ContainsKey("candidates"));
            Assert.True(theirs.Payload.ContainsKey("prompt") && theirs.Payload.ContainsKey("contextId"), "the fact of a search stays visible");
            Assert.True(w.Events.GetLog().First(e => e.Type == "ChoicePending").Payload.ContainsKey("options"), "the underlying log keeps the full event");
        });

        yield return ("JSON AttachEnergy distribution 'each' + filter: attaches to every matching Benched Pokemon, and only those (Erika-style)", () =>
        {
            var json = TrainerJson("grow", "{\"type\":\"AttachEnergy\",\"target\":\"benchSelf\",\"distribution\":\"each\",\"filter\":{\"type\":\"grass\"},\"energyType\":\"grass\",\"amount\":1,\"source\":\"energyZone\"}");
            var w = new World(db => LoadJson(json, db));
            var active = w.Put("p1", "Grass", "active"); var g1 = w.Put("p1", "Grass", "bench"); var f = w.Put("p1", "Fire", "bench"); var g2 = w.Put("p1", "Grass", "bench");
            w.Put("p2", "Fire", "active");
            var card = new CardInstance("j:grow", "p1"); w.P1.Hand.Add(card);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.True(w.S.PendingChoice == null, "'each' is never a decision");
            Assert.Equal(1, g1.AttachedEnergy.Count); Assert.Equal(1, g2.AttachedEnergy.Count);
            Assert.Equal(0, f.AttachedEnergy.Count); Assert.Equal(0, active.AttachedEnergy.Count);
            Assert.Equal(2, w.Log("EnergyAttached").Count());
        });

        yield return ("JSON AttachEnergy distribution 'playerChoice' + pool: a `distribute` choice; all units may go to ONE Pokemon; bad allocations are rejected", () =>
        {
            var json = TrainerJson("split", "{\"type\":\"AttachEnergy\",\"target\":\"benchSelf\",\"distribution\":\"playerChoice\",\"pool\":2,\"energyType\":\"fire\",\"source\":\"energyZone\"}");
            var w = new World(db => LoadJson(json, db));
            w.Put("p1", "Fire", "active"); var a = w.Put("p1", "Water", "bench"); var b = w.Put("p1", "Grass", "bench"); w.Put("p2", "Fire", "active");
            var card = new CardInstance("j:split", "p1"); w.P1.Hand.Add(card);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));

            var pending = w.S.PendingChoice!;
            Assert.Equal("distribute", pending.Kind); Assert.Equal("p1", pending.PlayerId);
            Assert.Equal(2, ((DistributeCardinality)pending.Cardinality!).Total);
            Assert.Equal(2, pending.Candidates.Count);

            // The generated legal answer (what HeuristicAgent would submit) is valid...
            foreach (var act in w.Engine.GenerateLegalActions(w.S, "p1").OfType<SubmitChoiceAction>())
                ChoiceResolver.Validate(pending, act.Response);
            // ...over-spending, under-spending and stranger targets are rejected, never coerced...
            Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(a.InstanceId), 3) }))));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(a.InstanceId), 1) }))));
            Assert.True(w.S.PendingChoice == pending, "a rejected response leaves the choice pending");
            // ...and both units onto the same Pokemon is a valid answer (impossible to express as a subset selection).
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(b.InstanceId), 2) })));
            Assert.True(w.S.PendingChoice == null);
            Assert.Equal(2, b.AttachedEnergy.Count(e => e == "fire")); Assert.Equal(0, a.AttachedEnergy.Count);
            Assert.Equal(2, w.Log("EnergyAttached").Count());
        });

        yield return ("JSON AttachEnergy distribution 'playerChoice': with a single Benched Pokemon there is nothing to decide, so the whole pool goes there without a pause", () =>
        {
            var json = TrainerJson("split", "{\"type\":\"AttachEnergy\",\"target\":\"benchSelf\",\"distribution\":\"playerChoice\",\"pool\":2,\"energyType\":\"fire\"}");
            var w = new World(db => LoadJson(json, db));
            w.Put("p1", "Fire", "active"); var only = w.Put("p1", "Water", "bench"); w.Put("p2", "Fire", "active");
            var card = new CardInstance("j:split", "p1"); w.P1.Hand.Add(card);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.True(w.S.PendingChoice == null); Assert.Equal(2, only.AttachedEnergy.Count);
        });

        yield return ("JSON: invalid `distribution` / `pool` combinations are rejected at load", () =>
        {
            string Card(string body) => TrainerJson("d", "{\"type\":\"AttachEnergy\",\"energyType\":\"fire\"," + body + "}");
            var unknown = Check.Throws<System.Text.Json.JsonException>(() => LoadJson(Card("\"target\":\"benchSelf\",\"distribution\":\"sideways\"")));
            Assert.True(unknown.Message.Contains("'sideways' is not a valid Distribution") && unknown.Message.Contains("playerChoice"), unknown.Message);
            var noPool = Check.Throws<InvalidDataException>(() => LoadJson(Card("\"target\":\"benchSelf\",\"distribution\":\"playerChoice\"")));
            Assert.True(noPool.Message.Contains("needs a non-negative `pool`"), noPool.Message);
            var poolOnEach = Check.Throws<InvalidDataException>(() => LoadJson(Card("\"target\":\"benchSelf\",\"distribution\":\"each\",\"pool\":2")));
            Assert.True(poolOnEach.Message.Contains("only applies"), poolOnEach.Message);
            var single = Check.Throws<InvalidDataException>(() => LoadJson(Card("\"target\":{\"ref\":\"x\",\"of\":\"target\"},\"distribution\":\"each\"")));
            Assert.True(single.Message.Contains("a distribution needs"), single.Message);
        });

        // ---------------------------------------------------------------- desugared card data (data/cards-desugared)

        yield return ("desugared data: the committed data/cards-desugared files are exactly what CardSetDesugarer produces from data/cards (kept in sync)", () =>
        {
            foreach (var file in Directory.GetFiles(DataDir("cards"), "*.json", SearchOption.AllDirectories))
            {
                var top = Path.GetRelativePath(DataDir("cards"), file).Split(Path.DirectorySeparatorChar)[0];
                var committed = top is CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder
                    ? Path.Combine(DataDir("cards-desugared"), top, Path.GetFileName(file)) : Path.Combine(DataDir("cards-desugared"), Path.GetFileName(file));
                Assert.True(File.Exists(committed), $"missing desugared file for {Path.GetFileName(file)}");
                Assert.Equal(CardSetDesugarer.DesugarText(File.ReadAllText(file)), ReadLf(committed), $"{Path.GetFileName(file)} is stale - rerun tools/DesugarCards");
            }
            Assert.Equal(Directory.GetFiles(DataDir("cards"), "*.json", SearchOption.AllDirectories).Length, Directory.GetFiles(DataDir("cards-desugared"), "*.json", SearchOption.AllDirectories).Length);
        });

        yield return ("desugared data: desugaring is idempotent", () =>
        {
            foreach (var file in Directory.GetFiles(DataDir("cards-desugared"), "*.json", SearchOption.AllDirectories))
            {
                var text = ReadLf(file);
                Assert.Equal(text, CardSetDesugarer.DesugarText(text), Path.GetFileName(file));
            }
        });

        yield return ("desugared data: loads and validates, and every effect target that names a Pokemon selection carries a parsed canonical spec", () =>
        {
            var db = TestData.Desugared;
            Assert.Equal(TestData.Released.All().Count, db.All().Count);
            int withSpec = 0, withoutSpec = 0;
            void Count(IEnumerable<EffectData>? list)
            {
                foreach (var e in list ?? Enumerable.Empty<EffectData>())
                {
                    if (e.Type == "ArrangeDeckTop" && e.Target != null)
                    {
                        Assert.True(e.Target.Keyword is "self" or "allOpponent", "ArrangeDeckTop keeps its deck-owner keyword");
                        continue;
                    }
                    if (e.Target != null && !e.Target.IsRef) { if (e.Target.Spec != null) withSpec++; else withoutSpec++; }
                    Count(e.OnHeads); Count(e.OnTails); Count(e.PerHeads);
                }
            }
            foreach (var card in db.All())
            {
                Count(card.Trainer?.Effects);
                foreach (var a in card.Pokemon?.Attacks ?? new()) Count(a.Effects);
                foreach (var a in card.Pokemon?.Abilities ?? new()) Count(a.Effects);
            }
            Assert.Equal(0, withoutSpec, "every non-ref Pokemon selection should have been desugared");
            Assert.True(withSpec >= 15, $"expected the shipped effects' targets to be canonical, saw {withSpec}");
        });

        yield return ("desugared data: every card loads to the same effect shape as its shorthand original (the loader's own rewrites, such as MoveEnergy 'all' expansion, apply to both)", () =>
        {
            static string Shape(IEnumerable<EffectData>? list) => string.Join(",", (list ?? Enumerable.Empty<EffectData>()).Select(e =>
                $"{e.Type}:{e.EnergyType?.ToString()}:{e.Amount}:{e.Pool}[{Shape(e.OnHeads)}|{Shape(e.OnTails)}|{Shape(e.PerHeads)}|{Shape(e.Then)}]"));
            static string Of(CardDefinition c) => string.Join(";", new[] { Shape(c.Trainer?.Effects), Shape(c.Trainer?.EndOfTurn) }
                .Concat((c.Pokemon?.Attacks ?? new()).Select(a => Shape(a.Effects))).Concat((c.Pokemon?.Abilities ?? new()).Select(a => Shape(a.Effects))));
            int compared = 0, expanded = 0;
            foreach (var card in TestData.Released.All())
            {
                var other = TestData.Desugared.Get(card.Key);
                Assert.Equal(Of(card), Of(other), $"{card.Key} {card.Name}");
                compared++;
                if (Of(card).Contains("MoveEnergy")) expanded++;
            }
            Assert.Equal(TestData.Released.All().Count, compared, "every released card was compared"); Assert.True(compared > 100, $"compared {compared} cards");
            Assert.True(expanded > 0, "at least one released card uses MoveEnergy, so the expansion is exercised");
        });

        yield return ("desugared data: 8 seeded games on the desugared cards produce a byte-identical event log to the shorthand cards (behavioural equivalence)", () =>
        {
            for (long seed = 1; seed <= 8; seed++)
            {
                var shorthand = PlayRealGame(seed, "cards");
                var canonical = PlayRealGame(seed, "cards-desugared");
                Assert.Equal(0, canonical.Illegal, $"seed {seed}: illegal actions on desugared data");
                Assert.True(canonical.Winner != null, $"seed {seed}: desugared game did not finish");
                Assert.DeepEqualJson(shorthand.Log, canonical.Log, $"seed {seed}: desugared data changed behaviour");
            }
        });

        yield return ("desugared data: REAL Misty still attaches one Water Energy per heads when authored in canonical form", () =>
        {
            for (long seed = 1; seed <= 20; seed++)
            {
                CardInstance.ResetInstanceCounterForTests();
                var db = TestData.Desugared;
                var events = new EventBus();
                var engine = new RulesEngine(World.LoadRuleset(), db, events, new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
                var rattata = db.All().First(d => d.Name == "Rattata").Key;
                var state = engine.StartGameState("g", new() { new("A", new() { "water" }, new() { new(rattata, 5) }), new("B", new() { "water" }, new() { new(rattata, 5) }) }, seed, DeckRules.Scenario);
                var squirtle = new CardInstance(db.All().First(d => d.Name == "Squirtle").Key, "A");
                state.Player("A").Active = squirtle; state.Player("B").Active = new CardInstance(rattata, "B");
                state.Status = GameStatus.InProgress; foreach (var ps_ in state.Players.Values) ps_.SetupReady = true; state.ActivePlayerId = "A"; state.Phase = TurnPhase.Action; state.TurnNumber = 5;
                var misty = new CardInstance(db.All().First(d => d.Name == "Misty").Key, "A"); state.Player("A").Hand.Add(misty);
                engine.Act(new PlayTrainerAction("A", misty.InstanceId));
                int heads = Convert.ToInt32(events.GetLog().First(e => e.Type == "CoinsFlipped").Payload["heads"]);
                Assert.Equal(heads, squirtle.AttachedEnergy.Count(e => e == "water"), $"seed {seed}");
            }
        });

        yield return ("writer: every keyword's canonical JSON round-trips through the parser to identical JSON (Parse(Write(x)) == x)", () =>
        {
            foreach (var k in new[] { "self", "activeSelf", "activeOpponent", "benchSelf", "benchOpponent", "allSelf", "allOpponent", "chooseOwn", "chooseOpponent", "chooseOwnWater", "chooseOpponentFire", "ownDeck" })
            {
                var spec = TargetSpecs.FromKeyword(k);
                var json = TargetSpecWriter.Write(spec).ToJsonString();
                var back = TargetSpecParser.Parse(JsonDocument.Parse(json).RootElement);
                Assert.Equal(json, TargetSpecWriter.Write(back).ToJsonString(), k);
            }
            var rich = (QueryTarget)TargetSpecParser.Parse(JsonDocument.Parse(
                "{\"query\":{\"entity\":\"energy\",\"zone\":{\"location\":\"attached\",\"attachedTo\":{\"resultReference\":\"who\"}},\"owner\":\"self\"," +
                "\"filters\":[{\"check\":\"type\",\"value\":[\"fire\",\"water\"],\"negate\":true}],\"relationships\":[{\"type\":\"selectedBy\",\"ref\":\"x\",\"negate\":true}]}," +
                "\"selection\":{\"cardinality\":{\"mode\":\"distribute\",\"total\":3,\"perTargetMax\":2,\"exact\":false},\"selectionMode\":\"choose\",\"chooser\":\"opponent\",\"required\":true,\"prompt\":\"p\"}}").RootElement);
            var richJson = TargetSpecWriter.Write(rich).ToJsonString();
            Assert.Equal(richJson, TargetSpecWriter.Write(TargetSpecParser.Parse(JsonDocument.Parse(richJson).RootElement)).ToJsonString());
        });

        yield return ("side targets: keyword and canonical forms agree on which PLAYER an effect acts on (Draw / Switch / team-bound modifiers)", () =>
        {
            foreach (var (keyword, expected) in new[] { ("self", "self"), ("activeSelf", "self"), ("activeOpponent", "opponent"), ("opponentActive", "opponent"), ("benchOpponent", "opponent") })
            {
                var shorthand = EffectTarget.OfKeyword(keyword);
                var canonical = new EffectTarget { Spec = TargetSpecs.FromKeyword(keyword) };
                Assert.Equal(expected, EffectTargets.SideOf(shorthand, "self"), keyword);
                Assert.Equal(expected, EffectTargets.SideOf(canonical, "self"), keyword + " (canonical)");
            }
            Assert.Equal("self", EffectTargets.SideOf(null, "self"));
        });
    }
}
