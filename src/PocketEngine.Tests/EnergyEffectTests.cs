using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>The energy-manipulation cards from data/cards/review-needed, run as the REAL card files through the real engine.</summary>
public static class EnergyEffectTests
{
    private static void Play(World w, CardInstance trainer, ChoiceData? choice = null) => w.Engine.Act(new PlayTrainerAction("p1", trainer.InstanceId, choice));
    private static ChoiceData Sel(params string[] ids) => new() { Selected = ids.Select(i => new Candidate(i)).ToArray() };

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Gyarados Hyper Beam discards 1 random Energy from the Defending Pokemon, into its owner's Energy Discard Pile", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Gyarados", "active", "water", "water", "water", "water");
            var def = w.Put("p2", "Big", "active", "fire", "water");
            P1Attacks(w, "hyper-beam");
            Check.Eq(1, def.AttachedEnergy.Count);
            Check.Eq(1, w.P2.EnergyDiscard.Count);
            Check.Eq(100, def.Damage);
        });

        yield return ("Mawile Crunch discards an Energy only on heads", () =>
        {
            foreach (var heads in new[] { true, false })
            {
                var w = NewWorld();
                Real(w, "p1", "A1:A1-178", "active", "metal");
                var def = w.Put("p2", "Big", "active", "fire");
                w.Rng.Coins.Enqueue(heads);
                P1Attacks(w, "crunch");
                Check.Eq(heads ? 0 : 1, def.AttachedEnergy.Count);
                Check.Eq(20, def.Damage);
            }
        });

        yield return ("Yanmega ex and Magnezone discard Energy from themselves after the damage", () =>
        {
            var w = NewWorld();
            var y = Real(w, "p1", "A2:A2-007", "active", "fire", "grass", "water", "grass");
            var def = w.Put("p2", "Big", "active");
            P1Attacks(w, "air-slash");
            Check.Eq(3, y.AttachedEnergy.Count); Check.Eq(1, w.P1.EnergyDiscard.Count); Check.Eq(120, def.Damage);
            Check.Seq(new[] { "fire", "grass", "grass", "water" },
                y.AttachedEnergy.Concat(w.P1.EnergyDiscard).Order());

            var w2 = NewWorld();
            var m = Real(w2, "p1", "A2:A2-053", "active", "fire", "lightning", "water");
            var defender = w2.Put("p2", "Big", "active");
            P1Attacks(w2, "thunder-blast");
            Check.Seq(new[] { "fire", "water" }, m.AttachedEnergy);
            Check.Eq("lightning", w2.P1.EnergyDiscard.Single());
            Check.Eq(110, defender.Damage);
        });

        yield return ("Camerupt: flips 3 coins, discards that many Fire Energy from itself, +30 damage for each one discarded", () =>
        {
            var w = NewWorld();
            var c = Real(w, "p1", "B3:B3-022", "active", "fire", "fire", "fire", "water");
            var def = w.Put("p2", "Big", "active");
            foreach (var h in new[] { true, true, false }) w.Rng.Coins.Enqueue(h);
            P1Attacks(w, "eruption");
            Check.Eq(2, c.AttachedEnergy.Count, "2 heads discards 2 of the 3 Fire Energy");
            Check.Seq(new[] { "fire", "water" }, c.AttachedEnergy);
            Check.Eq(2, w.P1.EnergyDiscard.Count);
            Check.Eq(60 + 2 * 30, def.Damage);
        });

        yield return ("Camerupt with exactly three Fire Energy can discard them all on three heads", () =>
        {
            var w = NewWorld();
            var c = Real(w, "p1", "B3:B3-022", "active", "fire", "fire", "fire");
            var def = w.Put("p2", "Big", "active");
            P1Attacks(w, "eruption"); // all heads: 3 flips, 3 discards (cost exactly paid)
            Check.Eq(0, c.AttachedEnergy.Count);
            Check.Eq(60 + 90, def.Damage);
        });

        yield return ("Numel Knock Away: +30 damage on heads, flipped once", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "Numel", "active", "fire", "fire");
            var def = w.Put("p2", "Big", "active");
            int before = w.Rng.ChanceCalls;
            P1Attacks(w, "knock-away");
            Check.Eq(50, def.Damage); Check.Eq(1, w.Rng.ChanceCalls - before);
        });

        yield return ("Swanna: after the attack, moves its Energy to a chosen Benched Pokemon (pauses for the destination, no coin re-flip)", () =>
        {
            var w = NewWorld();
            var s = Real(w, "p1", "A4:A4-063", "active", "water", "water");
            var b1 = w.Put("p1", "Fire", "bench"); var b2 = w.Put("p1", "Water", "bench");
            var def = w.Put("p2", "Big", "active");
            P1Attacks(w, "feathery-cyclone");
            Check.Eq(60, def.Damage, "the damage already landed before the pause");
            Check.True(w.S.PendingChoice != null, "waiting for the bench choice");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b2.InstanceId)));
            Check.Eq(0, s.AttachedEnergy.Count); Check.Eq(2, b2.AttachedEnergy.Count); Check.Eq(0, b1.AttachedEnergy.Count);
            Check.True(w.S.PendingChoice == null);
        });

        yield return ("Tyranitar Energy Plunder: moves every Darkness Energy from the Bench to itself, once a turn", () =>
        {
            var w = NewWorld();
            var t = Real(w, "p1", "Tyranitar", "active");
            var b1 = w.Put("p1", "Fire", "bench", "darkness", "fire"); var b2 = w.Put("p1", "Fire", "bench", "darkness", "darkness");
            w.Put("p2", "Big", "active");
            w.Engine.Act(new UseAbilityAction("p1", t.InstanceId, "energy-plunder"));
            Check.Eq(3, t.AttachedEnergy.Count(e => e == "darkness"));
            Check.Seq(new[] { "fire" }, b1.AttachedEnergy); Check.Eq(0, b2.AttachedEnergy.Count);
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", t.InstanceId, "energy-plunder")));
        });

        yield return ("Elemental Switch moves a Fire/Water/Lightning Energy from the Bench to the Active Pokemon", () =>
        {
            var w = NewWorld();
            var a = w.Put("p1", "Fire", "active");
            var b = w.Put("p1", "Water", "bench", "grass", "water");
            w.Put("p2", "Big", "active");
            var card = Real(w, "p1", "A4:A4-151", "hand");
            Play(w, card, Sel(CandidateIds.Pokemon(b.InstanceId)));
            Check.Seq(new[] { "water" }, a.AttachedEnergy);
            Check.Seq(new[] { "grass" }, b.AttachedEnergy);
        });

        yield return ("Dawn moves 1 Energy from the Bench to the Active Pokemon", () =>
        {
            var w = NewWorld();
            var a = w.Put("p1", "Fire", "active");
            var b = w.Put("p1", "Water", "bench", "water");
            w.Put("p2", "Big", "active");
            var card = Real(w, "p1", "A2:A2-154", "hand");
            Play(w, card, Sel(CandidateIds.Pokemon(b.InstanceId)));
            Check.Seq(new[] { "water" }, a.AttachedEnergy); Check.Eq(0, b.AttachedEnergy.Count);
        });

        yield return ("Flame Patch attaches a Fire Energy from the Energy Discard Pile to the Active Fire Pokemon", () =>
        {
            var w = NewWorld();
            var a = w.Put("p1", "Fire", "active");
            w.P1.EnergyDiscard.AddRange(new[] { "water", "fire" });
            w.Put("p2", "Big", "active");
            Play(w, Real(w, "p1", "B1:B1-217", "hand"));
            Check.Seq(new[] { "fire" }, a.AttachedEnergy);
            Check.Seq(new[] { "water" }, w.P1.EnergyDiscard);
        });

        yield return ("Volkner attaches 2 Lightning Energy from the Energy Discard Pile to an Electivire / Luxray", () =>
        {
            var w = NewWorld(db => db.Add(Mon("Luxray", "lightning", 150)));
            var lux = w.Put("p1", "Luxray", "bench");
            w.Put("p1", "Fire", "active");
            w.P1.EnergyDiscard.AddRange(new[] { "lightning", "lightning", "lightning" });
            w.Put("p2", "Big", "active");
            Play(w, Real(w, "p1", "A2:A2-153", "hand"), Sel(CandidateIds.Pokemon(lux.InstanceId)));
            Check.Eq(2, lux.AttachedEnergy.Count(e => e == "lightning"));
            Check.Eq(1, w.P1.EnergyDiscard.Count);
        });

        yield return ("Retreat and KO send Energy to the owner's Energy Discard Pile", () =>
        {
            var w = NewWorld();
            w.Put("p1", "Fire", "active", "fire", "water");
            w.Put("p1", "Water", "bench");
            var frail = w.Put("p2", "Frail", "active", "water", "grass");
            ((IEffectHost)w.Engine).RemovePokemonFromBoard("p2", frail.InstanceId, true);
            Check.Eq(2, w.P2.EnergyDiscard.Count);
        });

        yield return ("Serperior Jungle Totem doubles Grass Energy only for Grass Pokémon and does not stack", () =>
        {
            var w = NewWorld();
            Real(w, "p1", "A1a:A1a-006", "active", "grass", "grass");
            w.Put("p2", "Big", "active");
            P1Attacks(w, "solar-beam");
            Check.Eq(70, w.P2.Active!.Damage);

            var w2 = NewWorld();
            Real(w2, "p1", "A1a:A1a-006", "active", "grass");
            Real(w2, "p1", "A1a:A1a-006", "bench");
            w2.Put("p2", "Big", "active");
            Check.Throws<RuleViolation>(() => P1Attacks(w2, "solar-beam"));

            var w3 = NewWorld(db => db.Add(Mon("NonGrass", "fire", 100,
                new() { new AttackDefinition { Id = "test", Cost = new() { "colorless", "colorless" }, Damage = 10 } })));
            w3.Put("p1", "NonGrass", "active", "grass");
            Real(w3, "p1", "A1a:A1a-006", "bench");
            w3.Put("p2", "Big", "active");
            Check.Throws<RuleViolation>(() => P1Attacks(w3, "test"));
        });

        yield return ("Loader: a passive-only primitive in an attack is rejected; a dangling ref in an amount is rejected", () =>
        {
            Check.Throws<InvalidDataException>(() => new CardDatabase().Add(Mon("Bad", "fire", 100, new() { Hit("x", 0, new EffectData { Type = "EnergyMultiplier", EnergyType = Model.EnergyType.Grass, Multiplier = 2 }) })));
            Check.Throws<InvalidDataException>(() => new CardDatabase().Add(Mon("Bad2", "fire", 100, new() { Hit("x", 0, new EffectData { Type = "EnergyDiscard", Amount = NumberOrKeyword.OfRef("nope") }) })));
        });

        yield return ("Every review-needed card file loads", () =>
        {
            var folder = Path.Combine(CardsDir, CardDatabase.ReviewNeededFolder);
            if (!Directory.Exists(folder)) return;
            // Review cards may evolve from released cards (for example, promo Mega Dragonite ex from Dragonair).
            var db = CardDatabase.FromDirectory(CardsDir, CardDatabase.Unreleased.ReviewNeeded);
            int expected = Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories)
                .Sum(file => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!["cards"]!.AsArray().Count);
            Check.Eq(TestData.Released.All().Count + expected, db.All().Count);
        });
    }
}
