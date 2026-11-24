using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using System.Text.Json;
using System.Text.Json.Serialization;
using static PocketEngine.Tests.ReviewedCardTests;

namespace PocketEngine.Tests;

/// <summary>
/// C1 promo set P-C (Round 4): each card PLAYED as its real file from `data/cards/review-needed`. Rows follow the PRINTED text (data/reference/cards.json), not the encoding.
/// Five P-C cards are reprints of C1 cards (Deoxys, Cosmog, Cosmoem, Lunala, Mega Dragonite ex); their English text and gameplay are pinned to their C1 originals here, and the C1 tests play the card.
/// </summary>
public static class PcPromoTests
{
    // Printings may receive translations in separate batches. Compare every Pokemon property,
    // including English move names/rules and effect data, with only other locales excluded.
    private sealed class ReprintTextConverter : JsonConverter<LocalizedText>
    {
        public override LocalizedText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, LocalizedText value, JsonSerializerOptions options) => writer.WriteStringValue(value.English);
    }

    private static readonly JsonSerializerOptions ReprintOptions = new() { Converters = { new ReprintTextConverter() } };
    private static string ReprintJson(PokemonDefinition? pokemon) => JsonSerializer.Serialize(pokemon, ReprintOptions);

    private const string Pikachu = "P-C:P-C-001", Mewtwo = "P-C:P-C-002", Inkay = "P-C:P-C-004", Malamar = "P-C:P-C-005", Genome = "P-C:P-C-009", Stantler = "P-C:P-C-010", Alcremie = "P-C:P-C-011", Delibird = "P-C:P-C-012", GiantCape = "A2:A2-147";

    private static CardDefinition Mon(string name, string type, int hp, params AttackDefinition[] attacks) =>
        new() { Id = name, Name = name, CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = attacks.ToList(), RetreatCost = 0 } };

    private static World Table(Action<World> setup)
    {
        var w = new World(db =>
        {
            LoadRealCards(db);
            db.Add(Mon("Dummy", "colorless", 1000));
            db.Add(Mon("Relay Mon", "colorless", 100, new AttackDefinition { Id = "sweets-relay", Name = LocalizedText.FromPlainString("Sweets Relay"), Cost = new(), Damage = 10, Effects = new() }));
            db.Add(Mon("Other Psychic", "psychic", 100));
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    /// <summary>P-C-011 Alcremie is NOT in data/cards: it evolves from Milcery and counts Sweets Relay, and no card of set A3b is built, so the load-time check refuses it (and the WIP folder is validated too).
    /// Its encoding lives here, played with a stand-in Milcery, until A3b exists; then it moves to data/cards (the C1 promo build log in the project docs).</summary>
    private const string AlcremieFile = """
{
  "setId": "P-C",
  "setVersion": 1,
  "cards": [
    {
      "id": "P-C-011",
      "name": "Alcremie",
      "cardType": "pokemon",
      "pokemon": {
        "stage": "stage1",
        "evolvesFrom": "Milcery",
        "hp": 80,
        "types": [
          "psychic"
        ],
        "weakness": "metal",
        "retreatCost": 1,
        "attacks": [
          {
            "id": "sweets-overload",
            "name": {
              "en": "Sweets Overload",
              "es": ""
            },
            "cost": [
              "colorless"
            ],
                "effects": [
              {
                "type": "VariableDamage",
                "target": "activeOpponent",
                "amount": 40,
                "per": {
                  "subject": "player",
                  "count": "attackUses:Sweets Relay"
                }
              }
            ],
            "text": {
              "en": "This attack does 40 damage for each time your Pokémon used Sweets Relay during this game.",
              "es": ""
            }
          }
        ],
        "abilities": []
      }
    }
  ]
}
""";

    private static World AlcremieTable(Action<World> setup)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, AlcremieFile);
        try
        {
            var w = new World(db =>
            {
                LoadRealCards(db); db.Add(Mon("Dummy", "colorless", 1000));
                db.Add(Mon("Milcery", "psychic", 60, new AttackDefinition { Id = "sweets-relay", Name = LocalizedText.FromPlainString("Sweets Relay"), Cost = new(), Damage = 10, Effects = new() }));
                db.LoadSetFile(path);
            });
            setup(w);
            for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            return w;
        }
        finally { File.Delete(path); }
    }

    private static World Duel(string card, params string[] energy) => Table(w => { Real(w, "p1", card, "active", energy); Real(w, "p2", "t:Dummy", "active"); });
    private static void Hit(World w, string attack) => w.Engine.Act(new AttackAction("p1", attack));
    private static int Energy(CardInstance mon, string type) => mon.AttachedEnergy.Count(e => e == type);

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- Pikachu (P-C-001)
        yield return ("P-C-001 Pikachu, Thunder Jolt: 30 damage, and 10 damage to ITSELF", () =>
        {
            var w = Duel(Pikachu, "lightning"); Hit(w, "thunder-jolt");
            Check.Eq(30, w.P2.Active!.Damage); Check.Eq(10, w.P1.Active!.Damage);
        });

        // ---------------------------------------------------------------- Mega Mewtwo Y ex (P-C-002)
        foreach (var (energy, flips) in new[] { (new[] { "psychic", "psychic" }, 2), (new[] { "psychic", "psychic", "fire" }, 2), (new[] { "psychic", "psychic", "psychic", "fire", "fire" }, 3) })
            yield return ($"P-C-002 Mega Mewtwo Y ex, Psychic Blaster with {string.Join("+", energy.Select(e => e == "psychic" ? "[P]" : "[R]"))}: flips one coin per [P] Energy only ({flips})", () =>
            {
                var w = Duel(Mewtwo, energy); for (int i = 0; i < 8; i++) w.Rng.Coins.Enqueue(true);
                Hit(w, "psychic-blaster"); Check.Eq(flips, 8 - w.Rng.Coins.Count, "coins flipped"); Check.Eq(60 * flips, w.P2.Active!.Damage);
            });
        yield return ("P-C-002 Mega Mewtwo Y ex, Psychic Blaster: 60 damage for each HEADS only (heads, tails -> 60)", () =>
        {
            var w = Duel(Mewtwo, "psychic", "psychic"); w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(false); Hit(w, "psychic-blaster"); Check.Eq(60, w.P2.Active!.Damage);
        });
        yield return ("P-C-002 Mega Mewtwo Y ex, Psychic Blaster: all tails does nothing", () =>
        {
            var w = Duel(Mewtwo, "psychic", "psychic"); w.Rng.Coins.Enqueue(false); w.Rng.Coins.Enqueue(false); Hit(w, "psychic-blaster"); Check.Eq(0, w.P2.Active!.Damage);
        });
        yield return ("P-C-002 Mega Mewtwo Y ex is an ex worth 3 points", () =>
        {
            var d = Table(_ => { }).Db.Get(Mewtwo); Check.Eq(170, d.Pokemon!.Hp); Check.Eq(3, d.Pokemon.KnockoutPoints); Check.True(d.Name.EndsWith(" ex"));
        });

        // ---------------------------------------------------------------- Inkay (P-C-004), Malamar (P-C-005)
        yield return ("P-C-004 Inkay, Perplex: the opponent's Active is Confused, no damage", () =>
        {
            var w = Duel(Inkay, "psychic"); Hit(w, "perplex");
            Check.True(w.P2.Active!.StatusConditions.Contains(StatusCondition.Confused)); Check.Eq(0, w.P2.Active!.Damage);
        });
        foreach (var (confused, damage) in new[] { (true, 100), (false, 10) })
            yield return ($"P-C-005 Malamar, Pester the Dizzy: {damage} damage against an opponent who is {(confused ? "" : "not ")}Confused", () =>
            {
                var w = Duel(Malamar, "psychic"); if (confused) w.P2.Active!.StatusConditions.Add(StatusCondition.Confused);
                Hit(w, "pester-the-dizzy"); Check.Eq(damage, w.P2.Active!.Damage);
            });
        yield return ("P-C-005 Malamar is a Stage 1 that evolves from Inkay, 90 HP", () =>
        {
            var d = Table(_ => { }).Db.Get(Malamar); Check.Eq("Inkay", d.Pokemon!.EvolvesFrom); Check.Eq(90, d.Pokemon.Hp);
        });

        // ---------------------------------------------------------------- Genome Converter Y (P-C-009)
        yield return ("P-C-009 Genome Converter Y: moves ALL [P] Energy from a Benched [P] Pokemon to Mega Mewtwo Y ex; other Energy stays", () =>
        {
            CardInstance? card = null;
            var w = Table(w => { Real(w, "p1", Mewtwo, "active"); Real(w, "p1", "t:Other Psychic", "bench", "psychic", "psychic", "fire"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", Genome, "hand"); });
            w.Engine.Act(new PlayTrainerAction("p1", card!.InstanceId, null));
            Check.Eq(2, Energy(w.P1.Active!, "psychic")); Check.Eq(0, Energy(w.P1.Bench[0], "psychic")); Check.Eq(1, Energy(w.P1.Bench[0], "fire"));
        });
        yield return ("P-C-009 Genome Converter Y: the Active Pokemon must be Mega Mewtwo Y ex, or no Energy moves", () =>
        {
            CardInstance? card = null;
            var w = Table(w => { Real(w, "p1", "t:Other Psychic", "active"); Real(w, "p1", "t:Other Psychic", "bench", "psychic"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", Genome, "hand"); });
            w.Engine.Act(new PlayTrainerAction("p1", card!.InstanceId, null));
            Check.Eq(0, Energy(w.P1.Active!, "psychic")); Check.Eq(1, Energy(w.P1.Bench[0], "psychic"));
        });
        yield return ("P-C-009 Genome Converter Y: a Benched Pokemon that is not [P] is not a source", () =>
        {
            CardInstance? card = null;
            var w = Table(w => { Real(w, "p1", Mewtwo, "active"); Real(w, "p1", "t:Dummy", "bench", "psychic"); Real(w, "p2", "t:Dummy", "active"); card = Real(w, "p1", Genome, "hand"); });
            try { w.Engine.Act(new PlayTrainerAction("p1", card!.InstanceId, null)); } catch (RuleViolation) { }
            Check.Eq(0, Energy(w.P1.Active!, "psychic")); Check.Eq(1, Energy(w.P1.Bench[0], "psychic"));
        });

        // ---------------------------------------------------------------- Stantler (P-C-010)
        foreach (var (tool, damage) in new[] { (true, 70), (false, 20) })
            yield return ($"P-C-010 Stantler, Enhanced Horns {(tool ? "with" : "without")} a Pokemon Tool attached: {damage} damage", () =>
            {
                var w = Duel(Stantler, "colorless", "colorless");
                if (tool) { var t = Real(w, "p1", GiantCape, "hand"); w.P1.Hand.Remove(t); w.P1.Active!.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); w.Engine.RebaselineInvariants(); }
                Hit(w, "enhanced-horns"); Check.Eq(damage, w.P2.Active!.Damage);
            });
        yield return ("P-C-010 Stantler: a Tool on the DEFENDER does not count", () =>
        {
            var w = Duel(Stantler, "colorless", "colorless"); var t = Real(w, "p2", GiantCape, "hand"); w.P2.Hand.Remove(t); w.P2.Active!.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); w.Engine.RebaselineInvariants();
            Hit(w, "enhanced-horns"); Check.Eq(20, w.P2.Active!.Damage);
        });

        // ---------------------------------------------------------------- Alcremie (P-C-011)
        foreach (var uses in new[] { 0, 1, 3 })
            yield return ($"P-C-011 Alcremie, Sweets Overload after {uses} Sweets Relay use(s) by your Pokemon: {40 * uses} damage", () =>
            {
                var w = AlcremieTable(w => { Real(w, "p1", Alcremie, "active", "colorless"); Real(w, "p2", "t:Dummy", "active"); }); if (uses > 0) w.P1.AttackUseTurns["sweets relay"] = Enumerable.Range(1, uses).ToList();
                Hit(w, "sweets-overload"); Check.Eq(40 * uses, w.P2.Active!.Damage);
            });
        yield return ("P-C-011 Alcremie: a REAL Sweets Relay use counts (one use, then Alcremie hits for 40); the OPPONENT's uses do not", () =>
        {
            var w = AlcremieTable(w => { Real(w, "p1", "t:Milcery", "active"); Real(w, "p1", Alcremie, "bench", "colorless"); Real(w, "p2", "t:Dummy", "active"); });
            w.P2.AttackUseTurns["sweets relay"] = new() { 1, 2, 3 };
            Hit(w, "sweets-relay"); int before = w.P2.Active!.Damage;
            w.Engine.Act(new EndTurnAction("p2"));
            w.Engine.Act(new RetreatAction("p1", w.P1.Bench[0].InstanceId, new List<string>()));
            Hit(w, "sweets-overload"); Check.Eq(40, w.P2.Active!.Damage - before);
        });

        // ---------------------------------------------------------------- Delibird (P-C-012)
        yield return ("P-C-012 Delibird, Box of Surprises, heads: 70 damage to the opponent's Active", () =>
        {
            var w = Duel(Delibird, "colorless", "colorless"); w.Rng.Coins.Enqueue(true); Hit(w, "box-of-surprises"); Check.Eq(70, w.P2.Active!.Damage);
        });
        yield return ("P-C-012 Delibird, Box of Surprises, tails: heals 30 from the opponent's Active (not below 0), no damage", () =>
        {
            var w = Duel(Delibird, "colorless", "colorless"); w.P2.Active!.Damage = 50; w.Engine.RebaselineInvariants(); w.Rng.Coins.Enqueue(false); Hit(w, "box-of-surprises"); Check.Eq(20, w.P2.Active!.Damage);
            var w2 = Duel(Delibird, "colorless", "colorless"); w2.P2.Active!.Damage = 20; w2.Engine.RebaselineInvariants(); w2.Rng.Coins.Enqueue(false); Hit(w2, "box-of-surprises"); Check.Eq(0, w2.P2.Active!.Damage);
        });

        // ---------------------------------------------------------------- the five reprints
        foreach (var (pc, c1) in new[] { ("P-C:P-C-003", "C1:C1-062"), ("P-C:P-C-006", "C1:C1-064"), ("P-C:P-C-007", "C1:C1-065"), ("P-C:P-C-008", "C1:C1-066"), ("P-C:P-C-013", "C1:C1-100") })
            yield return ($"{pc} is a reprint of {c1}: identical English text and gameplay with independent translation coverage", () =>
            {
                var db = Table(_ => { }).Db; var a = db.Get(pc); var b = db.Get(c1);
                Check.Eq(b.Name, a.Name);
                var ja = ReprintJson(a.Pokemon); var jb = ReprintJson(b.Pokemon);
                Check.True(ja == jb, "the reprint differs from " + c1);
            });

        yield return ("reprint comparison permits independent translations while detecting English and gameplay changes", () =>
        {
            static PokemonDefinition Definition(string englishName, string englishText, string spanishName, int damage) => new()
            {
                Hp = 70,
                Attacks = new()
                {
                    new AttackDefinition
                    {
                        Id = "seed", Damage = damage,
                        Name = new LocalizedText(new Dictionary<string, string> { ["en"] = englishName, ["es"] = spanishName }),
                        Text = LocalizedText.FromPlainString(englishText),
                    },
                },
            };
            var original = ReprintJson(Definition("Seed", "Heal 10 damage.", "", 20));
            Check.Eq(original, ReprintJson(Definition("Seed", "Heal 10 damage.", "Semilla", 20)));
            Check.True(original != ReprintJson(Definition("Other move", "Heal 10 damage.", "Semilla", 20)), "English names still matter");
            Check.True(original != ReprintJson(Definition("Seed", "Heal 20 damage.", "Semilla", 20)), "English rules still matter");
            Check.True(original != ReprintJson(Definition("Seed", "Heal 10 damage.", "Semilla", 30)), "gameplay still matters");
        });

        // ---------------------------------------------------------------- the coin-count form (docs/coin-flip-schema.md)
        yield return ("coins: a `per` wrapper is refused with at load; the bare measure loads", () =>
        {
            string Card(string coins) => $$"""{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "T", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["psychic"], "retreatCost": 1, "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "effects": [ { "type": "FlipCoins", "id": "f", "coins": {{coins}} } ], "text": {} } ], "abilities": [] } } ] }""";
            void Load(string coins) { var p = Path.GetTempFileName(); File.WriteAllText(p, Card(coins)); try { new CardDatabase().LoadSetFile(p); } finally { File.Delete(p); } }
            Load("""{ "subject": "self", "count": "energyAttached", "filter": { "type": "psychic" } }""");
            Check.Throws<System.Text.Json.JsonException>(() => Load("""{ "per": { "subject": "self", "count": "energyAttached" } }"""));
        });
    }
}
