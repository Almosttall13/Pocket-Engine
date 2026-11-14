using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Rules settled by the designers, each pinned by the situation that shows it:
///   1. "at the end of the turn" effects resolve BEFORE the Pokemon Checkup (Lum Berry, Soothing Shore); and turn-boundary Reactions that run while a Checkup
///      promotion is open, or that knock something out themselves, run to their end instead of faulting the engine
///   3. the effects of attacks on a Pokemon end when it evolves (effects from abilities and Trainer cards do not)
///   4. an attack that does not happen (Confusion tails, a gate's tails) is not "used": it earns no "used this attack last turn" bonus
///   6. "discard the top 3 cards of your deck" discards the TOP 3 (Rhyperior), through the `top` selection mode
/// </summary>
public static class RulesClarificationTests
{
    private static string CardsDir => Path.Combine(RepoRoot(), "data", "cards");

    private static void LoadJson(CardDatabase db, string cardJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{cardJson}} ] }""");
        try { db.LoadSetFile(path); } finally { File.Delete(path); }
    }

    private static string KeyOf(World w, string name) => w.Db.All().First(d => d.Name == name).Key;

    /// <summary>A basic with one passive ability holding `reaction`.</summary>
    private static string ReactingMon(string name, string reaction) => $$"""
        { "id": "{{name}}", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["fire"], "retreatCost": 1, "attacks": [],
          "abilities": [ { "id": "go", "name": { "en": "Go" }, "usage": "passive", "effects": [ {{reaction}} ], "text": { "en": "x" } } ] } }
        """;

    private const string HealHolder = """{ "type": "Heal", "target": { "ref": "holder", "of": "target" }, "amount": 20 }""";
    private const string HitFoe999 = """{ "type": "Damage", "target": "activeOpponent", "amount": 999 }""";

    /// <summary>Both decks get a few cards, so the turns that follow can draw.</summary>
    private static void Stock(World w)
    {
        foreach (var p in new[] { "p1", "p2" }) for (int i = 0; i < 4; i++) w.Put(p, "Fire", "deck");
    }

    private static AttackDefinition Atk(string id, params EffectData[] effects) => new() { Id = id, Cost = new(), Damage = null, Effects = effects.ToList() };

    public static IEnumerable<(string, Action)> All()
    {
        // ------------------------------------------------------------------ 1. the end of the turn comes before the Checkup
        yield return ("end of turn: Lum Berry cures a Poisoned Pokemon BEFORE the Checkup, so the Poison never hurts it", () =>
        {
            var w = new World(db => db.LoadSetFile(Path.Combine(CardsDir, "review-needed", "a2-149-i-lum-berry.json")));
            var mon = w.Put("p1", "Fire", "active"); mon.StatusConditions.Add(StatusCondition.Poisoned);
            mon.AttachTool(KeyOf(w, "Lum Berry")); w.Put("p2", "Water", "active"); Stock(w);
            int from = w.Events.Count;
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(0, mon.Damage, "cured at the end of the turn, before Poison would have dealt 10");
            Check.Eq(0, mon.StatusConditions.Count);
            Check.Eq(0, mon.AttachedTools.Count, "the berry is used up");
            Check.True(w.P1.Discard.Any(c => c.DefinitionKey == KeyOf(w, "Lum Berry")), "...and in the discard pile");
            Check.False(w.Events.GetLog().Skip(from).Any(e => e.Type == "DamageApplied"), "no Checkup damage at all");
        });

        yield return ("end of turn: Soothing Shore heals BEFORE the Checkup, so a Pokemon one Poison tick from a knockout survives", () =>
        {
            var w = new World(db => db.LoadSetFile(Path.Combine(CardsDir, "b", "b4-154-st-soothing-shore.json")));
            var mon = w.Put("p1", "Fire", "active", "water"); mon.Damage = 90; mon.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p1", "Grass", "bench"); w.Put("p2", "Water", "active"); Stock(w);
            w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "ci-shore", OwnerId = "p1", DefinitionKey = KeyOf(w, "Soothing Shore") };
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Check.True(ReferenceEquals(mon, w.P1.Active), "still in play: healed 20 (to 70) before the Poison's 10 (to 80)");
            Check.Eq(80, mon.Damage);
        });

        yield return ("end of turn: a Checkup Reaction with two effects, while the Checkup's knockout has a promotion open, runs both and does not fault the engine", () =>
        {
            var w = new World(db => LoadJson(db, ReactingMon("Twice", $$"""{ "type": "Reaction", "on": "pokemonCheckup", "condition": [], "then": [ {{HealHolder}}, {{HealHolder}} ] }""")));
            var twice = new CardInstance(KeyOf(w, "Twice"), "p1") { Damage = 60 }; w.P1.Active = twice;
            var frail = w.Put("p2", "Frail", "active"); frail.StatusConditions.Add(StatusCondition.Poisoned);
            var b1 = w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench"); Stock(w);
            w.Engine.Act(new EndTurnAction("p1")); // used to throw: the first Heal "saw" the open promotion and stopped the list with the second Heal left over
            Check.False(w.Engine.IsFaulted);
            Check.Eq(20, twice.Damage, "both heals ran");
            Check.True(w.S.PendingChoice?.PlayerId == "p2", "p2 still chooses the replacement for the Poisoned Pokemon");
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b1.InstanceId)));
            Check.Eq("p2", w.S.ActivePlayerId, "then p2's turn starts");
        });

        yield return ("end of turn: a Reaction that knocks out the opponent's Active and then does more holds the promotion until it is over (no engine fault)", () =>
        {
            var w = new World(db => LoadJson(db, ReactingMon("Bomber", $$"""{ "type": "Reaction", "on": "endOfTurn", "condition": [], "then": [ {{HitFoe999}}, {{HealHolder}} ] }""")));
            var bomber = new CardInstance(KeyOf(w, "Bomber"), "p1") { Damage = 50 }; w.P1.Active = bomber;
            w.Put("p2", "Frail", "active"); var b1 = w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench"); Stock(w);
            w.Engine.Act(new EndTurnAction("p1"));
            Check.False(w.Engine.IsFaulted);
            Check.Eq(30, bomber.Damage, "the Heal after the knockout ran");
            Check.Eq(1, w.P1.Points);
            Check.True(w.S.PendingChoice?.PlayerId == "p2", "the held promotion is asked once the Reaction is over");
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b1.InstanceId)));
            Check.True(ReferenceEquals(b1, w.P2.Active));
        });

        // ------------------------------------------------------------------ 3. the effects on a Pokemon end when it evolves - only on that Pokemon
        yield return ("evolving: every effect ON the evolving Pokemon ends (an attack's denial, a Trainer's retreat-cost change); effects on other Pokemon and on the whole side stay", () =>
        {
            var pin = new EffectData { Type = "Denial", Deny = "attack", Target = EffectTarget.OfKeyword("activeOpponent"), Duration = Duration.OpponentNextTurn };
            var w = new World(db =>
            {
                db.Add(Mon("Pinner", "grass", 100, new() { Atk("pin", pin) }));
                db.Add(new CardDefinition { Id = "Wave", Name = "Wave", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 120, Stage = PokemonStage.Stage1, EvolvesFrom = "Water", Types = new() { "water" } } });
            });
            var water = w.Put("p1", "Water", "active"); var wave = w.Put("p1", "Wave", "hand"); var benched = w.Put("p1", "Grass", "bench");
            var pinner = w.Put("p2", "Pinner", "active"); Stock(w);
            w.Engine.Act(new EndTurnAction("p1"));
            w.Engine.Act(new AttackAction("p2", "pin")); // "the Defending Pokemon can't attack during your opponent's next turn"
            Check.Eq("p1", w.S.ActivePlayerId);
            Check.Eq(1, water.Denials.Count, "the opponent's attack left a denial on it");
            int now = w.S.TurnNumber;
            water.RetreatCostModifiers.Add(new ModifierTag { Amount = -1, ValidAtTurnNumber = now });       // as X Speed would: a Trainer's effect on it
            benched.RetreatCostModifiers.Add(new ModifierTag { Amount = -1, ValidAtTurnNumber = now });     // an effect on ANOTHER of p1's Pokemon
            pinner.IncomingDamageModifiers.Add(new ModifierTag { Amount = 20, ValidAtTurnNumber = now });   // an effect on the OPPONENT's Pokemon
            w.P1.TeamOutgoingDamageModifiers.Add(new ModifierTag { Amount = 10, ValidAtTurnNumber = now }); // an effect on p1's whole side (Giovanni)
            w.Engine.RebaselineInvariants();
            int from = w.Events.Count;
            w.Engine.Act(new EvolvePokemonAction("p1", water.InstanceId, wave.InstanceId));
            Check.Eq(0, water.Denials.Count, "the attack's denial ended with the evolution");
            Check.Eq(0, water.RetreatCostModifiers.Count, "...and so did the Trainer's effect on it");
            Check.Eq(1, benched.RetreatCostModifiers.Count, "another of p1's Pokemon keeps its effect");
            Check.Eq(1, pinner.IncomingDamageModifiers.Count, "the opponent's Pokemon keeps its effect");
            Check.Eq(1, w.P1.TeamOutgoingDamageModifiers.Count, "an effect on the whole side stays");
            Check.Eq(2, w.Events.GetLog().Skip(from).Select(e => e.Data).OfType<EffectsEnded>().Single().Count);
        });

        yield return ("evolving with no effects on the Pokemon emits no EffectsEnded", () =>
        {
            var w = new World(db => db.Add(new CardDefinition { Id = "Wave", Name = "Wave", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 120, Stage = PokemonStage.Stage1, EvolvesFrom = "Water", Types = new() { "water" } } }));
            var water = w.Put("p1", "Water", "active"); var wave = w.Put("p1", "Wave", "hand"); w.Put("p2", "Fire", "active");
            int from = w.Events.Count;
            w.Engine.Act(new EvolvePokemonAction("p1", water.InstanceId, wave.InstanceId));
            Check.False(w.Events.GetLog().Skip(from).Any(e => e.Type == "EffectsEnded"));
        });

        // ------------------------------------------------------------------ 2. one attack: its bonuses, reductions, weakness and reactions apply once per Pokemon
        yield return ("one attack, one hit per Pokemon: a Pokemon chosen 3 times (Draco Meteor) takes weakness, Giovanni and its own reduction ONCE, and Rocky Helmet answers once", () =>
        {
            var rain = new EffectData
            {
                Type = "Damage", Amount = NumberOrKeyword.OfNumber(50),
                Target = new EffectTarget
                {
                    Spec = new QueryTarget(new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Active }), Owner = "opponent" },
                        new SelectionSpec { Cardinality = new ExactlyCardinality(3), SelectionMode = SelectionModes.Random, WithReplacement = true }),
                },
            };
            var w = new World(db =>
            {
                db.Add(Mon("Meteor", "fire", 100, new() { Atk("rain", rain) }));
                db.Add(new CardDefinition { Id = "Leafy", Name = "Leafy", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 300, Stage = PokemonStage.Basic, Types = new() { "grass" }, Weakness = "fire" } });
                db.LoadSetFile(Path.Combine(CardsDir, "review-needed", "a2-148-i-rocky-helmet.json"));
            });
            var meteor = w.Put("p1", "Meteor", "active");
            var leafy = w.Put("p2", "Leafy", "active"); leafy.AttachTool(KeyOf(w, "Rocky Helmet")); Stock(w);
            w.P1.TeamOutgoingDamageModifiers.Add(new ModifierTag { Amount = 10, ValidAtTurnNumber = w.S.TurnNumber }); // Giovanni: +10 this turn
            leafy.IncomingDamageModifiers.Add(new ModifierTag { Amount = -20, Permanent = true });                  // "takes -20 damage from attacks"
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "rain"));
            var hit = w.Log("DamageApplied").Select(e => e.Data).OfType<DamageApplied>().Where(d => d.InstanceId == leafy.InstanceId).ToList();
            Check.Eq(1, hit.Count, "one hit");
            Check.Eq(3 * 50 + 20 + 10 - 20, hit[0].Amount, "150, +20 weakness, +10 Giovanni, -20 reduction: each once (per hit it would be 140)");
            Check.Eq(20, meteor.Damage, "Rocky Helmet answered once (per hit it would be 60)");
        });

        // ------------------------------------------------------------------ 4. an attack that does not happen is not "used"
        yield return ("confusion: an attack that fails on the Confusion coin is not counted as used; one that succeeds is", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", E("Damage", "defendingActive", amount: 10)) })));
            var me = w.Put("p1", "Biter", "active"); me.StatusConditions.Add(StatusCondition.Confused);
            w.Put("p2", "Big", "active"); Stock(w);
            w.Rng.Coins.Enqueue(false); // tails: the attack doesn't happen
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.Eq(0, me.AttacksUsed, "not a use");
            Check.Eq(0, w.P1.AttackUseTurns.Count, "no 'used during your last turn' record");
            w.Engine.Act(new EndTurnAction("p2"));
            w.Rng.Coins.Enqueue(true); // heads: it happens
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.Eq(1, me.AttacksUsed);
            Check.Eq(1, w.P1.AttackUseTurns.Values.Single().Count);
        });

        yield return ("a gated attack (Smokescreen) that fails on its coin is not counted as used either", () =>
        {
            var w = new World(db => db.Add(Mon("Biter", "fire", 100, new() { Atk("bite", E("Damage", "defendingActive", amount: 10)) })));
            var me = w.Put("p1", "Biter", "active");
            me.Denials.Add(new DenialTag { Kind = DenialKinds.Attack, Lifetime = new ModifierTag { Amount = 0, Permanent = true }, Gate = DenialGate.CoinFlip });
            w.Put("p2", "Big", "active"); Stock(w); w.Engine.RebaselineInvariants();
            w.Rng.Coins.Enqueue(false);
            w.Engine.Act(new AttackAction("p1", "bite"));
            Check.True(w.Log("AttackFailedDenial").Any());
            Check.Eq(0, me.AttacksUsed); Check.Eq(0, w.P1.AttackUseTurns.Count);
        });

        // ------------------------------------------------------------------ 6. "the top 3 cards of your deck"
        yield return ("top selection: 'discard the top 3 cards of your deck' discards exactly the top 3, in order, and leaves the rest", () =>
        {
            var top3 = new EffectData
            {
                Type = "Discard",
                Target = new EffectTarget
                {
                    Spec = new QueryTarget(new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { Zones.Deck }), Owner = "self" },
                        new SelectionSpec { Cardinality = new ExactlyCardinality(3), SelectionMode = SelectionModes.Top }),
                },
            };
            var w = new World(db => db.Add(Mon("Driller", "fighting", 100, new() { Atk("swing", top3) })));
            w.Put("p1", "Driller", "active"); w.Put("p2", "Big", "active");
            w.P1.Deck.Clear(); // (the fixture's dealt deck) - the deck is exactly these five, top first
            var deck =new[] { "Fire", "Water", "Grass", "Big", "Frail" }.Select(n => w.Put("p1", n, "deck")).ToList();
            int randomBefore = w.Rng.ShuffleCalls + w.Rng.IntRangeCalls;
            w.Engine.Act(new AttackAction("p1", "swing"));
            Check.Seq(deck.Take(3).Select(c => c.InstanceId), w.P1.Discard.Select(c => c.InstanceId), "the top three, nothing else");
            Check.Seq(deck.Skip(3).Select(c => c.InstanceId), w.P1.Deck.Select(c => c.InstanceId), "the rest stay, in order");
            Check.Eq(randomBefore, w.Rng.ShuffleCalls + w.Rng.IntRangeCalls, "no shuffle, no random pick");
        });

        yield return ("top selection: Rhyperior's Mountain Swing is written as the top 3 cards, not 3 random ones", () =>
        {
            var prints = TestData.Released.All().Where(d => d.Name == "Rhyperior"
                && d.InPlayPokemon!.Attacks.Any(a => a.Id == "mountain-swing")).ToList();
            Check.True(prints.Count > 0);
            foreach (var rhyperior in prints)
            {
                var attack = rhyperior.InPlayPokemon!.Attacks.Single(a => a.Id == "mountain-swing");
                var discard = attack.Effects.Single(e => e.Type == "Discard");
                var spec = (QueryTarget)discard.Target!.Spec!;
                Check.Eq(SelectionModes.Top, spec.Selection.SelectionMode, rhyperior.Key);
                Check.Eq(3, ((ExactlyCardinality)spec.Selection.Cardinality).Value, rhyperior.Key);
            }
        });

        yield return ("top selection: the loader refuses 'top' outside one player's deck, with a filter, or with a chooser", () =>
        {
            string Refusal(string query, string selection)
            {
                var card = $$"""
                    { "id": "X-1", "name": "Bad", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1,
                      "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": null,
                                     "effects": [ { "type": "Discard", "target": { "query": {{query}}, "selection": {{selection}} } } ], "text": {} } ], "abilities": [] } }
                    """;
                try { LoadJson(new CardDatabase(), card); return ""; } catch (Exception ex) { return ex.Message; }
            }
            const string Top3 = """{ "cardinality": { "mode": "exactly", "value": 3 }, "selectionMode": "top" }""";
            Check.True(Refusal("""{ "entity": "card", "zone": { "location": "hand" }, "owner": "self" }""", Top3).Contains("selectionMode 'top'"), "a hand has no top");
            Check.True(Refusal("""{ "entity": "card", "zone": { "location": "deck" }, "owner": "any" }""", Top3).Contains("selectionMode 'top'"), "whose deck?");
            Check.True(Refusal("""{ "entity": "card", "zone": { "location": "deck" }, "owner": "self", "filters": [ { "check": "cardType", "value": "pokemon" } ] }""", Top3).Contains("cannot have filters"));
            Check.True(Refusal("""{ "entity": "card", "zone": { "location": "deck" }, "owner": "self" }""", """{ "cardinality": { "mode": "all" }, "selectionMode": "top" }""").Length > 0, "'all' has no mode");
            Check.Eq("", Refusal("""{ "entity": "card", "zone": { "location": "deck" }, "owner": "self" }""", Top3), "the well-formed one loads");
        });
    }
}
