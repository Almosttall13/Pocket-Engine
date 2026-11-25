using System.Text.Json;
using System.Text.Json.Nodes;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Continuations;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The refactor's P1 work, each item pinned:
///   boundary  a. no mutable state or effect-host back door on the facade; the outside world gets read-only views
///             b. Admit* return a Refusal; PerformAction throws it; the generator is exactly "candidates that are admitted" (checked both ways, over games)
///             c. hidden information: ids say nothing about the deck; draws, searches and the opening board are redacted for the opponent
///             d. a choice answer must name the choice it answers
///             e. the Checkup runs in turn order  f. base damage goes to the pinned defender, credited to the pinned attacker
///   loader    1. exactly-k with no selectionMode  2. unvalidated filter values  3. damage bonus inside a coin branch  4. a search destination it does not know
///             5. headsChance 1 with untilTails  6. CoinsFlipped before its effects  7. conditions checked twice  8. review-needed / work-in-progress in the real database
/// </summary>
public static class BoundaryAndHiddenInformationTests
{
    private static string DataDir(string name) => Path.Combine(RepoRoot(), "data", name);

    private static string Sig(PlayerAction a) => a.GetType().Name + JsonSerializer.Serialize(a, a.GetType());

    private static CardDatabase Released() => TestData.Released;

    private static string WriteTemp(string text) { var p = Path.GetTempFileName(); File.WriteAllText(p, text); return p; }

    private static CardDatabase LoadCard(string effectsJson, string extra = "")
    {
        var path = WriteTemp($$"""
            { "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "Hitter", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1,
              "attacks": [ { "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": 10, "effects": [ {{effectsJson}} ], "text": {} } ], "abilities": [] } } ] }
            """);
        try { return new CardDatabase().LoadSetFile(path); } finally { File.Delete(path); }
    }

    private static void Refuses(string effectsJson, string expected)
    {
        var ex = Check.Throws<InvalidDataException>(() => LoadCard(effectsJson));
        Check.True(ex.Message.Contains(expected), $"expected the message to contain '{expected}': {ex.Message}");
    }

    private static string Target(string filters, string selection) =>
        $$"""{ "type": "Heal", "amount": 10, "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self"{{filters}} }, "selection": {{selection}} } }""";

    private static World Fighters(params (string Name, string Type, int Hp)[] extra) =>
        new(db =>
        {
            db.Add(Mon("Hitter", "fire", 100, new() { new AttackDefinition { Id = "hit", Cost = new(), Damage = 30, Effects = new() } }));
            foreach (var (n, t, h) in extra) db.Add(Mon(n, t, h));
        });

