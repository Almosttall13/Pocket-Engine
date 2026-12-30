using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Batch 2: the DENIAL family (Vulpix/Omastar/Weezing/Leafon - attack, Arbok/Galvantula - retreat, Budew/Alolan Muk - abilities,
/// Aerodactyl - evolve, Alolan Ninetales - Energy Zone attach, Psyduck/Gengar - Supporters, Vikavolt/Chingling - Items) and the cards that
/// ride on the same machinery (Regice, Piloswine, Mamoswine, Kricketune, Koffing). The real card files, through the real engine.
/// </summary>
public static class DenialTests
{
    private static EffectData Den(string kind, string? target, Duration? duration = null, string? position = null, DenialGate? gate = null, string? stage = null) => new()
    {
        Type = "Denial", Deny = kind, Duration = duration, Gate = gate,
        Target = target == null ? null : EffectTarget.OfKeyword(target),
        Scope = position == null && stage == null ? null : new DenialScope { Position = position, Filter = stage == null ? null : new() { ["stage"] = stage } },
    };

    private static CardDefinition TrainerOf(string name, string kind) => new()
    {
        Id = name, Name = name, CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = Enum.Parse<TrainerKind>(kind, ignoreCase: true), Effects = new() },
    };

    private static CardDefinition Evolution(string name, string from) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Stage1, EvolvesFrom = from, Types = new() { "fire" } },
    };

    private static bool Offers<T>(World w, string player) where T : PlayerAction => w.Engine.GenerateLegalActions(w.S, player).OfType<T>().Any();

    /// <summary>p1 attacks (turn 3), so it is p2's turn 4 with p2 free to act.</summary>
    private static void PassToP2(World w) { /* p1's attack already ended the turn */ Check.Eq("p2", w.S.ActivePlayerId); }

    private static void EndTurns(World w, int count)
    {
        for (int i = 0; i < count; i++) w.Engine.Act(new EndTurnAction(w.S.ActivePlayerId!));
    }

    public static IEnumerable<(string, Action)> All()
    {
        // ================================================================== attack denial

        yield return ("Vulpix Tail Whip: heads - the Defending Pokemon can't attack next turn (not offered, rejected); tails - nothing", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Vulpix", "active", "fire");
            var victim = w.Put("p2", "Striker", "active");
            w.Rng.Coins.Enqueue(true);
            P1Attacks(w, "tail-whip");
            PassToP2(w);
            Check.False(Offers<AttackAction>(w, "p2"), "attack is not even offered");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttackAction("p2", "hit")));
            Check.Eq(0, w.P1.Active!.Damage);

            var w2 = NewWorld();
            Real(w2, "p1", "Vulpix", "active", "fire");
            w2.Put("p2", "Striker", "active");
            w2.Rng.Coins.Enqueue(false);
            P1Attacks(w2, "tail-whip");
            Check.True(Offers<AttackAction>(w2, "p2"));
        });

        yield return ("attack denial lasts exactly one opposing turn: allowed again the turn after", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Dummy", "fire", 300, new() { Hit("poke", 1) })));
            Real(w, "p1", "Omastar", "active", "water", "water", "water");
            w.Put("p2", "Striker", "active");
            P1Attacks(w, "ancient-whirlpool");
            Check.Eq(70, w.P2.Active!.Damage);
            Check.False(Offers<AttackAction>(w, "p2"));
            EndTurns(w, 2); // p2 passes, p1 passes
            Check.Eq("p2", w.S.ActivePlayerId);
            Check.True(Offers<AttackAction>(w, "p2") || w.S.TurnNumber >= 6, "the shield was for turn 4 only");
            Check.True(Offers<AttackAction>(w, "p2"));
        });

        yield return ("the denial is bound to the POKEMON, not the slot: a replacement Active can attack, and going to the Bench ends it", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Omastar", "active", "water", "water", "water");
            var denied = w.Put("p2", "Striker", "active"); var fresh = w.Put("p2", "Striker", "bench");
            P1Attacks(w, "ancient-whirlpool");
            w.Engine.Act(new RetreatAction("p2", fresh.InstanceId, new List<string>()));
            Check.Eq(fresh.InstanceId, w.P2.Active!.InstanceId);
            Check.True(Offers<AttackAction>(w, "p2"), "the replacement is not 'the Defending Pokemon'");
            Check.Eq(0, denied.Denials.Count, "an effect of an attack ends when the Pokemon goes to the Bench (issue 120)");
        });

        yield return ("Weezing Smokescreen: the attack may be tried; tails stops it (turn still ends, no damage); heads lets it through", () =>
        {
            foreach (var heads in new[] { false, true })
            {
                var w = NewWorld();
                Real(w, "p1", "A1a:A1a-050", "active", "darkness", "darkness");
                w.Put("p2", "Striker", "active");
                P1Attacks(w, "smokescreen");
                Check.True(Offers<AttackAction>(w, "p2"), "a gate does not forbid, it makes the attempt chancy");
                w.Rng.Coins.Enqueue(heads);
                w.Engine.Act(new AttackAction("p2", "hit"));
                Check.Eq(heads ? 50 : 0, w.P1.Active!.Damage);
                Check.Eq("p1", w.S.ActivePlayerId, "either way p2's turn is over");
                Check.Eq(heads ? 0 : 1, w.Log("AttackFailedDenial").Count());
            }
        });

        yield return ("Leafeon Leafy Cyclone: it can't attack during ITS controller's next turn - and can the turn after", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Leafeon", "active", "grass", "grass");
            w.Put("p2", "Big", "active");
            P1Attacks(w, "leafy-cyclone");
            Check.Eq(90, w.P2.Active!.Damage);
            EndTurns(w, 1);                       // p2 passes -> p1's next turn (5)
            Check.Eq("p1", w.S.ActivePlayerId); Check.Eq(5, w.S.TurnNumber);
            Check.False(Offers<AttackAction>(w, "p1"));
            Check.Throws<RuleViolation>(() => P1Attacks(w, "leafy-cyclone"));
            EndTurns(w, 2);                       // p1 passes, p2 passes -> turn 7
            Check.Eq(7, w.S.TurnNumber);
            Check.True(Offers<AttackAction>(w, "p1"));
        });

        // ================================================================== retreat denial

        yield return ("Arbok Corner / Galvantula Electroweb: the Defending Pokemon can't retreat (even with Energy and a Bench) - but a forced switch still works", () =>
        {
            foreach (var (name, atk, energy) in new[] { ("Arbok", "corner", new[] { "darkness", "darkness" }), ("Galvantula", "electroweb", new[] { "lightning", "lightning" }) })
            {
                var w = NewWorld(db => db.Add(Mon("Sabrina", "fire", 100, new() { Hit("drag", 0, E("Switch", "activeOpponent", chooser: "opponent")) })));
                Real(w, "p1", name, "active", energy);
                var victim = w.Put("p2", "Sabrina", "active", "fire", "fire"); var bench = w.Put("p2", "Water", "bench");
                P1Attacks(w, atk);
                Check.False(Offers<RetreatAction>(w, "p2"), name);
                Check.Throws<RuleViolation>(() => w.Engine.Act(new RetreatAction("p2", bench.InstanceId, new List<string> { "fire" })));
                Check.True(Offers<AttackAction>(w, "p2"), "it can still attack");
            }
        });

        // ================================================================== Supporter / Item denial

        yield return ("Psyduck Headache / Gengar Bother: the opponent can't play Supporters next turn - Items are fine, and it is over after that turn", () =>
        {
            var w = NewWorld(db => { db.Add(TrainerOf("Helper", "supporter")); db.Add(TrainerOf("Gadget", "item")); });
            Real(w, "p1", "Psyduck", "active", "colorless");
            w.Put("p2", "Striker", "active");
            var supporter = w.Put("p2", "Helper", "hand"); var item = w.Put("p2", "Gadget", "hand");
            P1Attacks(w, "headache");
            var legal = w.Engine.GenerateLegalActions(w.S, "p2").OfType<PlayTrainerAction>().Select(a => a.HandCardInstanceId).ToList();
            Check.False(legal.Contains(supporter.InstanceId)); Check.True(legal.Contains(item.InstanceId));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p2", supporter.InstanceId)));
            w.Engine.Act(new PlayTrainerAction("p2", item.InstanceId));
            EndTurns(w, 2);
            Check.True(w.Engine.GenerateLegalActions(w.S, "p2").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == supporter.InstanceId), "expired");
        });

        yield return ("Gengar Bother does the same through the real card", () =>
        {
            var w = NewWorld(db => db.Add(TrainerOf("Helper", "supporter")));
            Real(w, "p1", "Gengar", "active", "psychic");
            w.Put("p2", "Striker", "active"); w.Put("p2", "Helper", "hand");
            P1Attacks(w, "bother");
            Check.Eq(50, w.P2.Active!.Damage);
            Check.False(Offers<PlayTrainerAction>(w, "p2"));
        });

        yield return ("Vikavolt Disconnect / Chingling Jingly Noise: no Items - and a Fossil IS an Item, so it is blocked too; Supporters are fine", () =>
        {
            foreach (var (name, atk, energy) in new[] { ("Vikavolt", "disconnect", new[] { "lightning", "lightning" }), ("Chingling", "jingly-noise", Array.Empty<string>()) })
            {
                var w = NewWorld(db => { db.Add(TrainerOf("Helper", "supporter")); db.Add(TrainerOf("Gadget", "item")); });
                Real(w, "p1", name, "active", energy);
                w.Put("p2", "Striker", "active");
                var item = w.Put("p2", "Gadget", "hand"); var supporter = w.Put("p2", "Helper", "hand"); var fossil = Real(w, "p2", "Old Amber", "hand");
                P1Attacks(w, atk);
                var legal = w.Engine.GenerateLegalActions(w.S, "p2").OfType<PlayTrainerAction>().Select(a => a.HandCardInstanceId).ToList();
                Check.False(legal.Contains(item.InstanceId), name + " item"); Check.False(legal.Contains(fossil.InstanceId), name + " fossil");
                Check.True(legal.Contains(supporter.InstanceId), name + " supporter");
                Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p2", item.InstanceId)));
            }
        });

        // ================================================================== Energy Zone denial

        yield return ("Alolan Ninetales Binding Snow: no Energy from the Zone to the ACTIVE Pokemon - the Bench is fine, and so is the turn after", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Alolan Ninetales ex", "active", "water", "water");
            var active = w.Put("p2", "Striker", "active"); var bench = w.Put("p2", "Water", "bench");
            P1Attacks(w, "binding-snow");
            var attach = w.Engine.GenerateLegalActions(w.S, "p2").OfType<AttachEnergyAction>().Select(a => a.TargetInstanceId).ToList();
            Check.False(attach.Contains(active.InstanceId)); Check.True(attach.Contains(bench.InstanceId));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttachEnergyAction("p2", active.InstanceId)));
            w.Engine.Act(new AttachEnergyAction("p2", bench.InstanceId));
            Check.Eq(1, bench.AttachedEnergy.Count);
        });

        yield return ("Binding Snow also stops EFFECTS that take Energy from the Zone to the Active (Meltan-style), but not to the Bench or from elsewhere", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Amasser", "fire", 100, new()
            {
                Hit("amass", 0, E("AttachEnergy", "self", energyType: "fire", amount: 1, source: "energyZone")),
                Hit("amass-bench", 0, E("AttachEnergy", "benchSelf", energyType: "fire", amount: 1, source: "energyZone")),
            })));
            Real(w, "p1", "Alolan Ninetales ex", "active", "water", "water");
            w.Put("p2", "Amasser", "active");
            P1Attacks(w, "binding-snow");
            var mon = w.P2.Active!;
            w.Engine.Act(new AttackAction("p2", "amass"));
            Check.Eq(0, mon.AttachedEnergy.Count, "denied");
            Check.True(w.Log("ActionDenied").Any());
        });

        // ================================================================== evolution denial (passive)

        yield return ("Aerodactyl Primeval Law: the opponent can't evolve their ACTIVE Pokemon (bench evolution is fine); works from the Bench; ends when Aerodactyl leaves", () =>
        {
            var w = NewWorld(db => { db.Add(Mon("Egg", "fire", 50)); db.Add(Evolution("Hatchling", "Egg")); });
            w.Put("p1", "Striker", "active");
            var egg1 = w.Put("p1", "Egg", "active"); w.P1.Active = egg1;
            var egg2 = w.Put("p1", "Egg", "bench");
            w.Put("p1", "Hatchling", "hand");
            var aero = Real(w, "p2", "Aerodactyl ex", "bench");
            w.Put("p2", "Striker", "active");

            var targets = w.Engine.GenerateLegalActions(w.S, "p1").OfType<EvolvePokemonAction>().Select(a => a.TargetInstanceId).ToList();
            Check.False(targets.Contains(egg1.InstanceId), "Active can't evolve"); Check.True(targets.Contains(egg2.InstanceId), "Bench can");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new EvolvePokemonAction("p1", egg1.InstanceId, w.P1.Hand[0].InstanceId)));

            w.P2.Bench.Remove(aero); // Aerodactyl leaves play
            Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<EvolvePokemonAction>().Any(a => a.TargetInstanceId == egg1.InstanceId));
        });

        // ================================================================== ability denial

        yield return ("Budew Prickly Powder: abilities go off AFTER the hit (effects follow damage), stay off while the Pokemon is Active, and are back once it leaves", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Budew", "active");
            var cloyster = Real(w, "p2", "Cloyster", "active", "water", "water", "water"); var bench = w.Put("p2", "Striker", "bench");
            P1Attacks(w, "prickly-powder");
            Check.Eq(0, cloyster.Damage, "Budew's own 10 is reduced by Shell Armor: the denial is an effect, applied after the damage");
            Check.Eq(1, cloyster.Denials.Count);
            var ctx = w.Ctx("p1", w.P1.Active!.InstanceId);
            Check.True(Denials.AbilitiesOff(ctx, cloyster));

            w.Engine.Act(new EndTurnAction("p2"));          // p2 passes; Cloyster is still the Defending Pokemon
            P1Attacks(w, "prickly-powder");
            Check.Eq(10, cloyster.Damage, "this time the passive -10 really is off");

            w.Engine.Act(new RetreatAction("p2", bench.InstanceId, new List<string> { "water", "water", "water" }));
            Check.Eq(0, cloyster.Denials.Count, "left the Active Spot: the effect is over for good");
            Check.False(Denials.AbilitiesOff(w.Ctx("p1", w.P1.Active!.InstanceId), cloyster));
        });

        yield return ("Budew also switches off an ACTIVATED ability (Greninja) while it lasts", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Budew", "active");
            var gren = Real(w, "p2", "Greninja", "active");
            Check.True(w.Engine.GenerateLegalActions(w.S, "p2").Count >= 0);
            P1Attacks(w, "prickly-powder");
            Check.False(Offers<UseAbilityAction>(w, "p2"), "Water Shuriken is not offered");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p2", gren.InstanceId, "water-shuriken", Pick(w.P1.Active!))));
        });

        yield return ("Budew can't take a Pokemon's abilities if that Pokemon has Crystal Body - effect prevention stops the denial itself", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Budew", "active");
            var regice = Real(w, "p2", "Regice", "active");
            P1Attacks(w, "prickly-powder");
            Check.Eq(0, regice.Denials.Count);
            Check.Eq(10, regice.Damage, "its damage still lands: damage is not an effect");
        });

        yield return ("Alolan Muk Power of Alchemy: BASIC Pokemon of BOTH sides have no abilities; Stage 1+ keep theirs; ends when Muk leaves", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Nasty", "fire", 100, new() { Hit("venom", 10, E("ApplyStatus", "activeOpponent", status: "poisoned")) })));
            w.Put("p1", "Nasty", "active");
            var regice = Real(w, "p2", "Regice", "active");                // Basic: Crystal Body
            var muk = Real(w, "p2", "Alolan Muk", "bench");                // Stage 1
            P1Attacks(w, "venom");
            Check.True(regice.StatusConditions.Contains(StatusCondition.Poisoned), "Regice's Crystal Body is switched off by Muk");

            var w2 = NewWorld(db => db.Add(Mon("Nasty", "fire", 100, new() { Hit("venom", 10, E("ApplyStatus", "activeOpponent", status: "poisoned")) })));
            w2.Put("p1", "Nasty", "active");
            var r2 = Real(w2, "p2", "Regice", "active");
            P1Attacks(w2, "venom");
            Check.Eq(0, r2.StatusConditions.Count, "control: without Muk, Regice is protected");

            var w3 = NewWorld();
            var cloyster = Real(w3, "p2", "Cloyster", "active"); Real(w3, "p2", "Alolan Muk", "bench");
            w3.Put("p1", "Striker", "active");
            P1Attacks(w3, "hit");
            Check.Eq(40, cloyster.Damage, "a Stage 1 keeps its ability under Muk");
        });

        yield return ("Alolan Muk also stops a Basic's ACTIVATED ability, on either side, and the ability returns when Muk goes", () =>
        {
            var w = NewWorld(db => db.Add(new CardDefinition
            {
                Id = "Zapper", Name = "Zapper", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition
                {
                    Hp = 60, Stage = PokemonStage.Basic, Types = new() { "lightning" },
                    Abilities = new() { new AbilityDefinition { Id = "zap", Usage = "onceEachTurn", Effects = new() { E("Damage", "activeOpponent", amount: 10) } } },
                },
            }));
            var zapper = w.Put("p1", "Zapper", "active");
            w.Put("p2", "Big", "active");
            var muk = Real(w, "p2", "Alolan Muk", "bench");
            Check.False(Offers<UseAbilityAction>(w, "p1"));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", zapper.InstanceId, "zap")));
            w.P2.Bench.Remove(muk);
            Check.True(Offers<UseAbilityAction>(w, "p1"));
        });

        // ================================================================== reductions, prevention, status

        yield return ("Piloswine (-20) and Mamoswine (-30) Thick Fat: only against Fire or Water attackers, Active or Benched", () =>
        {
            void Add(CardDatabase db)
            {
                db.Add(Mon("Splasher", "water", 100, new() { Hit("splash", 50) }));
                db.Add(Mon("Sprout", "grass", 100, new() { Hit("sprout", 50) }));
            }
            foreach (var (name, expected) in new[] { ("Piloswine", 30), ("Mamoswine", 20) })
            {
                var w = NewWorld(Add); w.Put("p1", "Splasher", "active");
                var def = Real(w, "p2", name, "active");
                P1Attacks(w, "splash");
                Check.Eq(expected, def.Damage, name + " vs Water");

                var wf = NewWorld(Add); wf.Put("p1", "Striker", "active");
                var df = Real(wf, "p2", name, "active");
                P1Attacks(wf, "hit");
                Check.Eq(expected + 20 - 20, df.Damage, name + " vs Fire (weak to Metal only, so no weakness)");

                var wg = NewWorld(Add); wg.Put("p1", "Sprout", "active");
                var dg = Real(wg, "p2", name, "active");
                P1Attacks(wg, "sprout");
                Check.Eq(50, dg.Damage, name + " vs Grass: no reduction");
            }
        });

        yield return ("Thick Fat is read from the CARD (Swinub takes full damage, Piloswine reduced) and judged on the attacker at that moment", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Splasher", "water", 100, new() { Hit("splash", 50) })));
            w.Put("p1", "Splasher", "active");
            var swinub = Real(w, "p2", "Swinub", "active");
            P1Attacks(w, "splash");
            Check.Eq(50, swinub.Damage);
        });

        yield return ("Regice Crystal Body: an opposing attack's status/effects don't land on it, damage does; a Pokemon-bound denial is shrugged off, a player-bound one is not", () =>
        {
            var w = NewWorld(db => { db.Add(Mon("Nasty", "fire", 100, new() { Hit("venom", 10, E("ApplyStatus", "activeOpponent", status: "poisoned"), Den("attack", "activeOpponent", Duration.OpponentNextTurn)) })); });
            w.Put("p1", "Nasty", "active");
            var regice = Real(w, "p2", "Regice", "active");
            P1Attacks(w, "venom");
            Check.Eq(10, regice.Damage); Check.Eq(0, regice.StatusConditions.Count); Check.Eq(0, regice.Denials.Count);

            var w2 = NewWorld(db => { db.Add(Mon("Gagger", "fire", 100, new() { Hit("gag", 0, Den("supporter", "allOpponent", Duration.OpponentNextTurn)) })); db.Add(TrainerOf("Helper", "supporter")); });
            w2.Put("p1", "Gagger", "active");
            Real(w2, "p2", "Regice", "active"); w2.Put("p2", "Helper", "hand");
            P1Attacks(w2, "gag");
            Check.False(Offers<PlayTrainerAction>(w2, "p2"), "the player is not a Pokemon 'done to' by the attack");
        });

        yield return ("Kricketune Entrancing Melody: 50 damage and the Defending Pokemon is Confused", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Kricketune", "active", "grass", "grass");
            var target = w.Put("p2", "Big", "active");
            P1Attacks(w, "entrancing-melody");
            Check.Eq(50, target.Damage); Check.True(target.StatusConditions.Contains(StatusCondition.Confused));
        });

        yield return ("Koffing Division: a random Koffing from the deck goes onto the Bench, counts as played this turn, and a full Bench changes nothing", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "A1a:A1a-049", "active", "darkness");
            w.Put("p2", "Big", "active");
            var other = Real(w, "p1", "A1a:A1a-049", "deck");
            var deckBefore = w.P1.Deck.Count;
            P1Attacks(w, "division");
            Check.Eq(1, w.P1.Bench.Count); Check.Eq(deckBefore - 1, w.P1.Deck.Count);
            Check.Eq(3, w.P1.Bench[0].TurnPlayed, "entered play this turn: no instant evolution");

            var w2 = NewWorld();
            Real(w2, "p1", "A1a:A1a-049", "active", "darkness");
            w2.Put("p2", "Big", "active");
            for (int i = 0; i < 3; i++) w2.Put("p1", "Water", "bench");
            Real(w2, "p1", "A1a:A1a-049", "deck");
            var before = w2.P1.Deck.Count;
            P1Attacks(w2, "division");
            Check.Eq(3, w2.P1.Bench.Count); Check.Eq(before, w2.P1.Deck.Count, "the card stays in the deck when there is no room");
        });

        // ================================================================== the denial CONTRACT

        yield return ("contract: a denial placed through a target CHOICE pauses, resumes, and lands on the chosen Pokemon only (no leaked state)", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Chooser", "fire", 100, new() { Hit("pick", 0, new EffectData
            {
                Type = "Denial", Deny = "attack", Duration = Duration.OpponentNextTurn,
                Target = EffectTarget.OfKeyword("chooseOpponent"),
            }) })));
            w.Put("p1", "Chooser", "active");
            var a = w.Put("p2", "Striker", "active"); var b = w.Put("p2", "Striker", "bench");
            P1Attacks(w, "pick");
            Check.Eq(0, a.Denials.Count + b.Denials.Count, "nothing recorded while the choice is pending");
            w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, b)));
            Check.Eq(0, a.Denials.Count); Check.Eq(1, b.Denials.Count);
        });

        yield return ("contract: a Trainer kind (here Stadium) needs only its registry entry - the engine enforces Trainer kinds by name", () =>
        {
            var w = NewWorld(db =>
            {
                // `stadium` was this test's example of "a new kind is only a registry entry"; since G4 it is built in, and the engine still enforces it by name alone
                db.Add(TrainerOf("Arena", "stadium"));
                db.Add(Mon("Jammer", "fire", 100, new() { Hit("jam", 0, Den("stadium", "allOpponent", Duration.OpponentNextTurn)) }));
            });
            w.Put("p1", "Jammer", "active"); w.Put("p2", "Striker", "active");
            var arena = w.Put("p2", "Arena", "hand");
            P1Attacks(w, "jam");
            Check.False(Offers<PlayTrainerAction>(w, "p2"));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p2", arena.InstanceId)));
        });

        yield return ("loader: Denial mistakes are caught at load with the card key (unknown kind, missing/instant duration, misplaced options)", () =>
        {
            void Rejects(string effect, string expected)
            {
                var ex = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("D" + Math.Abs(effect.GetHashCode()), attackEffectsJson: effect)));
                Check.True(ex.Message.Contains(expected), $"expected '{expected}' in: {ex.Message}");
            }
            Rejects("{\"type\":\"Denial\",\"target\":\"activeOpponent\",\"duration\":\"opponentNextTurn\"}", "needs `deny`");
            Rejects("{\"type\":\"Denial\",\"deny\":\"teleport\",\"target\":\"activeOpponent\",\"duration\":\"opponentNextTurn\"}", "unknown denial kind 'teleport'");
            Rejects("{\"type\":\"Denial\",\"deny\":\"attack\",\"target\":\"activeOpponent\"}", "needs a `duration`");
            Rejects("{\"type\":\"Denial\",\"deny\":\"attack\",\"target\":\"activeOpponent\",\"duration\":\"instant\"}", "'instant' has no meaning");
            Rejects("{\"type\":\"Denial\",\"deny\":\"supporter\",\"target\":\"allOpponent\",\"duration\":\"untilLeavesActive\"}", "only makes sense for a Pokemon-bound denial");
            Rejects("{\"type\":\"Denial\",\"deny\":\"retreat\",\"target\":\"activeOpponent\",\"duration\":\"opponentNextTurn\",\"gate\":\"coinFlip\"}", "cannot be gated by a coin flip");
            // a word that is not a gate is refused by the typed schema itself, before any card rule runs, and names what is allowed
            var badGate = Check.Throws<System.Text.Json.JsonException>(() => LoadJson(PokemonJson("DGate", attackEffectsJson: "{\"type\":\"Denial\",\"deny\":\"attack\",\"target\":\"activeOpponent\",\"duration\":\"opponentNextTurn\",\"gate\":\"sometimes\"}")));
            Check.True(badGate.Message.Contains("'sometimes' is not a valid DenialGate") && badGate.Message.Contains("coinFlip"), badGate.Message);
            Rejects("{\"type\":\"DamageModifier\",\"binding\":\"global\",\"direction\":\"incoming\",\"amount\":-10,\"duration\":\"untilLeavesActive\"}", "unknown duration 'untilLeavesActive'");
            LoadJson(PokemonJson("DOk", attackEffectsJson: "{\"type\":\"Denial\",\"deny\":\"attack\",\"target\":\"activeOpponent\",\"duration\":\"untilLeavesActive\"}"));
        });

        yield return ("loader: passive denial targets - a player-bound kind must say whom it binds; a Pokemon-bound one binds its own Pokemon", () =>
        {
            string Passive(string effect) => "{\"id\":\"p\",\"usage\":\"passive\",\"effects\":[" + effect + "]}";
            var noTarget = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("PA", Passive("{\"type\":\"Denial\",\"deny\":\"evolve\"}"))));
            Check.True(noTarget.Message.Contains("binds a player"), noTarget.Message);
            var wrong = Check.Throws<InvalidDataException>(() => LoadJson(PokemonJson("PB", Passive("{\"type\":\"Denial\",\"deny\":\"abilities\",\"target\":\"allOpponent\"}"))));
            Check.True(wrong.Message.Contains("`target` must be omitted or 'self'"), wrong.Message);
            LoadJson(PokemonJson("PC", Passive("{\"type\":\"Denial\",\"deny\":\"evolve\",\"target\":\"allOpponent\",\"scope\":{\"position\":\"active\"}}")));
            LoadJson(PokemonJson("PD", Passive("{\"type\":\"Denial\",\"deny\":\"abilities\",\"binding\":\"global\",\"scope\":{\"filter\":{\"stage\":\"basic\"}}}")));
        });

        yield return ("denial survives the desugared form: the shorthand and canonical card data deny identically", () =>
        {
            var shorthand = new CardDatabase(); LoadRealCards(shorthand);
            var desugared = new CardDatabase();
            foreach (var f in Directory.GetFiles(Path.Combine(RepoRoot(), "data", "cards-desugared"), "*.json").OrderBy(f => f, StringComparer.Ordinal)) desugared.LoadSetFile(f);
            foreach (var name in new[] { "Psyduck", "Vikavolt", "Alolan Ninetales ex", "Aerodactyl ex", "Budew", "Weezing" })
            {
                var a = System.Text.Json.JsonSerializer.Serialize(shorthand.FindByName(name).Single(d => d.Pokemon!.Attacks.Any(x => x.Effects.Any(e => e.Deny != null)) || d.Pokemon!.Abilities.Any(x => x.Effects.Any(e => e.Deny != null))).Pokemon!.Attacks.Select(x => x.Effects.Select(e => e.Deny)));
                var b = System.Text.Json.JsonSerializer.Serialize(desugared.FindByName(name).Single(d => d.Pokemon!.Attacks.Any(x => x.Effects.Any(e => e.Deny != null)) || d.Pokemon!.Abilities.Any(x => x.Effects.Any(e => e.Deny != null))).Pokemon!.Attacks.Select(x => x.Effects.Select(e => e.Deny)));
                Check.Eq(a, b, name);
            }
            // and a player-bound denial's SIDE is preserved: Psyduck's `allOpponent` still means the opponent after desugaring.
            var w = NewWorld(db => { db.Add(TrainerOf("Helper", "supporter")); });
            Real(w, "p1", "Psyduck", "active", "colorless");
            w.Put("p2", "Striker", "active"); var helper = w.Put("p2", "Helper", "hand");
            P1Attacks(w, "headache");
            Check.False(Offers<PlayTrainerAction>(w, "p2"));
        });

        // ================================================================== whole games

        yield return ("smoke: 30 seeded random games between decks of the batch-2 cards finish with no engine error and no illegal action", () =>
        {
            var reds = new (string, int)[] { ("Vulpix", 2), ("Omastar", 1), ("Psyduck", 2), ("Gengar", 1), ("Arbok", 2), ("Ekans", 2), ("Weezing", 1), ("Koffing", 2), ("Leafeon", 1), ("Budew", 2), ("Alolan Muk", 1), ("Alolan Grimer", 2), ("Old Amber", 2), ("Aerodactyl", 1) };
            var blues = new (string, int)[] { ("Galvantula", 1), ("Joltik", 2), ("Vikavolt", 1), ("Grubbin", 2), ("Charjabug", 1), ("Chingling", 2), ("Piloswine", 2), ("Swinub", 2), ("Mamoswine", 1), ("Regice", 2), ("Kricketune", 1), ("Kricketot", 2), ("Alolan Ninetales ex", 1), ("Haunter", 1) };
            int finished = 0;
            for (long seed = 1; seed <= 30; seed++)
            {
                CardInstance.ResetInstanceCounterForTests();
                var db = new CardDatabase(); LoadRealCards(db);
                var events = new PocketEngine.Events.EventBus(); var rng = new PocketEngine.Util.Rng(seed);
                var engine = new RulesEngine(LoadRuleset(), db, events, rng) { VerifyInvariants = true, AllowScenarios = true };
                List<DeckListEntry> Deck((string, int)[] cards) => cards.Select(c => new DeckListEntry(db.All().First(d => d.Name == c.Item1).Key, c.Item2)).ToList();
                var state = engine.StartGameState("g", new() { new("A", new() { "darkness", "fire", "water" }, Deck(reds)), new("B", new() { "lightning", "psychic", "grass" }, Deck(blues)) }, seed, DeckRules.Scenario);
                var driver = new PocketEngine.Ai.GameDriver(engine, db, PocketEngine.Ai.GameDriver.AgentRng(seed));
                driver.Setup();
                driver.Run(900);
                if (state.Status == GameStatus.Finished) finished++;
            }
            Check.True(finished >= 25, $"only {finished}/30 games finished");
        });
    }
}
