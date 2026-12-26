using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// P4 coverage gaps: the Confusion coin, Asleep and Burn recovery, Special Conditions clearing on retreat and on evolve (with the ruleset flag on AND off),
/// a second Supporter being refused, a real ex card, the game driver, and card files that agree with the ids inside them.
/// </summary>
public static class StatusAndDriverCoverageTests
{
    private static World Duel(Action<Ruleset>? rules = null) =>
        new(db =>
        {
            db.Add(Mon("Hitter", "fire", 100, new() { new AttackDefinition { Id = "hit", Cost = new(), Damage = 30, Effects = new() } }));
            db.Add(new CardDefinition { Id = "FireTwo", Name = "FireTwo", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 120, Stage = PokemonStage.Stage1, EvolvesFrom = "Hitter", Types = new() { "fire" } } });
            db.Add(new CardDefinition { Id = "Boss", Name = "Boss", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Supporter, Effects = new() { E("Heal", "chooseOwn", amount: 10) } } });
            db.Add(new CardDefinition { Id = "Boss2", Name = "Boss2", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Supporter, Effects = new() { E("Heal", "chooseOwn", amount: 10) } } });
        }, null, rules);

    private static bool Has(CardInstance c, StatusCondition s) => c.StatusConditions.Contains(s);

    public static IEnumerable<(string, Action)> All()
    {
        // ------------------------------------------------------------------ Confusion
        yield return ("P4 Confused: tails on the coin - the attack fails, no damage is dealt, and the event says so", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Hitter", "active"); var foe = w.Put("p2", "Fire", "active"); w.Put("p2", "Fire", "bench");
            me.StatusConditions.Add(StatusCondition.Confused);
            w.Rng.Coins.Enqueue(false);
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(0, foe.Damage);
            Check.False(w.Log("ConfusionCheck").Single().Data is ConfusionCheck { Succeeded: true });
            Check.Eq(1, w.Log("AttackFailedConfusion").Count());
            Check.Eq(0, w.Log("DamageApplied").Count(), "no damage event at all");
            Check.True(Has(me, StatusCondition.Confused), "Confusion does not wear off by itself");
        });

        yield return ("P4 Confused: heads on the coin - the attack goes ahead normally", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Hitter", "active"); var foe = w.Put("p2", "Fire", "active"); w.Put("p2", "Fire", "bench");
            me.StatusConditions.Add(StatusCondition.Confused);
            w.Rng.Coins.Enqueue(true);
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(30, foe.Damage);
            Check.True(w.Log("ConfusionCheck").Single().Data is ConfusionCheck { Succeeded: true });
            Check.Eq(0, w.Log("AttackFailedConfusion").Count());
        });

        yield return ("P4 Confused does not stop retreating, and an unconfused attacker flips no coin", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Hitter", "active"); var bench = w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "active");
            me.StatusConditions.Add(StatusCondition.Confused);
            w.Engine.Act(new RetreatAction("p1", bench.InstanceId, new List<string>()));
            Check.True(w.P1.Active == bench);

            var w2 = Duel(); w2.Put("p1", "Hitter", "active"); w2.Put("p2", "Fire", "active"); w2.Put("p2", "Fire", "bench");
            w2.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(0, w2.Log("ConfusionCheck").Count());
        });

        // ------------------------------------------------------------------ recovery at the Checkup
        yield return ("P4 Asleep: heads at the Checkup wakes the Pokemon (and says so); tails leaves it asleep", () =>
        {
            foreach (var heads in new[] { true, false })
            {
                var w = Duel(); var me = w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
                me.StatusConditions.Add(StatusCondition.Asleep);
                w.Rng.Coins.Enqueue(heads);
                w.Engine.Act(new EndTurnAction("p1"));
                Check.Eq(!heads, Has(me, StatusCondition.Asleep), heads ? "heads wakes" : "tails stays asleep");
                Check.Eq(heads ? 1 : 0, w.Log("StatusCleared").Count(e => e.Data is StatusCleared { Status: "asleep" }));
            }
        });

        yield return ("P4 Burned: 20 damage at every Checkup, then a coin - heads cures it, tails keeps it", () =>
        {
            foreach (var heads in new[] { true, false })
            {
                var w = Duel(); var me = w.Put("p1", "Big", "active"); w.Put("p2", "Fire", "active");
                me.StatusConditions.Add(StatusCondition.Burned);
                w.Rng.Coins.Enqueue(heads);
                w.Engine.Act(new EndTurnAction("p1"));
                Check.Eq(20, me.Damage, "the Burn damage comes first, whatever the coin says");
                Check.Eq(!heads, Has(me, StatusCondition.Burned));
                Check.Eq(heads ? 1 : 0, w.Log("StatusCleared").Count(e => e.Data is StatusCleared { Status: "burned" }));
                var flip = (RecoveryCoinsFlipped)w.Log("RecoveryCoinsFlipped").Single().Data!;
                Check.Eq("p1", flip.PlayerId); Check.Eq(me.InstanceId, flip.InstanceId); Check.Eq("burned", flip.Status); Check.Seq(new[] { heads }, flip.Results); Check.Eq(heads, flip.Recovered);
            }
        });

        yield return ("P4 the recovery coin follows the ruleset: with a chance of 1 there is always recovery, and the Burn damage still lands", () =>
        {
            var w = Duel(r => r.StatusConditions.RecoveryCoinChance = 1.0);
            var me = w.Put("p1", "Big", "active"); me.StatusConditions.Add(StatusCondition.Burned); w.Put("p2", "Fire", "active");
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(20, me.Damage); Check.False(Has(me, StatusCondition.Burned));
        });

        yield return ("P4 a Poisoned and Asleep Pokemon takes the Poison damage and still gets its wake-up coin", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Big", "active"); w.Put("p2", "Fire", "active");
            me.StatusConditions.Add(StatusCondition.Poisoned); me.StatusConditions.Add(StatusCondition.Asleep);
            w.Rng.Coins.Enqueue(true);
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(10, me.Damage); Check.False(Has(me, StatusCondition.Asleep)); Check.True(Has(me, StatusCondition.Poisoned));
        });

        // Found with the mutation tool: both players' status damage is one unit of work, and the game end is settled once it is over (GameEndResolver.SettleGameEnd). So two Pokemon left with
        // nothing by the same Checkup are a draw - the first one's loss does not stop the second player's Pokemon taking its damage. (The `Status == Finished` guards inside the Checkup are
        // defensive: nothing finishes a game mid-Checkup, so the mutation tool reports them as changes that make no difference.)
        foreach (var status in new[] { StatusCondition.Poisoned, StatusCondition.Burned })
            yield return ($"P4 {status}: both players' last Pokemon Knocked Out by the same Checkup is a draw, and both took the damage", () =>
            {
                var w = Duel();
                var mine = w.Put("p1", "Frail", "active"); var theirs = w.Put("p2", "Frail", "active"); // no Bench: losing the Active loses the game
                mine.StatusConditions.Add(status); theirs.StatusConditions.Add(status);
                int hp = w.Db.Get(mine.DefinitionKey).InPlayPokemon!.Hp;
                mine.Damage = theirs.Damage = hp - 10;
                w.Engine.Act(new EndTurnAction("p1"));
                var view = w.Engine.ViewFor(null);
                Check.Eq(GameStatus.Finished, view.Status, "the Checkup left both players with no Pokemon");
                Check.True(view.WinnerId == null, "a draw: no winner");
                Check.True(w.P1.Active == null && w.P2.Active == null, "both Pokemon were Knocked Out by the Checkup damage");
            });

        // ------------------------------------------------------------------ clearing
        yield return ("P4 retreating clears every Special Condition (ruleset clearOnBench on)", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Hitter", "active"); var bench = w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "active");
            me.StatusConditions.Add(StatusCondition.Poisoned); me.StatusConditions.Add(StatusCondition.Burned); me.StatusConditions.Add(StatusCondition.Confused);
            w.Engine.Act(new RetreatAction("p1", bench.InstanceId, new List<string>()));
            Check.Eq(0, me.StatusConditions.Count, "the retreated Pokemon is clean");
            Check.Eq(0, bench.StatusConditions.Count);
            Check.True(w.P1.Bench.Contains(me));
        });

        yield return ("P4 with clearOnBench off, a retreating Pokemon keeps its conditions (the flag is honoured, not assumed)", () =>
        {
            var w = Duel(r => { r.StatusConditions.ClearOnBench = false; });
            var me = w.Put("p1", "Hitter", "active"); var bench = w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "active");
            me.StatusConditions.Add(StatusCondition.Poisoned); me.StatusConditions.Add(StatusCondition.Confused);
            w.Engine.Act(new RetreatAction("p1", bench.InstanceId, new List<string>()));
            Check.Seq(new[] { StatusCondition.Confused, StatusCondition.Poisoned }, me.StatusConditions.ToList());
        });

        yield return ("P4 being switched out by a Switch effect clears conditions too", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Hitter", "active"); var bench = w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "active");
            me.StatusConditions.Add(StatusCondition.Asleep); me.StatusConditions.Add(StatusCondition.Poisoned);
            var ctx = w.Ctx("p1", me.InstanceId, new ChoiceData { TargetInstanceId = bench.InstanceId });
            w.Run(ctx, E("Switch", "activeSelf", chooser: "controller"));
            Check.True(w.P1.Active == bench, "the switch happened");
            Check.Eq(0, me.StatusConditions.Count);
        });

        yield return ("P4 evolving clears every Special Condition (clearOnEvolve on) and keeps the damage", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
            me.Damage = 40; me.StatusConditions.Add(StatusCondition.Poisoned); me.StatusConditions.Add(StatusCondition.Asleep);
            var evo = w.Put("p1", "FireTwo", "hand");
            w.Engine.Act(new EvolvePokemonAction("p1", me.InstanceId, evo.InstanceId));
            Check.Eq(K("FireTwo"), me.DefinitionKey);
            Check.Eq(0, me.StatusConditions.Count); Check.Eq(40, me.Damage);
        });

        yield return ("P4 with clearOnEvolve off, an evolving Pokemon keeps its conditions", () =>
        {
            var w = Duel(r => r.StatusConditions.ClearOnEvolve = false);
            var me = w.Put("p1", "Hitter", "active"); w.Put("p2", "Fire", "active");
            me.StatusConditions.Add(StatusCondition.Poisoned);
            var evo = w.Put("p1", "FireTwo", "hand");
            w.Engine.Act(new EvolvePokemonAction("p1", me.InstanceId, evo.InstanceId));
            Check.True(Has(me, StatusCondition.Poisoned));
        });

        // ------------------------------------------------------------------ Supporter limit
        yield return ("P4 a second Supporter in the same turn is refused (with the reason), the first one worked, and the next turn allows one again", () =>
        {
            var w = Duel(); var me = w.Put("p1", "Hitter", "active"); me.Damage = 50; w.Put("p2", "Fire", "active");
            var first = w.Put("p1", "Boss", "hand"); var second = w.Put("p1", "Boss2", "hand");
            w.Engine.Act(new PlayTrainerAction("p1", first.InstanceId));
            Check.Eq(40, me.Damage);
            var refusal = Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", second.InstanceId)));
            Check.True(refusal.Message.Contains("upporter", StringComparison.Ordinal), refusal.Message);
            Check.Eq(40, me.Damage, "a refused action changes nothing");
            Check.True(w.P1.Hand.Contains(second), "and the card stays in hand");
            Check.Eq(1, w.Log("TrainerPlayed").Count());

            w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2"));
            w.Engine.Act(new PlayTrainerAction("p1", second.InstanceId));
            Check.Eq(30, me.Damage, "one Supporter again on the next turn");
        });

        yield return ("P4 supportersPerTurn from the ruleset is what limits it: with 2 allowed, the third is refused", () =>
        {
            var w = Duel(r => r.Turn.SupportersPerTurn = 2);
            var me = w.Put("p1", "Hitter", "active"); me.Damage = 50; w.Put("p2", "Fire", "active");
            var a = w.Put("p1", "Boss", "hand"); var b = w.Put("p1", "Boss2", "hand"); var c = w.Put("p1", "Boss", "hand");
            w.Engine.Act(new PlayTrainerAction("p1", a.InstanceId)); w.Engine.Act(new PlayTrainerAction("p1", b.InstanceId));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", c.InstanceId)));
            Check.Eq(30, me.Damage);
        });

        // ------------------------------------------------------------------ a real ex card
        yield return ("P4 real ex: Mewtwo ex is in the data as a 150-HP Psychic Basic worth 2 points", () =>
        {
            var d = TestData.All.All().Single(c => c.Name == "Mewtwo ex");
            Check.Eq(150, d.Pokemon!.Hp); Check.Eq(2, d.Pokemon.KnockoutPoints); Check.Eq(PokemonStage.Basic, d.Pokemon.Stage);
            Check.Eq(2, d.Pokemon.Attacks.Count);
            Check.Eq(150, d.Pokemon.Attacks.Single(a => a.Id == "psydrive").Damage);
        });

        yield return ("P4 real ex: Psydrive deals 150 and discards exactly 2 Psychic Energy from Mewtwo ex", () =>
        {
            var w = RealMewtwoWorld();
            var me = PutByName(w, "p1", "Mewtwo ex", "active", "psychic", "psychic", "psychic", "psychic");
            var foe = w.Put("p2", "Big", "active"); w.Put("p2", "Big", "bench");
            w.Engine.Act(new AttackAction("p1", "psydrive"));
            Check.Eq(150, foe.Damage);
            Check.Eq(2, me.AttachedEnergy.Count(e => e == "psychic"), "four Energy minus the two it discards");
            Check.Eq(0, w.P1.Points, "nothing was Knocked Out");
        });

        yield return ("P4 real ex: Knocking Out an ex gives 2 points, an ordinary Pokemon 1 - and Mewtwo ex Knocked Out gives the opponent 2", () =>
        {
            var w = RealMewtwoWorld();
            PutByName(w, "p1", "Mewtwo ex", "active", "psychic", "psychic", "colorless", "colorless");
            w.Put("p2", "Frail", "active"); w.Put("p2", "Big", "bench");
            w.Engine.Act(new AttackAction("p1", "psydrive"));
            Check.Eq(1, w.P1.Points, "Frail is worth 1");

            var w2 = RealMewtwoWorld();
            var ex = PutByName(w2, "p2", "Mewtwo ex", "active"); ex.Damage = 140; w2.Put("p2", "Big", "bench");
            w2.Put("p1", "Hitter", "active"); w2.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(2, w2.P1.Points, "an ex is worth 2");
            Check.Eq(1, w2.Log("PointAwarded").Count());
        });

        // ------------------------------------------------------------------ the driver
        yield return ("P4 GameDriver: a seed plays the same game every time, and the agents' random numbers are separate from the engine's", () =>
        {
            string Play(long seed)
            {
                var db = TestData.All; var events = new EventBus();
                var decks = Directory.GetFiles(Path.Combine(RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
                var (a, b) = (decks[(int)(seed % decks.Count)], decks[(int)((seed * 5 + 1) % decks.Count)]);
                var engine = new RulesEngine(LoadRuleset(), db, events, new Rng(seed));
                engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
                var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
                driver.Setup(); driver.Run(300);
                return string.Join("|", events.GetLog().Select(e => e.Type));
            }
            Check.Eq(Play(11), Play(11));
            Check.True(Play(11) != Play(12), "different seeds give different games");
            Check.True(GameDriver.AgentRng(5).IntRange(1000000) != new Rng(5).IntRange(1000000), "the agents do not replay the engine's own numbers");
        });

        // ------------------------------------------------------------------ data hygiene
        yield return ("P4 data: every card file name starts with the card's own id (a1-129-... holds A1-129), so ids and names cannot drift apart again", () =>
        {
            var cards = Path.Combine(RepoRoot(), "data", "cards");
            var bad = new List<string>();
            foreach (var f in Directory.GetFiles(cards, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(f));
                if (!doc.RootElement.TryGetProperty("cards", out var list)) continue;
                var ids = list.EnumerateArray().Select(c => c.GetProperty("id").GetString()!).ToList();
                var name = Path.GetFileNameWithoutExtension(f);
                if (ids.Count == 1 && !name.StartsWith(ids[0].ToLowerInvariant() + "-", StringComparison.Ordinal)) bad.Add($"{Path.GetFileName(f)} holds {ids[0]}");
            }
            Check.Eq(0, bad.Count, string.Join("; ", bad));
        });

        yield return ("P4 data: no two card files hold the same id", () =>
        {
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var dup = new List<string>();
            foreach (var f in Directory.GetFiles(Path.Combine(RepoRoot(), "data", "cards"), "*.json", SearchOption.AllDirectories))
            {
                var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(f));
                if (!doc.RootElement.TryGetProperty("cards", out var list)) continue;
                foreach (var c in list.EnumerateArray())
                {
                    var id = c.GetProperty("id").GetString()!;
                    if (!seen.TryAdd(id, Path.GetFileName(f))) dup.Add($"{id} in {seen[id]} and {Path.GetFileName(f)}");
                }
            }
            Check.Eq(0, dup.Count, string.Join("; ", dup));
        });
    }

    private static World RealMewtwoWorld() => new(db =>
    {
        db.Add(Mon("Hitter", "fire", 100, new() { new AttackDefinition { Id = "hit", Cost = new(), Damage = 30, Effects = new() } }));
        db.LoadSetFile(Path.Combine(RepoRoot(), "data", "cards", "a1_genetic_apex", "a1-129-p-mewtwo-ex.json"));
    });

    private static CardInstance PutByName(World w, string player, string name, string zone, params string[] energy)
    {
        var key = w.Db.All().Single(d => d.Name == name).Key;
        var c = new CardInstance(key, player); c.AttachedEnergy.AddRange(energy);
        var p = w.S.Player(player);
        if (zone == "active") p.Active = c; else if (zone == "bench") p.Bench.Add(c); else p.Hand.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }
}
