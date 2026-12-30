using PocketEngine.Util;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The cards from data/cards/review-needed - damage reduction (Cloyster, Mr. Mime, Melmetal), prevention (Dugtrio), bench damage
/// (Pheromosa, Hitmonlee), ability damage (Greninja), Fossils (Dome/Helix Fossil, Kabuto, Omanyte) - exercised as the REAL card files
/// through the real engine, plus the effect-contract features they rely on (registry, passive abilities, load-time validation).
/// </summary>
public static class ReviewedCardTests
{
    // ------------------------------------------------------------------ helpers

    internal static string CardsDir => Path.Combine(RepoRoot(), "data", "cards");

    internal static void LoadRealCards(CardDatabase db)
    {
        db.AddSharedFrom(TestData.All); // parsed once for the whole run; a world gets its own table over the same (read-only) definitions
    }

    internal static AttackDefinition Hit(string id, int damage, params EffectData[] effects) =>
        new() { Id = id, Cost = new(), Damage = damage, Effects = effects.ToList() };

    /// <summary>A synthetic attacker/defender world: real cards loaded next to a few synthetic ones ("Striker" 100 HP with a free 50-damage hit).</summary>
    internal static World NewWorld(Action<CardDatabase>? more = null, IRandomProvider? rng = null) => new(db =>
    {
        LoadRealCards(db);
        db.Add(Mon("Striker", "fire", 100, new() { Hit("hit", 50) }));
        db.Add(new CardDefinition
        {
            Id = "WeakToGrass", Name = "WeakToGrass", CardType = CardType.Pokemon,
            Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "water" }, Weakness = "grass" },
        });
        more?.Invoke(db);
    }, rng);

    internal static CardInstance Real(World w, string player, string name, string zone, params string[] energy)
    {
        var def = name.Contains(':') ? w.Db.Get(name) : w.Db.All().First(d => d.Name == name && d.SetId != "t"); // a name picks the first print; "Set:Id" picks one exactly
        var p = w.S.Player(player);
        var c = new CardInstance(def.Key, player);
        c.AttachedEnergy.AddRange(energy);
        switch (zone)
        {
            case "active": p.Active = c; break;
            case "bench": p.Bench.Add(c); break;
            case "hand": p.Hand.Add(c); break;
            case "deck": p.Deck.Add(c); break;
            case "discard": p.Discard.Add(c); break;
            default: throw new ArgumentException(zone);
        }
        return c;
    }

    internal static ChoiceData Pick(CardInstance target) => new() { Selected = new[] { new Candidate(CandidateIds.Pokemon(target.InstanceId)) } };

    internal static StateTransition P1Attacks(World w, string attackId, ChoiceData? choice = null) => w.Engine.Act(new AttackAction("p1", attackId, choice));

    internal static CardDatabase LoadJson(string json, CardDatabase? into = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pe-review-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try { return (into ?? new CardDatabase()).LoadSetFile(path); }
        finally { File.Delete(path); }
    }

    internal static string PokemonJson(string id, string abilityJson = "", string attackEffectsJson = "") =>
        "{\"setId\":\"j\",\"setVersion\":1,\"cards\":[{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"cardType\":\"pokemon\",\"pokemon\":{\"stage\":\"basic\",\"hp\":50,\"types\":[\"water\"]," +
        "\"attacks\":[{\"id\":\"a\",\"cost\":[],\"damage\":10,\"effects\":[" + attackEffectsJson + "]}],\"abilities\":[" + abilityJson + "]}}]}";

    internal static ChoiceResponse ForInstance(World w, CardInstance c) => ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, c.InstanceId);

    /// <summary>The print these tests are about: not the C1 reprint, and not one of the other prints added on 2026-12-30.</summary>
    private static bool OwnPrint(CardDefinition d) => d.SetId != "C1" && !MissingVariantCards.Ids.Contains(d.Key) && !MissingCardEffectTests.Ids.Contains(d.Id);

    public static IEnumerable<(string, Action)> All()
    {
        // ================================================================== the card files themselves

        yield return ("cards: every file under data/cards (including review-needed) loads, keys are unique, and the review cards are what they claim to be", () =>
        {
            var db = new CardDatabase(); LoadRealCards(db);
            foreach (var name in new[] { "Shellder", "Cloyster", "Omanyte", "Froakie", "Frogadier", "Greninja", "Mr. Mime", "Jynx", "Diglett", "Dugtrio", "Hitmonlee",
                                         "Kabuto", "Meltan", "Melmetal", "Helix Fossil", "Dome Fossil", "Pheromosa" })
                Check.Eq(1, db.FindByName(name).Count(OwnPrint), $"exactly one card named {name} apart from C1 (which reprints some of them under their own ids) and the later prints in MissingVariantCards and MissingCardEffectTests");
            Check.Eq(0, db.FindByName("Pheramosa").Count(), "the misspelled name is gone");
            Check.Eq(1, db.FindByName("Big Malasada").Count(), "Dome Fossil no longer collides with (and used to overwrite) Big Malasada");
            Check.Eq("Dome Fossil", db.FindByName("Kabuto").Single(OwnPrint).Pokemon!.EvolvesFrom);
            Check.Eq("Helix Fossil", db.FindByName("Omanyte").Single(OwnPrint).Pokemon!.EvolvesFrom);
            Check.Eq("psychic", db.FindByName("Jynx").Single(OwnPrint).Pokemon!.Attacks[0].Cost[0], "cost strings are lowercase, or the attack could never be paid");
            Check.Seq(new[] { "metal" }, db.FindByName("Meltan").Single(OwnPrint).Pokemon!.Types);
        });

        yield return ("cards: Hitmonlee's localized target prompt loads and reaches the PendingChoice as English text", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Hitmonlee", "active", "fighting");
            w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            P1Attacks(w, "stretch-kick");
            Check.Eq("Choose one of your opponent's Benched Pokémon.", w.S.PendingChoice!.Prompt);
        });

        // ================================================================== damage reduction (passive ability)

        yield return ("Cloyster (passive -10): an opposing attack does 10 less; the ability is never 'used'", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Striker", "active");
            var cloyster = Real(w, "p2", "Cloyster", "active");
            P1Attacks(w, "hit");
            Check.Eq(40, cloyster.Damage);
            Check.False(w.Engine.GenerateLegalActions(w.S, "p2").OfType<UseAbilityAction>().Any(), "a passive ability is not an action");
        });

        yield return ("passive abilities follow the CARD: Shellder takes full damage, evolving into Cloyster starts the reduction (nothing was copied onto the board)", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Striker", "active");
            var mon = Real(w, "p2", "Shellder", "active");
            P1Attacks(w, "hit");
            Check.Eq(50, mon.Damage, "Shellder has no reduction");
            var cloyster = w.Db.FindByName("Cloyster").Single(OwnPrint);
            mon.DefinitionKey = cloyster.Key; mon.Damage = 0; // as if it had evolved
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.S.Status = GameStatus.InProgress; w.S.TurnNumber = 5;
            P1Attacks(w, "hit");
            Check.Eq(40, mon.Damage, "the same Pokemon now reads Cloyster's passive");
        });

        yield return ("Melmetal (passive -20) reduces 50 to 30, and a reduction can never turn damage negative", () =>
        {
            // Water attackers: Melmetal is weak to Fire, which would add +20 and muddy what is being measured.
            void Add(CardDatabase db) { db.Add(Mon("Splasher", "water", 100, new() { Hit("splash", 50), Hit("tickle", 5) })); }
            var w = NewWorld(Add);
            w.Put("p1", "Splasher", "active");
            var melmetal = Real(w, "p2", "Melmetal", "active");
            P1Attacks(w, "splash");
            Check.Eq(30, melmetal.Damage);

            var w2 = NewWorld(Add);
            w2.Put("p1", "Splasher", "active");
            var m2 = Real(w2, "p2", "Melmetal", "active");
            P1Attacks(w2, "tickle");
            Check.Eq(0, m2.Damage, "5 - 20 is floored at 0");
        });

        yield return ("Cloyster's reduction applies to a bench snipe too (a Benched Cloyster hit for 20 takes 10) - both go through AttackDamage", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Pheromosa", "active", "grass");
            w.Put("p2", "Big", "active");
            var cloyster = Real(w, "p2", "Cloyster", "bench");
            P1Attacks(w, "jump-blues", Pick(cloyster));
            Check.Eq(10, cloyster.Damage);
        });

        yield return ("Mr. Mime Barrier Attack: 30 damage now, then -20 from attacks during the opponent's NEXT turn only", () =>
        {
            var w = NewWorld();
            var mime = Real(w, "p1", "Mr. Mime", "active", "psychic", "psychic");
            var striker = w.Put("p2", "Striker", "active");
            P1Attacks(w, "barrier-attack");
            Check.Eq(30, striker.Damage);
            Check.Eq(4, w.S.TurnNumber);
            w.Engine.Act(new AttackAction("p2", "hit"));
            Check.Eq(30, mime.Damage, "50 - 20");
            var tag = mime.IncomingDamageModifiers.Single();
            Check.True(tag.IsValidNow(4)); Check.False(tag.IsValidNow(6), "gone by the opponent's following turn");
        });

        yield return ("a non-damaging attack is not made to hit by a bonus: Giovanni's +10 does nothing for Hitmonlee's bench-only attack", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Hitmonlee", "active", "fighting");
            var active = w.Put("p2", "Big", "active"); var bench = w.Put("p2", "Water", "bench");
            w.P1.TeamOutgoingDamageModifiers.Add(new ModifierTag { Amount = 10, ValidAtTurnNumber = w.S.TurnNumber });
            P1Attacks(w, "stretch-kick");
            Check.Eq(0, active.Damage, "the Active is not hit at all");
            Check.Eq(30, bench.Damage, "only the bench target, and the +10 (Active-only) does not apply");
        });

        // ================================================================== bench damage

        yield return ("Pheromosa Jump Blues: 20 to the Active AND 20 to the chosen Benched Pokemon; nothing else is touched", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Pheromosa", "active", "grass");
            var active = w.Put("p2", "Big", "active"); var b1 = w.Put("p2", "Water", "bench"); var b2 = w.Put("p2", "Grass", "bench");
            P1Attacks(w, "jump-blues", Pick(b2));
            Check.Eq(20, active.Damage); Check.Eq(0, b1.Damage); Check.Eq(20, b2.Damage);
            Check.Eq("p2", w.S.ActivePlayerId, "the attack ended the turn");
        });

        yield return ("bench damage never gets weakness; the Active does (Jump Blues vs Pokemon weak to Grass)", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Pheromosa", "active", "grass");
            var active = w.Put("p2", "WeakToGrass", "active"); var bench = w.Put("p2", "WeakToGrass", "bench");
            w.Put("p2", "Grass", "bench");
            P1Attacks(w, "jump-blues", Pick(bench));
            Check.Eq(40, active.Damage, "20 + 20 weakness");
            Check.Eq(20, bench.Damage, "a Benched Pokemon takes no weakness");
        });

        yield return ("Hitmonlee with an empty opposing Bench is still a legal attack and simply does nothing", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Hitmonlee", "active", "fighting");
            var active = w.Put("p2", "Big", "active");
            Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Any());
            P1Attacks(w, "stretch-kick");
            Check.Eq(0, active.Damage); Check.True(w.S.PendingChoice == null); Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("Hitmonlee with several Benched targets pauses for the ATTACKER's choice, then resumes and deals 30 to that one", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Hitmonlee", "active", "fighting");
            w.Put("p2", "Big", "active"); var a = w.Put("p2", "Water", "bench"); var b = w.Put("p2", "Grass", "bench");
            P1Attacks(w, "stretch-kick");
            Check.Eq("p1", w.S.PendingChoice!.PlayerId);
            Check.Eq("select", w.S.PendingChoice.Kind);
            Check.Eq(0, a.Damage + b.Damage, "nothing has happened yet");
            w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, b)));
            Check.Eq(30, b.Damage); Check.Eq(0, a.Damage); Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("no choice-state leakage: the attacker's bench-target answer is NOT taken as the opponent's promotion answer (Pheromosa KOs the Active, snipes, then the opponent promotes)", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Pheromosa", "active", "grass");
            w.Put("p2", "Frail", "active");
            var a = w.Put("p2", "Water", "bench"); var b = w.Put("p2", "Grass", "bench"); var c = w.Put("p2", "Fire", "bench");
            P1Attacks(w, "jump-blues");
            var snipe = w.S.PendingChoice!;
            Check.Eq("p1", snipe.PlayerId, "the attack is not over: its Bench damage is chosen before anyone promotes"); Check.Eq(1, w.P1.Points);
            Check.True(w.P2.Active == null); Check.Eq(3, snipe.Options.Count, "every Benched Pokemon is still on the Bench");
            w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, c)));
            Check.Eq(20, c.Damage); Check.Eq(0, a.Damage + b.Damage);

            var promotion = w.S.PendingChoice;
            Check.True(promotion != null, "the promotion is a decision of its own and must ask");
            Check.Eq("p2", promotion!.PlayerId); Check.True(snipe.ContextId != promotion.ContextId);
            w.Engine.Act(new SubmitChoiceAction("p2", ForInstance(w, a)));
            Check.Eq(a.InstanceId, w.P2.Active!.InstanceId); Check.Eq(20, c.Damage); Check.Eq(0, a.Damage + b.Damage, "the promotion answer did not pick a snipe target");
        });

        // ================================================================== prevention (Dugtrio)

        yield return ("Dugtrio Dig: heads leaves a damage AND an effect shield until the opponent's next turn; tails leaves none", () =>
        {
            var w = NewWorld();
            var dug = Real(w, "p1", "Dugtrio", "active", "fighting");
            w.Put("p2", "Big", "active");
            w.Rng.Coins.Enqueue(true);
            P1Attacks(w, "dig");
            Check.Eq(1, dug.IncomingDamageImmunities.Count); Check.Eq(1, dug.IncomingEffectImmunities.Count);
            Check.True(dug.IncomingEffectImmunities[0].IsValidNow(4)); Check.False(dug.IncomingEffectImmunities[0].IsValidNow(5));

            var w2 = NewWorld();
            var dug2 = Real(w2, "p1", "Dugtrio", "active", "fighting");
            w2.Put("p2", "Big", "active");
            w2.Rng.Coins.Enqueue(false);
            P1Attacks(w2, "dig");
            Check.Eq(0, dug2.IncomingDamageImmunities.Count + dug2.IncomingEffectImmunities.Count);
        });

        yield return ("a shielded Dugtrio takes no damage and none of the attack's effects: status, Energy discard and a forced switch all fizzle", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Nasty", "fire", 100, new() { Hit("all-in", 30,
                E("ApplyStatus", "activeOpponent", status: "poisoned"),
                E("EnergyDiscard", "activeOpponent", energyType: "all"),
                E("Switch", "activeOpponent", chooser: "opponent")) })));
            var dug = Real(w, "p1", "Dugtrio", "active", "fighting", "fighting");
            var bench = w.Put("p1", "Water", "bench");
            w.Put("p2", "Nasty", "active");
            w.Rng.Coins.Enqueue(true);
            P1Attacks(w, "dig");
            w.Engine.Act(new AttackAction("p2", "all-in"));
            Check.Eq(0, dug.Damage, "damage prevented");
            Check.Eq(0, dug.StatusConditions.Count, "status prevented");
            Check.Eq(2, dug.AttachedEnergy.Count, "Energy discard prevented");
            Check.Eq(dug.InstanceId, w.P1.Active!.InstanceId, "forced switch prevented");
            Check.True(w.Log("EffectPrevented").Any(), "the log says why");
            Check.True(w.S.PendingChoice == null);
        });

        yield return ("the shield stops a bench snipe's damage (Dugtrio on the Bench) but NOT an ability's damage - abilities are not attacks", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Pheromosa", "active", "grass");
            var dug = Real(w, "p2", "Dugtrio", "bench");
            w.Put("p2", "Big", "active");
            dug.IncomingDamageImmunities.Add(new ModifierTag { Amount = 0, Permanent = true });
            dug.IncomingEffectImmunities.Add(new ModifierTag { Amount = 0, Permanent = true });
            P1Attacks(w, "jump-blues", Pick(dug));
            Check.Eq(0, dug.Damage, "attack damage to a Benched shielded Dugtrio is prevented");

            var w2 = NewWorld();
            var gren = Real(w2, "p1", "Greninja", "active");
            var dug2 = Real(w2, "p2", "Dugtrio", "active");
            dug2.IncomingDamageImmunities.Add(new ModifierTag { Amount = 0, Permanent = true });
            dug2.IncomingEffectImmunities.Add(new ModifierTag { Amount = 0, Permanent = true });
            w2.Engine.Act(new UseAbilityAction("p1", gren.InstanceId, "water-shuriken"));
            Check.Eq(20, dug2.Damage, "Water Shuriken is an ability, not an attack");
        });

        yield return ("EffectPrevention is only about effects: damage still lands, and once it expires the effects land again", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Nasty", "fire", 100, new() { Hit("venom", 30, E("ApplyStatus", "activeOpponent", status: "poisoned")) })));
            w.Put("p1", "Nasty", "active");
            var target = w.Put("p2", "Big", "active");
            target.IncomingEffectImmunities.Add(new ModifierTag { Amount = 0, ValidAtTurnNumber = 3 });
            P1Attacks(w, "venom");
            Check.Eq(30, target.Damage, "damage is not an effect"); Check.Eq(0, target.StatusConditions.Count);

            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.S.TurnNumber = 5;
            P1Attacks(w, "venom");
            Check.True(target.StatusConditions.Contains(StatusCondition.Poisoned), "the shield was for turn 3 only");
        });

        yield return ("a Pokemon's own attack effects are never blocked by its own shield", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Charger", "fire", 100, new() { Hit("charge", 0, E("AttachEnergy", "self", energyType: "fire", amount: 1)) })));
            var me = w.Put("p1", "Charger", "active");
            me.IncomingEffectImmunities.Add(new ModifierTag { Amount = 0, Permanent = true });
            w.Put("p2", "Big", "active");
            P1Attacks(w, "charge");
            Check.Eq(1, me.AttachedEnergy.Count);
        });

        // ================================================================== ability damage (Greninja)

        yield return ("Greninja Water Shuriken: 20 damage to any chosen Pokemon, once per turn, WITHOUT ending the turn - and it is not an attack (no weakness, no Giovanni)", () =>
        {
            var w = NewWorld();
            var gren = Real(w, "p1", "Greninja", "bench");
            w.Put("p1", "Striker", "active");
            var target = w.Put("p2", "WeakToGrass", "active"); // weak to grass, irrelevant; use a Water-weak card below
            var bench = w.Put("p2", "Water", "bench");
            w.P1.TeamOutgoingDamageModifiers.Add(new ModifierTag { Amount = 10, ValidAtTurnNumber = w.S.TurnNumber });
            w.Engine.Act(new UseAbilityAction("p1", gren.InstanceId, "water-shuriken", Pick(bench)));
            Check.Eq(20, bench.Damage, "exactly 20: no Giovanni bonus");
            Check.Eq("p1", w.S.ActivePlayerId, "using an ability does not end the turn");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", gren.InstanceId, "water-shuriken", Pick(bench))));
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<UseAbilityAction>().Any(), "used up for this turn");
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(60, target.Damage, "the Pokemon can still attack afterwards - and THAT is an attack, so Giovanni's +10 applies: 50 + 10");
        });

        yield return ("ability damage skips attack rules: no weakness on the Active and no 'takes -10 from attacks' from Cloyster", () =>
        {
            var w = NewWorld(db => db.Add(new CardDefinition
            {
                Id = "WeakToWater", Name = "WeakToWater", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "fire" }, Weakness = "water" },
            }));
            var gren = Real(w, "p1", "Greninja", "active");
            var weak = w.Put("p2", "WeakToWater", "active");
            w.Engine.Act(new UseAbilityAction("p1", gren.InstanceId, "water-shuriken", Pick(weak)));
            Check.Eq(20, weak.Damage, "Greninja is Water and the target is weak to Water - an ability still deals only 20");

            var w2 = NewWorld();
            var g2 = Real(w2, "p1", "Greninja", "active");
            var cloyster = Real(w2, "p2", "Cloyster", "active");
            w2.Engine.Act(new UseAbilityAction("p1", g2.InstanceId, "water-shuriken", Pick(cloyster)));
            Check.Eq(20, cloyster.Damage, "Shell Armor is about damage from ATTACKS");
        });

        yield return ("an ability knockout scores the point and asks for a promotion, and the turn carries on afterwards", () =>
        {
            var w = NewWorld();
            var gren = Real(w, "p1", "Greninja", "active", "water", "water");
            var frail = w.Put("p2", "Frail", "active"); var bench = w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(new UseAbilityAction("p1", gren.InstanceId, "water-shuriken", Pick(frail)));
            Check.Eq(1, w.P1.Points);
            Check.Eq("p2", w.S.PendingChoice!.PlayerId);
            w.Engine.Act(new SubmitChoiceAction("p2", ForInstance(w, bench)));
            Check.Eq("p1", w.S.ActivePlayerId, "still p1's turn");
            Check.True(gren.AbilitiesUsedThisTurn.Contains("water-shuriken"), "marked used once everything resolved");
            Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Any());
        });

        yield return ("a Trainer's Damage is not an attack either: Bolt-style damage ignores Cloyster's reduction", () =>
        {
            var w = NewWorld(db => db.Add(TrainerCard("ZapCard", E("Damage", "activeOpponent", amount: 30))));
            var card = w.Put("p1", "ZapCard", "hand");
            w.Put("p1", "Striker", "active");
            var cloyster = Real(w, "p2", "Cloyster", "active");
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Check.Eq(30, cloyster.Damage);
        });

        // ================================================================== Fossils

        yield return ("Fossil: played from hand it goes to the Bench as a 40-HP Basic Pokemon - not to the discard pile, and logged as a Pokemon entering play", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Striker", "active"); w.Put("p2", "Striker", "active");
            var fossil = Real(w, "p1", "Dome Fossil", "hand");
            w.Engine.Act(new PlayTrainerAction("p1", fossil.InstanceId));
            Check.Eq(fossil.InstanceId, w.P1.Bench.Single().InstanceId);
            Check.Eq(0, w.P1.Discard.Count); Check.Eq(0, w.P1.Hand.Count);
            Check.Eq(w.S.TurnNumber, fossil.TurnPlayed);
            Check.True(w.Log("PokemonPlayed").Any(e => e.Payload["fromTrainer"] is true));
            Check.False(w.Log("TrainerPlayed").Any());
        });

        yield return ("Fossil needs a free Bench spot: not offered, and rejected, when the Bench is full", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Striker", "active"); w.Put("p2", "Striker", "active");
            for (int i = 0; i < 3; i++) w.Put("p1", "Water", "bench");
            var fossil = Real(w, "p1", "Helix Fossil", "hand");
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any());
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", fossil.InstanceId)));
            Check.Eq(1, w.P1.Hand.Count, "a rejected play leaves the card in hand");
        });

        yield return ("Fossil in play has 40 HP: 40 damage knocks it out for a point, and the card lands in the discard pile", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Sniper", "fire", 100, new() { Hit("snipe-fossil", 0, E("Damage", "chooseOpponent", amount: 40)) })));
            w.Put("p1", "Sniper", "active");
            w.Put("p2", "Big", "active");
            var fossil = Real(w, "p2", "Dome Fossil", "bench");
            P1Attacks(w, "snipe-fossil", Pick(fossil));
            Check.Eq(1, w.P1.Points); Check.Eq(0, w.P2.Bench.Count); Check.Eq(1, w.P2.Discard.Count);
        });

        yield return ("Fossil can't retreat and can't attack, even as the Active with Energy and a full Bench", () =>
        {
            var w = NewWorld();
            var fossil = Real(w, "p1", "Helix Fossil", "active", "water", "water", "water");
            var bench = w.Put("p1", "Water", "bench");
            w.Put("p2", "Big", "active");
            var legal = w.Engine.GenerateLegalActions(w.S, "p1");
            Check.False(legal.OfType<RetreatAction>().Any()); Check.False(legal.OfType<AttackAction>().Any());
            Check.Throws<RuleViolation>(() => w.Engine.Act(new RetreatAction("p1", bench.InstanceId, new[] { "water" })));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttackAction("p1", "anything")));
            Check.True(legal.OfType<UseAbilityAction>().Any(), "it can still be discarded");
        });

        yield return ("Fossil: 'discard this card from play' any time on your turn - no point to the opponent, and Energy/Bench rules are the shared self-discard path", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Striker", "active"); w.Put("p2", "Striker", "active");
            var fossil = Real(w, "p1", "Dome Fossil", "bench");
            w.Engine.Act(new UseAbilityAction("p1", fossil.InstanceId, "discard-from-play"));
            Check.Eq(0, w.P1.Bench.Count); Check.Eq(1, w.P1.Discard.Count); Check.Eq(0, w.P2.Points);
            Check.Eq("p1", w.S.ActivePlayerId);
        });

        yield return ("Fossil evolution: Kabuto evolves from Dome Fossil (not Helix), never the turn the Fossil was played, and the evolved Pokemon has Kabuto's HP and attack", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Striker", "active"); w.Put("p2", "Big", "active");
            var fossil = Real(w, "p1", "Dome Fossil", "hand");
            var kabuto = Real(w, "p1", "Kabuto", "hand"); var omanyte = Real(w, "p1", "Omanyte", "hand");
            w.Engine.Act(new PlayTrainerAction("p1", fossil.InstanceId));
            Check.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<EvolvePokemonAction>().Any(), "same turn it was played");

            w.S.TurnNumber = 5;
            var evolves = w.Engine.GenerateLegalActions(w.S, "p1").OfType<EvolvePokemonAction>().ToList();
            Check.Eq(1, evolves.Count); Check.Eq(kabuto.InstanceId, evolves[0].HandCardInstanceId, "only Kabuto - Omanyte needs the Helix Fossil");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new EvolvePokemonAction("p1", fossil.InstanceId, omanyte.InstanceId)));
            w.Engine.Act(evolves[0]);
            var def = w.Db.Get(fossil.DefinitionKey);
            Check.Eq("Kabuto", def.Name); Check.Eq(90, fossil.RemainingHp(def));
            Check.True(def.InPlayPokemon!.Attacks.Any(a => a.Id == "shell-attack"));
        });

        yield return ("Fossil in a deck/hand is a Trainer: a Basic-Pokemon search filter never fetches it, but in play it IS a Basic Pokemon to queries", () =>
        {
            var w = NewWorld(db => db.Add(TrainerCard("Fetch", new EffectData { Type = "SearchRandom", Filter = new() { ["stage"] = "basic" }, Destination = "hand", Count = 1 })));
            w.Put("p1", "Striker", "active"); w.Put("p2", "Striker", "active");
            Real(w, "p1", "Dome Fossil", "deck");
            w.P1.Deck.RemoveAll(c => w.Db.Get(c.DefinitionKey).Name != "Dome Fossil");
            var fetch = w.Put("p1", "Fetch", "hand");
            w.Engine.Act(new PlayTrainerAction("p1", fetch.InstanceId));
            Check.Eq(0, w.P1.Hand.Count(c => w.Db.Get(c.DefinitionKey).Name == "Dome Fossil"), "not a Basic Pokemon while in the deck");

            var inPlay = Real(w, "p1", "Dome Fossil", "bench");
            var q = new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Bench }), Owner = "self", Filters = new[] { Predicate.Eq("stage", "basic") } };
            Check.Eq(1, TargetSelector.Evaluate(q, w.Env("p1")).Size);
        });

        // ================================================================== the effect contract itself

        yield return ("contract: a brand-new primitive registered from OUTSIDE the engine folds into an attack's damage, with no RulesEngine change", () =>
        {
            var w = NewWorld(db =>
            {
                db.Registries.Effects.Register(new EffectPrimitive
                {
                    Type = "TestBonusFive",
                    Execute = (_, _) => EffectResult.None,
                    PhaseOf = _ => AttackPhase.DamageBonus,
                    DamageBonus = (_, _, _) => 5,
                });
                db.Add(Mon("Bonus", "fire", 100, new() { Hit("bonus", 10, new EffectData { Type = "TestBonusFive" }) }));
            });
            w.Put("p1", "Bonus", "active");
            var target = w.Put("p2", "Big", "active");
            P1Attacks(w, "bonus");
            Check.Eq(15, target.Damage, "10 printed + 5 from the custom primitive, as ONE hit");
        });

        yield return ("contract: a custom PreDamage primitive can void an attack, and a custom Passive primitive feeds a channel - each by declaring, not by editing the engine", () =>
        {
            var w = NewWorld(db =>
            {
                db.Registries.Effects.Register(new EffectPrimitive
                {
                    Type = "TestVoidAttack",
                    Execute = (ctx, _) => { ctx.OutgoingDamageVoided.Value = true; return EffectResult.None; },
                    PhaseOf = _ => AttackPhase.PreDamage,
                });
                db.Add(Mon("Whiffer", "fire", 100, new() { Hit("whiff", 50, new EffectData { Type = "TestVoidAttack" }) }));
            });
            w.Put("p1", "Whiffer", "active");
            var target = w.Put("p2", "Big", "active");
            P1Attacks(w, "whiff");
            Check.Eq(0, target.Damage);

            void AddThorns(CardDatabase d) => d.Registries.Effects.Register(new EffectPrimitive
            {
                Type = "TestThorns",
                Execute = (_, _) => EffectResult.None,
                PassiveChannel = _ => ModifierChannel.IncomingDamage,
            });
            var dbThorns = new CardDatabase(); AddThorns(dbThorns);
            var db2 = LoadJson(PokemonJson("Prickly", "{\"id\":\"p\",\"usage\":\"passive\",\"effects\":[{\"type\":\"TestThorns\",\"amount\":-7}]}"), dbThorns);
            Check.True(db2.Has("j:Prickly"), "it validates as a passive ability because its primitive declared a channel");
            var w2 = NewWorld(db => { AddThorns(db); LoadJson(PokemonJson("Prickly", "{\"id\":\"p\",\"usage\":\"passive\",\"effects\":[{\"type\":\"TestThorns\",\"amount\":-7}]}"), db); });
            w2.Put("p1", "Striker", "active");
            var prickly = new CardInstance("j:Prickly", "p2"); w2.P2.Active = prickly;
            P1Attacks(w2, "hit");
            Check.Eq(43, prickly.Damage);
        });

        yield return ("loader: an unknown effect type is rejected at load with the card key, and a wrong-case name gets a suggestion", () =>
        {
            var ex = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("Typo", attackEffectsJson: "{\"type\":\"damage\",\"amount\":20}")));
            Check.True(ex.Message.Contains("j:Typo") && ex.Message.Contains("unknown effect type 'damage'") && ex.Message.Contains("did you mean 'Damage'"), ex.Message);
        });

        yield return ("loader: a misspelled JSON member (\"effect\" for \"effects\") is an error, not a silently empty ability", () =>
        {
            var json = PokemonJson("Typo2").Replace("\"effects\":[]", "\"effect\":[]");
            Check.Throws<System.Text.Json.JsonException>(() => LoadJson(json));
        });

        yield return ("loader: a prevention with duration 'instant' or a duration written in `direction` is rejected (the original Dugtrio mistake)", () =>
        {
            var instant = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("P1", attackEffectsJson: "{\"type\":\"DamagePrevention\",\"direction\":\"incoming\",\"target\":\"self\",\"duration\":\"instant\"}")));
            Check.True(instant.Message.Contains("'instant' has no meaning"), instant.Message);
            var misplaced = Check.Throws<System.Text.Json.JsonException>(() => LoadJson(PokemonJson("P2", attackEffectsJson: "{\"type\":\"EffectPrevention\",\"direction\":\"opponentNextTurn\",\"target\":\"self\"}")));
            Check.True(misplaced.Message.Contains("'opponentNextTurn' is not a valid Direction") && misplaced.Message.Contains("incoming"), misplaced.Message);
        });

        yield return ("loader: passive abilities may only hold passive-capable effects, permanent, on themselves - and unknown usages are rejected", () =>
        {
            string Passive(string effect) => "{\"id\":\"p\",\"usage\":\"passive\",\"effects\":[" + effect + "]}";
            var notPassive = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("A", Passive("{\"type\":\"Damage\",\"amount\":10}"))));
            Check.True(notPassive.Message.Contains("cannot be used in a passive ability"), notPassive.Message);
            var timed = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("B", Passive("{\"type\":\"DamageModifier\",\"direction\":\"incoming\",\"binding\":\"instance\",\"amount\":-10,\"duration\":\"thisTurn\"}"))));
            Check.True(timed.Message.Contains("lasts as long as the card is in play"), timed.Message);
            var other = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("C", Passive("{\"type\":\"DamageModifier\",\"direction\":\"incoming\",\"target\":\"activeOpponent\",\"amount\":-10}"))));
            Check.True(other.Message.Contains("`target` must be omitted or 'self'"), other.Message);
            var usage = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("D", "{\"id\":\"p\",\"usage\":\"always\",\"effects\":[]}")));
            Check.True(usage.Message.Contains("unknown ability usage 'always'"), usage.Message);
            LoadJson(PokemonJson("Ok", Passive("{\"type\":\"DamageModifier\",\"direction\":\"incoming\",\"binding\":\"instance\",\"amount\":-10,\"duration\":\"permanent\"}")));
        });

        yield return ("loader: 'no weakness' is null/omitted (never \"\"), and a free attack is cost [] (never [null]); both are rejected at load, and a null weakness takes no weakness damage", () =>
        {
            var blank = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("W1").Replace("\"types\":[\"water\"]", "\"types\":[\"water\"],\"weakness\":\"\"")));
            Check.True(blank.Message.Contains("`weakness` is an empty string"), blank.Message);
            var nullCost = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("W2").Replace("\"cost\":[]", "\"cost\":[null]")));
            Check.True(nullCost.Message.Contains("`cost` contains a null or empty entry"), nullCost.Message);
            LoadJson(PokemonJson("W3").Replace("\"types\":[\"water\"]", "\"types\":[\"water\"],\"weakness\":null")); // null is fine

            var w = NewWorld(); // Gible is a Dragon: weakness null in the shipped data
            w.Put("p1", "Striker", "active");
            var gible = Real(w, "p2", "Gible", "active");
            Check.True(gible.Equals(gible) && w.Db.Get(gible.DefinitionKey).Pokemon!.Weakness == null);
            P1Attacks(w, "hit");
            Check.Eq(50, gible.Damage, "no weakness, so exactly the printed damage");
        });

        yield return ("data: every Pokemon type, weakness and attack-cost string in data/cards is one of the ten known types (spelling drift such as dark/darkness fails here)", () =>
        {
            var known = new HashSet<string> { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal", "dragon", "colorless" };
            var db = new CardDatabase(); LoadRealCards(db);
            var bad = new List<string>();
            foreach (var card in db.All())
            {
                var mon = card.InPlayPokemon; if (mon == null) continue;
                foreach (var t in mon.Types) if (!known.Contains(t)) bad.Add($"{card.Key} type '{t}'");
                if (mon.Weakness != null && !known.Contains(mon.Weakness)) bad.Add($"{card.Key} weakness '{mon.Weakness}'");
                foreach (var a in mon.Attacks) foreach (var c in a.Cost) if (!known.Contains(c)) bad.Add($"{card.Key}/{a.Id} cost '{c}'");
            }
            Check.True(bad.Count == 0, string.Join("; ", bad));
        });

        yield return ("loader: two cards with one set+id are rejected instead of one silently replacing the other", () =>
        {
            var db = LoadJson(PokemonJson("Same"));
            var ex = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("Same"), db));
            Check.True(ex.Message.Contains("Duplicate card key 'j:Same'"), ex.Message);
        });

        yield return ("a passive ability cannot be activated by a client", () =>
        {
            var w = NewWorld();
            var cloyster = Real(w, "p1", "Cloyster", "active");
            w.Put("p2", "Fire", "active"); // a settled game always has an Active Pokemon on both sides
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", cloyster.InstanceId, "shell-armor")));
        });

        yield return ("results: Damage exposes the damage actually dealt as a Count other effects can reference", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Striker", "active");
            var cloyster = Real(w, "p2", "Cloyster", "active");
            var ctx = w.Ctx("p1", w.P1.Active!.InstanceId) with { DeclaredOrigin = EffectOrigin.Attack, CurrentAttackCost = new() };
            var (last, _) = w.Run(ctx, E("Damage", "activeOpponent", amount: 30, id: "hit"));
            Check.Eq(20, last.Count, "30 - 10");
            Check.Eq(20, ctx.Results["hit"].Count);
        });

        // ================================================================== whole games

        yield return ("smoke: 30 seeded random games between decks built from the reviewed cards finish with no engine error and no illegal action", () =>
        {
            var reds = new (string, int)[] { ("Shellder", 2), ("Cloyster", 2), ("Froakie", 2), ("Frogadier", 2), ("Greninja", 2), ("Mr. Mime", 2), ("Dome Fossil", 2), ("Kabuto", 2), ("Poké Ball", 2), ("Potion", 2) };
            var blues = new (string, int)[] { ("Diglett", 2), ("Dugtrio", 2), ("Hitmonlee", 2), ("Meltan", 2), ("Melmetal", 2), ("Pheromosa", 2), ("Helix Fossil", 2), ("Omanyte", 2), ("Jynx", 2), ("Potion", 2) };
            int finished = 0;
            for (long seed = 1; seed <= 30; seed++)
            {
                CardInstance.ResetInstanceCounterForTests();
                var db = new CardDatabase(); LoadRealCards(db);
                var events = new PocketEngine.Events.EventBus(); var rng = new PocketEngine.Util.Rng(seed);
                var engine = new RulesEngine(LoadRuleset(), db, events, rng) { VerifyInvariants = true, AllowScenarios = true };
                List<DeckListEntry> Deck((string, int)[] cards) => cards.Select(c => new DeckListEntry(db.All().First(d => d.Name == c.Item1).Key, c.Item2)).ToList();
                var state = engine.StartGameState("g", new() { new("A", new() { "water", "psychic" }, Deck(reds)), new("B", new() { "fighting", "metal", "grass" }, Deck(blues)) }, seed, DeckRules.Scenario);
                var driver = new PocketEngine.Ai.GameDriver(engine, db, PocketEngine.Ai.GameDriver.AgentRng(seed));
                driver.Setup();
                driver.Run(800); // strict: a RuleViolation here is a bug - the agent only picks from GenerateLegalActions
                if (state.Status == GameStatus.Finished) finished++;
            }
            Check.True(finished >= 25, $"only {finished}/30 games finished");
        });
    }
}
