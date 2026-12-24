using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The refactor's P0 bugs, each pinned by the situation that exposed it:
///   1. a knockout inside a FlipCoins branch (Pinsir) faulted the engine; Pinsir itself dealt 50 once, not 50 per heads
///   2. the Checkup hit a Pokemon that was already in the discard pile; a Pokemon leaving play kept its damage, conditions and tags
///   3. an unrecognised target object silently became the effect's default target
///   4. evolvesFrom links that match no card (typos, missing cards) made evolutions that could never be played
///   5. the desugarer wrote the platform's line endings
/// </summary>
public static class EngineFaultRegressionTests
{
    private static string CardsDir => Path.Combine(RepoRoot(), "data", "cards");

    /// <summary>A world that also has every real card loaded (keys like "A1:A1-026"), looked up by name.</summary>
    private static (World W, Func<string, string> Key) RealWorld()
    {
        var w = new World(db => { foreach (var f in Directory.GetFiles(CardsDir, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)) db.LoadSetFile(f); });
        return (w, name => w.Db.All().Where(d => d.Name == name).OrderBy(d => d.Key, StringComparer.Ordinal).First().Key); // several prints of one name (Vaporeon, Celebi) share it: the first key is as good as any
    }

    private static CardInstance PutReal(World w, string player, string key, string zone, params string[] energy)
    {
        var p = w.S.Player(player);
        var c = new CardInstance(key, player); c.AttachedEnergy.AddRange(energy);
        if (zone == "active") p.Active = c; else if (zone == "bench") p.Bench.Add(c); else if (zone == "hand") p.Hand.Add(c); else throw new ArgumentException(zone);
        w.Engine.RebaselineInvariants();
        return c;
    }

    private static string Types(World w, int from) => string.Join(" ", w.Events.GetLog().Skip(from).Select(e => e.Type));
    private static int Count(World w, int from, string type) => w.Events.GetLog().Skip(from).Count(e => e.Type == type);

    private static EffectData Flip(int coins, List<EffectData>? onHeads = null, List<EffectData>? perHeads = null) =>
        new() { Type = "FlipCoins", Coins = NumberOrKeyword.OfNumber(coins), OnHeads = onHeads, PerHeads = perHeads };
    private static EffectData Hit(int amount) => E("Damage", "defendingActive", amount: amount);
    private static AttackDefinition Atk(string id, params EffectData[] effects) => new() { Id = id, Cost = new(), Damage = null, Effects = effects.ToList() };