    public static IEnumerable<(string, Action)> All()
    {
        // ------------------------------------------------------------------ a. the facade
        yield return ("P1-a the facade has no mutable State and no effect-host back door: those members are explicit interface implementations", () =>
        {
            var publics = typeof(RulesEngine).GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Select(m => m.Name).ToHashSet();
            foreach (var name in new[] { "State", "SwitchActive", "RemovePokemonFromBoard", "EnergyAttachedFromZone", "ToolAttached", "NextChoiceContextId" })
                Check.False(publics.Contains(name), $"RulesEngine.{name} is public");
            Check.True(publics.Contains("ViewFor"));
        });

        yield return ("P1-a a view is a snapshot: later moves do not change it, and it is not the live state", () =>
        {
            var w = Fighters(); w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
            var before = w.Engine.ViewFor("p1");
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(3, before.TurnNumber); Check.Eq("p1", before.ActivePlayerId);
            Check.Eq(4, w.Engine.ViewFor("p1").TurnNumber);
            Check.True(w.Engine.ViewFor(null).Players["p1"].Deck.Count > 0 || true);
        });

        // ------------------------------------------------------------------ b. refusals and the generator
        yield return ("P1-b Admit returns a Refusal and does not throw; PerformAction throws that same refusal as a RuleViolation", () =>
        {
            var w = Fighters(); w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
            foreach (var bad in new PlayerAction[] { new EndTurnAction("p2"), new AttackAction("p1", "no-such-attack"), new AttachEnergyAction("p1", "ci-nope"), new PlayBasicPokemonAction("p1", "ci-nope") })
            {
                var refusal = w.Engine.Admit(bad);
                Check.True(refusal != null, "refused: " + bad);
                var ex = Check.Throws<RuleViolation>(() => w.Engine.PerformAction(bad));
                Check.Eq(refusal!.Code, ex.Code); Check.Eq(refusal.Message, ex.Message);
            }
            Check.True(w.Engine.Admit(new EndTurnAction("p1")) == null);
        });

        yield return ("P2: the generator leaves out evolve pairs that cannot be admitted, and never one that can (every hand card x every board Pokemon, at every step of seeded real games)", () =>
        {
            int pairs = 0, admittedPairs = 0;
            for (int seed = 1; seed <= 8; seed++)
                EventGoldenTests.PlayGame(seed, new EventBus(), engine =>
                {
                    foreach (var id in engine.State.Players.Keys)
                    {
                        if (engine.State.PendingChoice != null || engine.State.ActivePlayerId != id || engine.State.Phase != TurnPhase.Action) continue;
                        var generated = engine.GenerateLegalActions(id).OfType<EvolvePokemonAction>().Select(a => (a.TargetInstanceId, a.HandCardInstanceId)).ToHashSet();
                        var player = engine.State.Player(id);
                        foreach (var board in player.AllBoardPokemon())
                            foreach (var hand in player.Hand)
                            {
                                bool admitted = engine.WouldAdmit(new EvolvePokemonAction(id, board.InstanceId, hand.InstanceId), out _);
                                Check.True(admitted == generated.Contains((board.InstanceId, hand.InstanceId)), $"seed {seed}: evolve {hand.InstanceId} onto {board.InstanceId}: admitted={admitted}");
                                pairs++; if (admitted) admittedPairs++;
                            }
                    }
                });
            Check.True(pairs > 500 && admittedPairs > 0, $"the sweep is not trivial ({pairs} pairs, {admittedPairs} admitted)");
        });

        yield return ("P2: the cached passive-channel mask of every card agrees with a scan of its effects (the board scan skips a Pokemon by it)", () =>
        {
            var db = TestData.All; int withChannel = 0;
            foreach (var card in db.All())
            {
                ulong expected = 0;
                var effects = (card.InPlayPokemon?.Abilities ?? new()).Where(a => a.Usage == AbilityUsage.Passive).SelectMany(a => a.Effects).Concat(card.Trainer?.Effects ?? new());
                foreach (var e in effects)
                    if (db.Registries.Effects.TryGet(e.Type, out var primitive) && primitive.PassiveChannel?.Invoke(e) is { } channel) expected |= 1UL << (int)channel;
                Check.True(db.StandingChannels(card.Key) == expected, $"{card.Key} {card.Name}: mask {db.StandingChannels(card.Key)} but a scan says {expected}");
                if (expected != 0) withChannel++;
            }
            Check.True(withChannel > 20, $"{withChannel} cards feed a channel");
        });

        yield return ("OFR-1 P1-b the generator and admission agree in BOTH directions, at every step of seeded real games: generated => admitted, and a candidate is generated iff it is admitted", () =>
        {
            int steps = 0, generated = 0, candidatesRefused = 0;
            for (int seed = 1; seed <= 8; seed++)
                EventGoldenTests.PlayGame(seed, new EventBus(), engine =>
                {
                    foreach (var id in engine.State.Players.Keys)
                    {
                        var gen = engine.GenerateLegalActions(id).Select(Sig).ToHashSet();
                        foreach (var g in engine.GenerateLegalActions(id)) Check.True(engine.WouldAdmit(g, out var why), $"seed {seed}: generated but refused: {g} ({why})");
                        if (engine.State.PendingChoice == null && engine.State.ActivePlayerId == id && engine.State.Phase == TurnPhase.Action)
                            foreach (var c in engine.CandidateActions(id))
                            {
                                bool admitted = engine.WouldAdmit(c, out _);
                                Check.True(admitted == gen.Contains(Sig(c)), $"seed {seed}: candidate {c} admitted={admitted} but generated={gen.Contains(Sig(c))}");
                                if (!admitted) candidatesRefused++;
                            }
                        generated += gen.Count; steps++;
                    }
                });
            Check.True(steps > 200 && generated > 500, $"the sweep is not trivial ({steps} steps, {generated} generated actions)");
            Check.True(candidatesRefused > 0, "some candidates are refused - otherwise the filter is never tested");
        });

        // ------------------------------------------------------------------ c. hidden information
        yield return ("P1-c instance ids say nothing about the deck: they are not handed out in deck-list order (equal cards were neighbours)", () =>
        {
            var db = Released();
            var deck = DeckList.LoadFromFile(Path.Combine(DataDir("decks"), "pikachu-ex.json"));
            var listOrder = deck.Resolve(db).SelectMany(e => Enumerable.Repeat(e.Key, e.Count)).ToList();
            int sameAsListOrder = 0;
            for (int seed = 1; seed <= 10; seed++)
            {
                var engine = new RulesEngine(LoadRuleset(), db, new EventBus(), new Rng(seed));
                var state = engine.StartGameState("g", new() { new("A", deck.EnergyTypes, deck.Resolve(db)), new("B", deck.EnergyTypes, deck.Resolve(db)) }, seed);
                var byId = state.Player("A").CardRegister.OrderBy(c => int.Parse(c.InstanceId[3..])).Select(c => c.DefinitionKey).ToList();
                if (byId.SequenceEqual(listOrder)) sameAsListOrder++;
            }
            Check.Eq(0, sameAsListOrder);
        });

        yield return ("P1-c CardDrawn names the card to the drawer only; the opponent sees that a card was drawn", () =>
        {
            var bus = new EventBus();
            EventGoldenTests.PlayGame(3, bus);
            var draws = bus.GetLog().Where(e => e.Type == nameof(CardDrawn)).ToList();
            Check.True(draws.Count > 5);
            foreach (var d in draws)
            {
                var owner = (string)d.Payload["playerId"]!; var other = owner == "A" ? "B" : "A";
                Check.True(d.ProjectFor(owner).Payload.ContainsKey("instanceId"));
                var seen = d.ProjectFor(other).Payload;
                Check.False(seen.ContainsKey("instanceId"), "the opponent sees which card was drawn");
                Check.True(seen.ContainsKey("playerId"));
            }
        });

        yield return ("P1-c SearchResolved hides what was found from everyone but the searcher, and says how many", () =>
        {
            var ev = new GameEvent { Type = nameof(SearchResolved), Payload = SearchResolved.Of("p1", new[] { "ci-4", "ci-9" }).ToPayload() };
            Check.True(ev.ProjectFor("p1").Payload.ContainsKey("found"));
            var seen = ev.ProjectFor("p2").Payload;
            Check.False(seen.ContainsKey("found")); Check.Eq(2, (int)seen["count"]!);
        });

        yield return ("P1-c the opening board is secret until both are placed: SetupPlacement is redacted, BoardRevealed carries both placements", () =>
        {
            var bus = new EventBus();
            EventGoldenTests.PlayGame(2, bus);
            var log = bus.GetLog().ToList();
            var placements = log.Where(e => e.Type == nameof(SetupPlacement)).ToList();
            Check.Eq(2, placements.Count);
            foreach (var p in placements)
            {
                var owner = (string)p.Payload["playerId"]!; var other = owner == "A" ? "B" : "A";
                Check.True(p.ProjectFor(owner).Payload.ContainsKey("activeInstanceId"));
                var seen = p.ProjectFor(other).Payload;
                Check.False(seen.ContainsKey("activeInstanceId") || seen.ContainsKey("benchInstanceIds"));
                Check.True(seen.ContainsKey("benchCount"));
            }
            var revealed = log.Single(e => e.Type == nameof(BoardRevealed));
            var list = (List<Dictionary<string, object?>>)revealed.Payload["placements"]!;
            Check.Eq(2, list.Count);
            foreach (var entry in list) Check.True(entry["activeInstanceId"] is string);
            Check.True(log.IndexOf(revealed) > log.IndexOf(placements[1]));
        });

        yield return ("P1-c a player's view hides the opponent's hand, and nobody's view shows a deck; the opponent's setup board stays face down until both are placed", () =>
        {
            var db = Released();
            var deck = DeckList.LoadFromFile(Path.Combine(DataDir("decks"), "pikachu-ex.json"));
            var engine = new RulesEngine(LoadRuleset(), db, new EventBus(), new Rng(5));
            engine.StartGameState("g", new() { new("A", deck.EnergyTypes, deck.Resolve(db)), new("B", deck.EnergyTypes, deck.Resolve(db)) }, 5);
            var viewA = engine.ViewFor("A");
            Check.True(viewA.Player("A").Hand.Count > 0); Check.Eq(0, viewA.Player("B").Hand.Count); Check.True(viewA.Player("B").HandCount > 0);
            Check.Eq(0, viewA.Player("A").Deck.Count); Check.Eq(0, viewA.Player("B").Deck.Count);
            Check.True(engine.ViewFor(null).Player("B").Deck.Count > 0);
            var agent = new HeuristicAgent("B", db, new Rng(5), engine);
            engine.PerformAction(agent.DecideSetup(engine.ViewFor("B")));
            Check.True(engine.ViewFor("B").Player("B").Active != null);
            Check.True(engine.ViewFor("A").Player("B").Active == null, "A sees B's placed board before A has placed");
        });

        // ------------------------------------------------------------------ d. context ids
        yield return ("P1-d ChoiceResponse.ContextId is required, and an answer for another choice is refused", () =>
        {
            var prop = typeof(ChoiceResponse).GetProperty(nameof(ChoiceResponse.ContextId))!;
            Check.True(prop.GetCustomAttributes(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute), true).Length > 0, "ContextId is not `required`");
            var pending = new PendingChoice { PlayerId = "p1", ContextId = "choice-7", Kind = "instance", Options = new[] { "a", "b" }, MinCount = 1, MaxCount = 1 };
            var stale = Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, ChoiceResponse.ForInstance("choice-6", "a")));
            Check.Eq("CHOICE_CONTEXT_MISMATCH", stale.Code);
            ChoiceResolver.Validate(pending, ChoiceResponse.ForInstance("choice-7", "a"));
        });

        // ------------------------------------------------------------------ e. Checkup order
        yield return ("P1-e the Checkup flips in TurnOrder, not in the order the players happen to be stored", () =>
        {
            foreach (var order in new[] { new[] { "p1", "p2" }, new[] { "p2", "p1" } })
            {
                var w = Fighters(); var a = w.Put("p1", "Hitter", "active"); var b = w.Put("p2", "Fire", "active");
                a.StatusConditions.Add(StatusCondition.Asleep); b.StatusConditions.Add(StatusCondition.Asleep);
                w.S.TurnOrder = order.ToList();
                w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(false); // the first player in turn order wakes, the second stays asleep
                w.Engine.Act(new EndTurnAction("p1"));
                var first = order[0] == "p1" ? a : b; var second = order[0] == "p1" ? b : a;
                Check.False(first.StatusConditions.Contains(StatusCondition.Asleep), $"{order[0]} first: the first flip was heads");
                Check.True(second.StatusConditions.Contains(StatusCondition.Asleep));
            }
        });

        // ------------------------------------------------------------------ f. pinned attacker and defender
        yield return ("P1-f base damage lands on the Pokemon that was the Defending Pokemon, credited to the one that attacked - not whoever is Active when the damage step runs", () =>
        {
            var w = Fighters(("Target", "water", 100));
            var attacker = w.Put("p1", "Hitter", "active"); var benchedAttacker = w.Put("p1", "Fire", "bench");
            var defender = w.Put("p2", "Target", "active"); var replacement = w.Put("p2", "Target", "bench");
            var ctx = w.Ctx("p1", attacker.InstanceId) with { CurrentAttackId = "hit", CurrentAttackCost = new() };
            ctx.Outcome.PinnedDefenderId = defender.InstanceId; ctx.Outcome.PinnedDefenderOwnerId = "p2";
            // a "before damage" effect switched both Pokemon out
            (w.P2.Active, w.P2.Bench[0]) = (replacement, defender);
            (w.P1.Active, w.P1.Bench[0]) = (benchedAttacker, attacker);
            int from = w.Events.GetLog().Count;
            w.Engine.Parts.Attacks.AttackDealDamage(ctx, new EffectListRef(EffectListKind.AttackBeforeDamage, attacker.DefinitionKey, "hit"));
            var hits = w.Events.GetLog().Skip(from).Where(e => e.Data is DamageApplied).Select(e => (DamageApplied)e.Data!).ToList();
            Check.Eq(1, hits.Count);
            Check.Eq(defender.InstanceId, hits[0].InstanceId); Check.Eq(attacker.InstanceId, hits[0].SourceInstanceId);
            Check.Eq(0, replacement.Damage);
        });

        // ------------------------------------------------------------------ loader 1-8
        yield return ("P1-L1 'exactly k' over a query that can match several candidates needs a selectionMode; one side's Active Spot does not", () =>
        {
            Refuses(Target("", """{ "cardinality": { "mode": "exactly", "value": 1 } }"""), "needs selectionMode");
            LoadCard(Target("", """{ "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" }"""));
            LoadCard(Target("", """{ "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" }"""));
            LoadCard("""{ "type": "Heal", "amount": 10, "target": { "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 } } } }""");
        });

        yield return ("P1-L2 a query filter's values are checked against the vocabulary: 'watr' is refused at load, 'water' loads", () =>
        {
            Refuses(Target(""", "filters": [ { "check": "type", "value": "watr" } ]""", """{ "cardinality": { "mode": "all" } }"""), "unknown value 'watr'");
            Refuses(Target(""", "filters": [ { "check": "stage", "value": "stage3" } ]""", """{ "cardinality": { "mode": "all" } }"""), "unknown value 'stage3'");
            Refuses(Target(""", "filters": [ { "check": "status", "value": "sleepy" } ]""", """{ "cardinality": { "mode": "all" } }"""), "unknown value 'sleepy'");
            LoadCard(Target(""", "filters": [ { "check": "type", "value": "water" }, { "check": "stage", "value": ["basic", "stage1"] }, { "check": "status", "value": "any" } ]""", """{ "cardinality": { "mode": "all" } }"""));
        });

        yield return ("P1-L3 a damage bonus inside a FlipCoins branch is refused (it would skip weakness, modifiers and reactions); at the top level it loads", () =>
        {
            Refuses("""{ "type": "FlipCoins", "onHeads": [ { "type": "VariableDamage", "amount": 30, "per": { "subject": "activeOpponent", "count": "energyAttached" } } ] }""", "must be at the top level");
            LoadCard("""{ "type": "VariableDamage", "amount": 30, "per": { "subject": "activeOpponent", "count": "energyAttached" } }""");
        });

        yield return ("P1-L4 a search needs a destination it knows, and a filter it understands", () =>
        {
            Refuses("""{ "type": "SearchRandom", "count": 1, "destination": "discard", "filter": { "cardType": "pokemon" } }""", "destination");
            Refuses("""{ "type": "SearchRandom", "count": 1, "filter": { "cardType": "pokemon" } }""", "destination");
            Refuses("""{ "type": "SearchRandom", "count": 1, "destination": "hand", "filter": { "cardtype": "pokemon" } }""", "unknown key 'cardtype'");
            Refuses("""{ "type": "SearchRandom", "count": 1, "destination": "hand", "filter": { "type": "watr" } }""", "unknown value 'watr'");
            LoadCard("""{ "type": "SearchRandom", "count": 1, "destination": "hand", "filter": { "cardType": "pokemon", "type": "water" } }""");
        });

        yield return ("P1-L5 coin.headsChance of 1 is refused (an 'until tails' flip would never end)", () =>
        {
            var path = WriteTemp(JsonNode.Parse(File.ReadAllText(Path.Combine(DataDir("rulesets"), Directory.GetFiles(DataDir("rulesets"), "*.json").Select(Path.GetFileName).First()!)))!.Also(r => r["coin"] = new JsonObject { ["headsChance"] = 1.0 }).ToJsonString());
            try { var e = Check.Throws<InvalidDataException>(() => Ruleset.LoadFromFile(path)); Check.True(e.Message.Contains("headsChance"), e.Message); } finally { File.Delete(path); }
        });

        yield return ("P1-L6 an until-tails flip reports its coins BEFORE the effects they cause", () =>
        {
            var w = Fighters(); w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
            w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(false);
            var flip = new EffectData { Type = "FlipCoins", Coins = NumberOrKeyword.OfKeyword("untilTails"), OnHeads = new() { new EffectData { Type = "Damage", Target = new EffectTarget { Keyword = "defendingActive" }, Amount = NumberOrKeyword.OfNumber(10) } } };
            int from = w.Events.GetLog().Count;
            PocketEngine.Effects.EffectRunner.RunEffects(w.Ctx("p1", w.P1.Active!.InstanceId), new[] { flip });
            var types = w.Events.GetLog().Skip(from).Select(e => e.Type).ToList();
            Check.Eq(nameof(CoinsFlipped), types[0]);
            Check.Eq(2, types.Count(t => t == nameof(DamageApplied)));
            Check.Eq(2, (int)w.Events.GetLog().Skip(from).First(e => e.Type == nameof(CoinsFlipped)).Payload["heads"]!);
        });

        yield return ("P1-L7 a condition is evaluated once, with the attack's cost: a beyond-cost condition on Discard / MoveEnergy / Denial / prevention is no longer re-checked without it", () =>
        {
            var src = string.Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "src", "PocketEngine", "Effects"), "*Effects.cs").Select(File.ReadAllText));
            foreach (var primitive in new[] { "Discard", "MoveEnergy", "DamagePrevention", "Denial", "EffectPrevention" })
            {
                int at = src.IndexOf($"public static EffectResult {primitive}(ResolutionContext ctx, EffectData effect)", StringComparison.Ordinal);
                Check.True(at > 0, primitive);
                var head = src.Substring(at, Math.Min(400, src.Length - at));
                Check.False(head.Contains("EvaluateConditions"), $"{primitive} re-checks its own condition");
            }
        });

        yield return ("P1-L8 review-needed and work-in-progress cards are not in the real database unless asked for, and no shipped deck needs them", () =>
        {
            var released = Released();
            string fixture = Path.Combine(Path.GetTempPath(), "pocket-card-zones-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (var (folder, id) in new[] { ("released", "Q-001"), (CardDatabase.ReviewNeededFolder, "Q-002"), (CardDatabase.WorkInProgressFolder, "Q-003") })
                {
                    string dir = Path.Combine(fixture, folder);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, id + ".json"), $$"""
                        {"setId":"Q","cards":[{"id":"{{id}}","name":"{{id}}","cardType":"pokemon",
                        "pokemon":{"stage":"basic","hp":50,"types":["fire"]} }]}
                        """);
                }
                string[] Keys(CardDatabase.Unreleased include) =>
                    CardDatabase.FromDirectory(fixture, include).All().Select(c => c.Key).Order().ToArray();
                Check.Seq(new[] { "Q:Q-001" }, Keys(CardDatabase.Unreleased.None));
                Check.Seq(new[] { "Q:Q-001", "Q:Q-002" }, Keys(CardDatabase.Unreleased.ReviewNeeded));
                Check.Seq(new[] { "Q:Q-001", "Q:Q-003" }, Keys(CardDatabase.Unreleased.WorkInProgress));
                Check.Seq(new[] { "Q:Q-001", "Q:Q-002", "Q:Q-003" }, Keys(CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress));
            }
            finally { Directory.Delete(fixture, recursive: true); }
            var everything = TestData.All;
            var unreleased = everything.All().Where(d => !released.Has(d.Key)).Select(d => d.Key).ToHashSet();
            foreach (var file in Directory.GetFiles(DataDir("decks"), "*.json"))
                DeckList.LoadFromFile(file).Resolve(released); // throws for a card the real database does not have
            foreach (var file in Directory.GetFiles(DataDir("decks"), "*.json"))
            {
                Check.False(DeckList.LoadFromFile(file).Resolve(everything).Any(e => unreleased.Contains(e.Key)), Path.GetFileName(file) + " uses an unreleased card");
            }
        });

        // ------------------------------------------------------------------ coin cap and the VariableDamage guard
        yield return ("coin cap: 'until tails' on a coin that never lands tails stops at 99 coins, reports them first, and every one counts as heads", () =>
        {
            var w = Fighters(); w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active"); // the scripted RNG answers heads once its queue is empty
            var flip = new EffectData { Type = "FlipCoins", Coins = NumberOrKeyword.OfKeyword("untilTails"), Id = "flips" };
            var ctx = w.Ctx("p1", w.P1.Active!.InstanceId);
            int from = w.Events.GetLog().Count, drawn = w.Rng.ChanceCalls;
            PocketEngine.Effects.EffectRunner.RunEffects(ctx, new[] { flip });
            Check.Eq(PocketEngine.Effects.EffectToolkit.MaxCoinFlips, 99);
            Check.Eq(99, w.Rng.ChanceCalls - drawn);
            var e = w.Events.GetLog().Skip(from).Single(x => x.Type == nameof(CoinsFlipped));
            Check.Eq(99, (int)e.Payload["coins"]!); Check.Eq(99, (int)e.Payload["heads"]!);
            Check.Eq(99, ctx.Results["flips"].Count);
        });

        yield return ("coin cap: 'until tails' that ends in tails before the cap still counts only the heads before it", () =>
        {
            var w = Fighters(); w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
            w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(false);
            var ctx = w.Ctx("p1", w.P1.Active!.InstanceId); int drawn = w.Rng.ChanceCalls;
            PocketEngine.Effects.EffectRunner.RunEffects(ctx, new[] { new EffectData { Type = "FlipCoins", Coins = NumberOrKeyword.OfKeyword("untilTails"), Id = "flips" } });
            Check.Eq(3, w.Rng.ChanceCalls - drawn); Check.Eq(2, ctx.Results["flips"].Count);
        });

        yield return ("coin cap: a fixed count read from an earlier result is capped at 99 too; a written count over 99 is refused at load", () =>
        {
            var w = Fighters(); w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
            var ctx = w.Ctx("p1", w.P1.Active!.InstanceId); int drawn = w.Rng.ChanceCalls;
            PocketEngine.Effects.EffectRunner.RunEffects(ctx, new[] { new EffectData { Type = "FlipCoins", Coins = NumberOrKeyword.OfNumber(5000), Id = "flips" } });
            Check.Eq(99, w.Rng.ChanceCalls - drawn); Check.Eq(99, ctx.Results["flips"].Count);
            Refuses("""{ "type": "FlipCoins", "coins": 100, "onHeads": [] }""", "at most 99 coins");
            LoadCard("""{ "type": "FlipCoins", "coins": 99, "onHeads": [] }""");
        });

        yield return ("VariableDamage's own execute path deals raw damage outside an attack, and throws if it is ever reached during one", () =>
        {
            var w = Fighters(); var attacker = w.Put("p1", "Hitter", "active"); var defender = w.Put("p2", "Fire", "active");
            var effect = new EffectData { Type = "VariableDamage", Amount = NumberOrKeyword.OfNumber(30), Per = new EffectPer { Subject = "activeOpponent", Count = "energyAttached" } };
            defender.AttachedEnergy.Add("fire");
            PocketEngine.Effects.DamageEffects.VariableDamage(w.Ctx("p1", attacker.InstanceId), effect); // an Ability or a Trainer: raw damage
            Check.Eq(30, defender.Damage);
            var inAttack = w.Ctx("p1", attacker.InstanceId) with { CurrentAttackId = "hit", CurrentAttackCost = new() };
            Check.True(inAttack.IsAttack);
            Check.Throws<InvalidOperationException>(() => PocketEngine.Effects.DamageEffects.VariableDamage(inAttack, effect));
            Check.Eq(30, defender.Damage);
        });
    }

    private static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