    private static string WriteTemp(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"p0-{Guid.NewGuid():N}.json"); File.WriteAllText(path, json); return path;
    }

    private static CardDatabase LoadJsonCards(string cardsJson)
    {
        var path = WriteTemp($$"""{ "setId": "x", "setVersion": 1, "cards": [ {{cardsJson}} ] }""");
        try { return new CardDatabase().LoadSetFile(path); } finally { File.Delete(path); }
    }

    private static string AttackWithTarget(string targetJson) => $$"""
        { "id": "X-1", "name": "Hitter", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1,
          "attacks": [ { "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": null,
                         "effects": [ { "type": "Damage", "target": {{targetJson}}, "amount": 30 } ], "text": {} } ], "abilities": [] } }
        """;

    public static IEnumerable<(string, Action)> All()
    {
        // ------------------------------------------------------------------ 1. a knockout inside a coin branch
        yield return ("P0-1 a knockout inside a FlipCoins branch: the promotion is asked after the effect, the engine does not fault, the turn then passes", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", Flip(1, onHeads: new() { Hit(999) })) })));
            w.Put("p1", "Biter", "active"); w.Put("p2", "Frail", "active"); var b1 = w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "bite")); // used to throw NotSupportedException ("a choice was requested from within a nested effect list")
            Check.Eq("AttackDeclared CoinsFlipped DamageApplied PokemonKnockedOut PointAwarded ChoicePending", Types(w, from), "knocked out in the branch, then the question");
            Check.True(w.S.PendingChoice != null && w.S.PendingChoice.PlayerId == "p2", "p2 chooses the replacement");
            Check.Eq(1, w.P1.Points);
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b1.InstanceId)));
            Check.True(ReferenceEquals(b1, w.P2.Active), "the answer promotes the chosen Pokemon");
            Check.Eq("p2", w.S.ActivePlayerId, "the attack's turn ended only after the promotion was answered");
            Check.True(w.S.PendingChoice == null);
        });

        yield return ("P0-1 a coin branch that does not knock out raises no choice (tails: nothing happens)", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", Flip(1, onHeads: new() { Hit(999) })) })));
            w.Put("p1", "Biter", "active"); var f = w.Put("p2", "Frail", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Rng.Coins.Enqueue(false);
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.True(w.S.PendingChoice == null); Check.True(ReferenceEquals(f, w.P2.Active)); Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("P0-1 \"for each heads\" damage in a loop: the hit that knocks out holds the promotion, later heads find no Active and deal nothing", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", Flip(2, perHeads: new() { Hit(50) })) })));
            w.Put("p1", "Biter", "active"); var frail = w.Put("p2", "Frail", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.Eq(1, Count(w, from, "DamageApplied"), "the second heads has nothing to hit");
            Check.Eq(1, Count(w, from, "PokemonKnockedOut")); Check.Eq(1, w.P1.Points, "one knockout, one point");
            Check.Eq(1, Count(w, from, "ChoicePending"), "one question");
            Check.True(w.P2.Discard.Contains(frail));
        });

        yield return ("P0-1 a knockout in a nested branch of a nested branch (FlipCoins inside onHeads) is held until the outermost list is over", () =>
        {
            var inner = Flip(1, onHeads: new() { Hit(999), Hit(5) });
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", Flip(1, onHeads: new() { inner })) })));
            w.Put("p1", "Biter", "active"); w.Put("p2", "Frail", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            int from = w.Events.Count;
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.Eq(1, Count(w, from, "DamageApplied")); Check.Eq(1, Count(w, from, "ChoicePending"));
        });

        yield return ("P0-1 the last Pokemon knocked out in a coin branch ends the game: no promotion is asked, no engine fault", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", Flip(1, onHeads: new() { Hit(999) })) })));
            w.Put("p1", "Biter", "active"); w.Put("p2", "Frail", "active");
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.Eq(GameStatus.Finished, w.S.Status); Check.Eq("p1", w.S.WinnerId); Check.True(w.S.PendingChoice == null);
        });

        yield return ("P0-1 a knockout in a coin branch followed by more top-level effects: they run, and only then is the promotion asked, like after any knockout in an attack", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", Flip(1, onHeads: new() { Hit(999) }), E("Heal", "self", amount: 10)) })));
            var me = w.Put("p1", "Biter", "active"); me.Damage = 30; w.Put("p2", "Frail", "active"); var b = w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.Eq(20, me.Damage, "the Heal after the flip is part of the attack: it has run before anyone promotes");
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b.InstanceId)));
            Check.Eq(20, me.Damage, "...and it does not run again after the answer"); Check.Eq(b.InstanceId, w.P2.Active!.InstanceId);
        });

        yield return ("P0-1 save and load while that promotion is pending: the loaded game asks the same question and plays on", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", Flip(1, onHeads: new() { Hit(999) })) })));
            w.Put("p1", "Biter", "active"); w.Put("p2", "Frail", "active"); var b = w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(new AttackAction("p1", "bite"));
            var loaded = new RulesEngine(LoadRuleset(), w.Db, new EventBus(), new ScriptedRng()) { VerifyInvariants = true, AllowScenarios = true };
            loaded.Load(w.Engine.Save());
            Check.Eq(w.S.PendingChoice!.ContextId, loaded.State.PendingChoice!.ContextId);
            loaded.PerformAction(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(loaded.State.PendingChoice!.ContextId, b.InstanceId)));
            Check.Eq("p2", loaded.State.ActivePlayerId);
        });

        yield return ("P0-1 Pinsir (real card): 2 heads = 100 in ONE hit, 1 heads = 50, 0 heads = nothing - not 50 once", () =>
        {
            foreach (var (heads, expected) in new[] { (2, 100), (1, 50), (0, 0) })
            {
                var (w, key) = RealWorld();
                PutReal(w, "p1", key("Pinsir"), "active", "grass", "grass"); var target = w.Put("p2", "Big", "active");
                for (int i = 0; i < 2; i++) w.Rng.Coins.Enqueue(i < heads);
                var t = w.Engine.Act(new AttackAction("p1", "double-horn"));
                Check.Eq(expected, t.Dealt(target), $"{heads} heads");
            }
        });

        yield return ("P0-1 Pinsir (real card): a double heads that knocks out an Active with 2+ Benched Pokemon asks for the promotion instead of faulting", () =>
        {
            var (w, key) = RealWorld();
            PutReal(w, "p1", key("Pinsir"), "active", "grass", "grass"); w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(new AttackAction("p1", "double-horn")); // 100 on 100 HP
            Check.Eq(1, w.P1.Points); Check.True(w.S.PendingChoice is { PlayerId: "p2" });
        });

        // ------------------------------------------------------------------ 2. the Checkup and a Pokemon that is no longer in play
        yield return ("P0-2 Poison knocks out a Poisoned and Burned Active: no Burn damage, no recovery coin - it is already in the discard pile", () =>
        {
            var w = new World();
            var frail = w.Put("p1", "Frail", "active"); frail.StatusConditions.Add(StatusCondition.Poisoned); frail.StatusConditions.Add(StatusCondition.Burned);
            w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench"); w.Put("p2", "Fire", "active");
            int from = w.Events.Count, coins = w.Rng.ChanceCalls;
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("TurnEnded DamageApplied PokemonKnockedOut PointAwarded ChoicePending", Types(w, from));
            Check.Eq(coins, w.Rng.ChanceCalls, "the Burn recovery coin is not flipped for a Pokemon that is gone");
            Check.Eq(1, w.P2.Points); Check.True(w.P1.Discard.Contains(frail));
            Check.Eq(0, frail.Damage, "and it sits in the discard pile undamaged"); Check.Eq(0, frail.StatusConditions.Count);
        });

        yield return ("P0-2 damage is applied only to Pokemon in play: a card in the discard pile, hand or deck takes none", () =>
        {
            var w = new World(); var host = (IEffectHost)w.Engine;
            w.Put("p1", "Fire", "active");
            foreach (var zone in new[] { "discard", "hand", "deck" })
            {
                var card = w.Put("p1", "Water", zone);
                Check.False(host.ApplyDamage("p1", card.InstanceId, 500), zone);
                Check.Eq(0, card.Damage, zone);
            }
            Check.Eq(0, w.Log("DamageApplied").Count(), "nothing was dealt, so nothing is reported");
        });

        yield return ("P0-2 a Pokemon that leaves play is wiped: damage, Special Conditions and every tag its effects left on it", () =>
        {
            var w = new World(); var host = (IEffectHost)w.Engine;
            w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench");
            var mon = w.Put("p1", "Big", "active"); w.Put("p1", "Fire", "bench");
            mon.Damage = 80; mon.StatusConditions.Add(StatusCondition.Poisoned); mon.StatusConditions.Add(StatusCondition.Confused);
            var tag = new ModifierTag { Amount = 20, Permanent = true };
            mon.OutgoingDamageModifiers.Add(tag); mon.IncomingDamageModifiers.Add(tag); mon.IncomingDamageImmunities.Add(tag); mon.IncomingEffectImmunities.Add(tag);
            mon.RetreatCostModifiers.Add(tag); mon.Denials.Add(new DenialTag { Kind = "attack", Lifetime = tag });
            mon.Reactions.Add(new ReactionTag { Effect = new EffectData { Type = "Heal" }, Lifetime = tag });
            mon.AbilitiesUsedThisTurn.Add("x"); mon.MovedToActiveOnTurn = 2; mon.TurnPlayed = 1; mon.TurnEvolved = 2;
            host.RemovePokemonFromBoard("p1", mon.InstanceId, awardPointToOpponent: true);
            Check.True(w.P1.Discard.Contains(mon));
            Check.Eq(0, mon.Damage); Check.Eq(0, mon.StatusConditions.Count);
            Check.Eq(0, mon.OutgoingDamageModifiers.Count + mon.IncomingDamageModifiers.Count + mon.IncomingDamageImmunities.Count + mon.IncomingEffectImmunities.Count + mon.RetreatCostModifiers.Count);
            Check.Eq(0, mon.Denials.Count + mon.Reactions.Count + mon.AbilitiesUsedThisTurn.Count);
            Check.True(mon.MovedToActiveOnTurn == null && mon.TurnPlayed == null && mon.TurnEvolved == null);
        });

        yield return ("P0-2 a Pokemon Knocked Out by an attack is wiped too (the common case)", () =>
        {
            var w = new World(db => db.Add(Mon("Striker", "fire", 100, new() { new AttackDefinition { Id = "hit", Cost = new(), Damage = 500 } })));
            w.Put("p1", "Striker", "active"); var foe = w.Put("p2", "Fire", "active"); foe.StatusConditions.Add(StatusCondition.Asleep); w.Put("p2", "Water", "bench");
            var t = w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(500, t.Dealt(foe)); Check.True(w.P2.Discard.Contains(foe)); Check.Eq(0, foe.Damage); Check.Eq(0, foe.StatusConditions.Count);
        });

        // ------------------------------------------------------------------ 3. an unrecognised target shape
        yield return ("P0-3 a typo'd target object fails the LOAD with a message that names what it has (it used to hit the Defending Pokemon)", () =>
        {
            var ex = Check.Throws<JsonException>(() => LoadJsonCards(AttackWithTarget("""{ "querry": { "entity": "pokemon" } }""")));
            Check.True(ex.Message.Contains("Invalid target") && ex.Message.Contains("querry"), ex.Message);
        });

        yield return ("P0-3 an empty target object, and a target object with only a selection, fail the load", () =>
        {
            Check.Throws<JsonException>(() => LoadJsonCards(AttackWithTarget("{}")));
            Check.Throws<JsonException>(() => LoadJsonCards(AttackWithTarget("""{ "selection": { "cardinality": { "mode": "exactly", "value": 1 } } }""")));
            Check.Throws<JsonException>(() => LoadJsonCards(AttackWithTarget("""{ "typ": "self" }""")));
        });

        yield return ("P0-3 the recognised shapes still load: keyword, {type}, {query,selection} and {ref}", () =>
        {
            LoadJsonCards(AttackWithTarget("\"defendingActive\""));
            LoadJsonCards(AttackWithTarget("""{ "type": "self" }"""));
            LoadJsonCards(AttackWithTarget("""{ "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 } } }"""));
        });

        // ------------------------------------------------------------------ 4. evolution links
        yield return ("P0-4 every evolvesFrom in the real data names a card that exists, one stage below it", () =>
        {
            var db = new CardDatabase();
            foreach (var f in Directory.GetFiles(CardsDir, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)) db.LoadSetFile(f);
            db.ValidateEvolutionLinks();
            var names = db.All().Select(d => d.Name).ToHashSet();
            foreach (var d in db.All().Where(d => d.Pokemon?.EvolvesFrom != null)) Check.True(names.Contains(d.Pokemon!.EvolvesFrom!), $"{d.Key} {d.Name} <- {d.Pokemon.EvolvesFrom}");
        });

        yield return ("P0-4 the five broken evolutions can be played: Eevee -> Vaporeon / Leafeon, Kricketot -> Kricketune, Alolan Vulpix -> Alolan Ninetales, Skull Fossil -> Cranidos", () =>
        {
            foreach (var (from, to) in new[] { ("Eevee", "Vaporeon"), ("Eevee", "Leafeon"), ("Kricketot", "Kricketune"), ("Alolan Vulpix", "Alolan Ninetales ex"), ("Skull Fossil", "Cranidos") })
            {
                var (w, key) = RealWorld();
                w.Put("p2", "Fire", "active"); var basic = PutReal(w, "p1", key(from), "active"); var card = PutReal(w, "p1", key(to), "hand");
                w.Engine.Act(new EvolvePokemonAction("p1", basic.InstanceId, card.InstanceId));
                Check.Eq(key(to), basic.DefinitionKey, $"{from} -> {to}");
            }
        });

        yield return ("P0-4 the two cards that were missing exist with the right shape (Skull Fossil: 40-HP Basic that cannot retreat; Alolan Vulpix: 60-HP Water Basic)", () =>
        {
            var (_, key) = RealWorld(); var db = new CardDatabase();
            foreach (var f in Directory.GetFiles(CardsDir, "*.json", SearchOption.AllDirectories)) db.LoadSetFile(f);
            var fossil = db.Get(key2(db, "Skull Fossil")); var asPokemon = fossil.Trainer!.PlayAsPokemon!;
            Check.Eq(40, asPokemon.Hp); Check.False(asPokemon.CanRetreat); Check.Eq(1, asPokemon.Abilities.Count);
            var vulpix = db.Get(key2(db, "Alolan Vulpix")).Pokemon!;
            Check.Eq(60, vulpix.Hp); Check.Seq(new[] { "water" }, vulpix.Types); Check.Eq(PokemonStage.Basic, vulpix.Stage);
        });

        yield return ("P0-4 a link that matches no card fails the load of the database, naming the card and the near miss", () =>
        {
            var db = new CardDatabase().Add(Mon("eevee", "colorless", 60));
            db.Add(new CardDefinition { Id = "Vap", Name = "Vap", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Stage1, EvolvesFrom = "Eevee", Types = new() { "water" } } });
            var ex = Check.Throws<InvalidDataException>(() => db.ValidateEvolutionLinks());
            Check.True(ex.Message.Contains("t:Vap") && ex.Message.Contains("\"Eevee\"") && ex.Message.Contains("did you mean \"eevee\""), ex.Message);
        });

        yield return ("P0-4 a link to the wrong stage, a Stage 1 with no link, and a Basic with one are also refused", () =>
        {
            CardDefinition Evo(string id, PokemonStage stage, string? from) => new() { Id = id, Name = id, CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Stage = stage, EvolvesFrom = from, Types = new() { "fire" } } };
            string Problems(params CardDefinition[] cards)
            {
                var db = new CardDatabase().Add(Mon("Base", "fire", 50)); foreach (var c in cards) db.Add(c);
                return Check.Throws<InvalidDataException>(() => db.ValidateEvolutionLinks()).Message;
            }
            Check.True(Problems(Evo("S2", PokemonStage.Stage2, "Base")).Contains("no card of that name is a Stage1"));
            Check.True(Problems(Evo("Orphan", PokemonStage.Stage1, null)).Contains("has no `evolvesFrom`"));
            Check.True(Problems(Evo("Odd", PokemonStage.Basic, "Base")).Contains("is a Basic but has `evolvesFrom`"));
            new CardDatabase().Add(Mon("Base", "fire", 50)).Add(Evo("S1", PokemonStage.Stage1, "Base")).Add(Evo("S2", PokemonStage.Stage2, "S1")).ValidateEvolutionLinks(); // a good chain passes
        });

        // ------------------------------------------------------------------ 5. line endings
        yield return ("P0-5 the desugarer writes LF whatever the input's line endings (System.Text.Json indents with the platform's: CRLF on Windows)", () =>
        {
            foreach (var file in Directory.GetFiles(CardsDir, "*.json", SearchOption.AllDirectories).Take(40))
            {
                var lf = File.ReadAllText(file).Replace("\r\n", "\n");
                var fromLf = CardSetDesugarer.DesugarText(lf); var fromCrlf = CardSetDesugarer.DesugarText(lf.Replace("\n", "\r\n"));
                Check.False(fromLf.Contains('\r') || fromCrlf.Contains('\r'), Path.GetFileName(file));
                Check.Eq(fromLf, fromCrlf, Path.GetFileName(file));
                Check.True(fromLf.EndsWith("\n"), "a file that ended in a newline still does");
            }
        });
    }

    private static string key2(CardDatabase db, string name) => db.All().Where(d => d.Name == name).OrderBy(d => d.Key, StringComparer.Ordinal).First().Key;
}
