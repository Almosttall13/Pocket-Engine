using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, wave 3 (Phase 4c): 15 Supporters, each PLAYED as its real file from `data/cards/review-needed`.
/// Rows follow the PRINTED text (data/reference/cards.json), not the encoding.
/// </summary>
public static class TrainerWave3Tests
{
    private const string Merchant = "A4a:A4a-070", Sightseer = "B2:B2-150", Puppy = "B3B:B3B-067", Jasmine = "A4:A4-160", Whitney = "A4a:A4a-069", Marlon = "B1:B1-221", Hala = "B1:B1-222", Fantina = "B1:B1-224", Clemont = "B1a:B1a-068", Diantha = "B2:B2-149",
        Nemona = "B2a:B2a-090", Arven = "B2a:B2a-091", Iris = "B2b:B2b-067", Korrina = "B3:B3-149", Cabbie = "B3:B3-150", Parasol = "B3:B3-152", Wallace = "B3B:B3B-068", Plan = "B4A:B4A-070", LeafCape = "A3:A3-147";

    private static CardDefinition Mon(string name, string type, int hp, int retreat = 0, int damage = 0, int cost = 0, PokemonStage stage = PokemonStage.Basic, StatusCondition? status = null, string? evolvesFrom = null, string attackName = "Hit")
    {
        var attacks = new List<AttackDefinition>();
        if (damage > 0 || status != null)
        {
            var fx = status != null ? new List<EffectData> { new() { Type = "ApplyStatus", Target = "activeOpponent", Status = status.Value } } : new List<EffectData>();
            attacks.Add(new AttackDefinition { Id = "hit", Name = LocalizedText.FromPlainString(attackName), Cost = Enumerable.Repeat("colorless", cost).ToList(), Damage = damage > 0 ? damage : null, Effects = fx });
        }
        return new() { Id = name, Name = name, CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = hp, Stage = stage, Types = new() { type }, Attacks = attacks, RetreatCost = retreat, EvolvesFrom = stage == PokemonStage.Basic ? null : (evolvesFrom ?? "Dummy") } };
    }

    private static World Table() => new(db =>
    {
        LoadRealCards(db);
        foreach (var m in new[] { Mon("Dummy", "colorless", 1000), Mon("Rocky", "fighting", 60), Mon("Slugger", "colorless", 100, damage: 80), Mon("Striker", "colorless", 100, damage: 50),
            Mon("Steelix", "metal", 100), Mon("Skarmory ex", "metal", 100), Mon("Fireling", "fire", 100), Mon("Miltank", "colorless", 100), Mon("Carracosta", "water", 100), Mon("Jellicent", "water", 100),
            Mon("Hariyama", "fighting", 60), Mon("Crabominable", "fighting", 60), Mon("Drifblim", "psychic", 100), Mon("Mismagius", "psychic", 100), Mon("Magneton", "lightning", 60), Mon("Heliolisk", "lightning", 60),
            Mon("Pawmot", "lightning", 100, damage: 50), Mon("Haxorus", "colorless", 100, damage: 80), Mon("Fighter", "fighting", 100, damage: 50), Mon("Water Tot", "water", 40), Mon("Water Big", "water", 60), Mon("Water Big Evo", "water", 90, stage: PokemonStage.Stage1, evolvesFrom: "Water Big"), Mon("Water Fifty", "water", 50), Mon("Water Fifty Evo", "water", 90, stage: PokemonStage.Stage1, evolvesFrom: "Water Fifty"),
            Mon("Water Mid", "water", 90, stage: PokemonStage.Stage1, evolvesFrom: "Water Tot"), Mon("Psy", "psychic", 100), Mon("Big ex", "colorless", 200, damage: 10), Mon("Wet ex", "water", 200), Mon("Plain", "colorless", 100), Mon("Pup", "colorless", 60, damage: 20, attackName: "Puppy Pile"), Mon("Other Pup", "colorless", 60, damage: 20), Mon("Stage Two", "colorless", 120, stage: PokemonStage.Stage2, evolvesFrom: "Mid"), Mon("Stage One", "colorless", 80, stage: PokemonStage.Stage1) })
            db.Add(m);
    });

    private static World Ready(Action<World>? setup = null, string player = "p1")
    {
        var w = Table();
        setup?.Invoke(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static string RealKey(World w, string name) => w.Db.All().First(d => d.Name == name && d.SetId != "t").Key;
    private static void ToDiscard(World w, string player, string key) => w.S.Player(player).Discard.Add(new CardInstance(key, player));
    private static void Play(World w, string player, string key, params object[] choice)
    {
        var card = Real(w, player, key, "hand"); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction(player, card.InstanceId, choice.Length > 0 ? (ChoiceData)choice[0] : null));
    }
    private static void Tool(World w, string player, string key, CardInstance holder) => Play(w, player, key, Pick(holder));
    private static bool CanRetreat(World w, string p) => w.Engine.GenerateLegalActions(p).OfType<RetreatAction>().Any();
    private static bool CanAttack(World w, string p) => w.Engine.GenerateLegalActions(p).OfType<AttackAction>().Any();
    private static void Settle(World w) { for (int i = 0; i < 10 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First()); }

    private static CardInstance Put(World w, string owner, string key, string zone) => Real(w, owner, key, zone);

    public static IEnumerable<(string, Action)> All()
    {
        // ---- Jasmine: Steelix and Skarmory ex take -50 during the opponent's next turn
        foreach (var (name, taken) in new[] { ("Steelix", 30), ("Skarmory ex", 30), ("Fireling", 80) })
            yield return ($"Jasmine: {name} takes {taken} from an 80-damage attack on the opponent's next turn", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active"); Real(w, "p2", "t:Slugger", "active"); });
                Play(w, "p1", Jasmine); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit")); Check.Eq(taken, w.P1.Active!.Damage);
            });
        yield return ("Jasmine: gone after the opponent's next turn", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Steelix", "active"); Real(w, "p2", "t:Slugger", "active"); });
            Play(w, "p1", Jasmine); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit")); Check.Eq(80, w.P1.Active!.Damage);
        });

        // ---- Whitney: heal 60 from a Miltank; it recovers from Asleep, Paralyzed and Confused (not Poison / Burn)
        yield return ("Whitney: heals 60 from a Miltank", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Miltank", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 90; w.Engine.RebaselineInvariants(); Play(w, "p1", Whitney); Check.Eq(30, w.P1.Active!.Damage);
        });
        foreach (var (st, gone) in new[] { (StatusCondition.Asleep, true), (StatusCondition.Paralyzed, true), (StatusCondition.Confused, true), (StatusCondition.Poisoned, false), (StatusCondition.Burned, false) })
            yield return ($"Whitney: {st} {(gone ? "is removed" : "stays")}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Miltank", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 20; w.P1.Active!.StatusConditions.Add(st); w.Engine.RebaselineInvariants();
                Play(w, "p1", Whitney); Check.Eq(gone ? 0 : 1, w.P1.Active!.StatusConditions.Count);
            });
        yield return ("Whitney: with no Miltank in play she cannot be played", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 20; w.Engine.RebaselineInvariants(); Check.Throws<RuleViolation>(() => Play(w, "p1", Whitney)); Check.Eq(20, w.P1.Active!.Damage);
        });

        // ---- Marlon
        foreach (var name in new[] { "Carracosta", "Jellicent" })
            yield return ($"Marlon: heals 70 from a {name}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 90; w.Engine.RebaselineInvariants(); Play(w, "p1", Marlon); Check.Eq(20, w.P1.Active!.Damage);
            });
        yield return ("Marlon: another Pokemon is not a target", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Fireling", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 90; w.Engine.RebaselineInvariants(); Check.Throws<RuleViolation>(() => Play(w, "p1", Marlon)); Check.Eq(90, w.P1.Active!.Damage);
        });

        // ---- Hala: survive at 10 HP during the opponent's next turn
        foreach (var (name, survives) in new[] { ("Hariyama", true), ("Crabominable", true), ("Rocky", false) })
            yield return ($"Hala: a {name} (60 HP) hit for 80 {(survives ? "is left with 10 HP" : "is Knocked Out")}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Slugger", "active"); });
                var mon = w.P1.Active!; Play(w, "p1", Hala); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit")); Settle(w);
                if (survives) { Check.True(w.P1.Active!.InstanceId == mon.InstanceId, "still Active"); Check.Eq(50, mon.Damage, "10 HP left"); } else Check.True(w.P1.Discard.Any(c => c.InstanceId == mon.InstanceId), "Knocked Out");
            });
        yield return ("Hala: gone after the opponent's next turn", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Hariyama", "active"); Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Slugger", "active"); }); var mon = w.P1.Active!;
            Play(w, "p1", Hala); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit")); Settle(w);
            Check.True(w.P1.Discard.Any(c => c.InstanceId == mon.InstanceId), "Knocked Out");
        });

        // ---- Fantina: a [P] Energy to EACH of Drifblim and Mismagius
        yield return ("Fantina: each of Drifblim and Mismagius gets one [P] Energy; another Pokemon gets none", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Drifblim", "active"); Real(w, "p1", "t:Mismagius", "bench"); Real(w, "p1", "t:Psy", "bench"); Real(w, "p2", "t:Dummy", "active"); }); Play(w, "p1", Fantina);
            Check.Eq(1, w.P1.Active!.AttachedEnergy.Count(e => e == "psychic")); Check.Eq(1, w.P1.Bench.First(b => b.DefinitionKey == w.Db.Get("t:Mismagius").Key).AttachedEnergy.Count(e => e == "psychic"));
            Check.Eq(0, w.P1.Bench.First(b => b.DefinitionKey == w.Db.Get("t:Psy").Key).AttachedEnergy.Count);
        });
        yield return ("Fantina: with only Drifblim in play it gets its Energy", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Drifblim", "active"); Real(w, "p2", "t:Dummy", "active"); }); Play(w, "p1", Fantina); Check.Eq(1, w.P1.Active!.AttachedEnergy.Count);
        });

        // ---- Clemont: 2 random cards from among Magneton, Heliolisk and the Backpack
        yield return ("Clemont: exactly 2 of the three named cards come to the hand; nothing else", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
            var three = new[] { w.Db.Get("t:Magneton").Key, w.Db.Get("t:Heliolisk").Key, RealKey(w, "Clemont's Backpack") }.Select(k => new CardInstance(k, "p1")).ToList(); foreach (var c in three) w.P1.Deck.Add(c); w.Engine.RebaselineInvariants(); int before = w.P1.Hand.Count;
            Play(w, "p1", Clemont); Check.Eq(before + 2, w.P1.Hand.Count, "the Supporter left, two cards came"); Check.Eq(2, w.P1.Hand.Count(c => three.Any(t => t.InstanceId == c.InstanceId)));
        });
        yield return ("Clemont: with only one of the three in the deck, that one comes", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); var c = new CardInstance(w.Db.Get("t:Heliolisk").Key, "p1"); w.P1.Deck.Add(c); w.Engine.RebaselineInvariants();
            Play(w, "p1", Clemont); Check.True(w.P1.Hand.Any(h => h.InstanceId == c.InstanceId));
        });

        // ---- Diantha: heal 90 from a [P] Pokemon with 2+ [P] Energy; if healed, discard 2 [P] Energy
        yield return ("Diantha: heals 90 and discards exactly 2 [P] Energy (a third stays)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Psy", "active", "psychic", "psychic", "psychic", "fire"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 100; w.Engine.RebaselineInvariants(); Play(w, "p1", Diantha);
            Check.Eq(10, w.P1.Active!.Damage); Check.Eq(1, w.P1.Active!.AttachedEnergy.Count(e => e == "psychic")); Check.Eq(1, w.P1.Active!.AttachedEnergy.Count(e => e == "fire"));
        });
        yield return ("Diantha: a [P] Pokemon with only one [P] Energy is not a target", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Psy", "active", "psychic"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 50; w.Engine.RebaselineInvariants(); Check.Throws<RuleViolation>(() => Play(w, "p1", Diantha)); Check.Eq(50, w.P1.Active!.Damage);
        });
        yield return ("Diantha: a non-[P] Pokemon with [P] Energy is not a target", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Fireling", "active", "psychic", "psychic"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 50; w.Engine.RebaselineInvariants(); Check.Throws<RuleViolation>(() => Play(w, "p1", Diantha));
        });
        yield return ("Diantha: an undamaged Pokemon keeps its Energy (nothing healed)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Psy", "active", "psychic", "psychic"); Real(w, "p2", "t:Dummy", "active"); }); Play(w, "p1", Diantha); Check.Eq(2, w.P1.Active!.AttachedEnergy.Count);
        });

        // ---- Nemona / Korrina: boosts against an ex
        foreach (var (card, key, atk, foe, bonus) in new[] { ("Nemona", Nemona, "Pawmot", "Wet ex", 80), ("Nemona", Nemona, "Pawmot", "Dummy", 0), ("Nemona", Nemona, "Striker", "Wet ex", 0),
                                                              ("Korrina", Korrina, "Fighter", "Wet ex", 30), ("Korrina", Korrina, "Fighter", "Dummy", 0), ("Korrina", Korrina, "Striker", "Wet ex", 0) })
            yield return ($"{card}: {atk} against {foe} does {(bonus == 0 ? "no extra" : "+" + bonus)} damage", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + atk, "active"); Real(w, "p2", "t:" + foe, "active"); }); Play(w, "p1", key); w.Engine.Act(new AttackAction("p1", "hit")); Check.Eq(50 + bonus, w.P2.Active!.Damage);
            });
        yield return ("Nemona: this turn only", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Pawmot", "active"); Real(w, "p2", "t:Wet ex", "active"); }); Play(w, "p1", Nemona); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new AttackAction("p1", "hit")); Check.Eq(50, w.P2.Active!.Damage);
        });

        // ---- Arven: coin; heads a random Item, tails a random Tool
        foreach (var heads in new[] { true, false })
            yield return ($"Arven: {(heads ? "heads" : "tails")} puts a random {(heads ? "Item" : "Tool")} into the hand, not the other kind", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
                var item = new CardInstance(w.Db.All().First(d => d.SetId != "t" && d.Trainer?.Kind == TrainerKind.Item).Key, "p1"); var tool = new CardInstance(w.Db.All().First(d => d.SetId != "t" && d.Trainer?.Kind == TrainerKind.Tool).Key, "p1");
                w.P1.Deck.Add(item); w.P1.Deck.Add(tool); w.Engine.RebaselineInvariants(); w.Rng.Coins.Enqueue(heads); Play(w, "p1", Arven);
                Check.Eq(heads, w.P1.Hand.Any(c => c.InstanceId == item.InstanceId)); Check.Eq(!heads, w.P1.Hand.Any(c => c.InstanceId == tool.InstanceId));
            });

        // ---- Iris: 1 more point if your Haxorus Knocks the Active out this turn
        foreach (var (atk, iris, pts) in new[] { ("Haxorus", true, 2), ("Haxorus", false, 1), ("Slugger", true, 1) })
            yield return ($"Iris: {atk} Knocking the Active Pokemon out {(iris ? "after Iris" : "without Iris")} scores {pts}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + atk, "active"); Real(w, "p2", "t:Rocky", "active"); Real(w, "p2", "t:Dummy", "bench"); });
                if (iris) Play(w, "p1", Iris); w.Engine.Act(new AttackAction("p1", "hit")); Settle(w); Check.Eq(pts, w.P1.Points);
            });

        // ---- Cabbie / Parasol Lady
        yield return ("Cabbie: a random Stadium from the deck into the hand (no other card)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
            var st = new CardInstance(w.Db.All().First(d => d.SetId != "t" && d.Trainer?.Kind == TrainerKind.Stadium).Key, "p1"); w.P1.Deck.Add(st); int n = w.P1.Deck.Count; w.Engine.RebaselineInvariants();
            Play(w, "p1", Cabbie); Check.True(w.P1.Hand.Any(c => c.InstanceId == st.InstanceId)); Check.Eq(n - 1, w.P1.Deck.Count);
        });
        yield return ("Cabbie: no Stadium in the deck, nothing comes", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); int n = w.P1.Deck.Count; Play(w, "p1", Cabbie); Check.Eq(n, w.P1.Deck.Count);
        });
        yield return ("Parasol Lady: a [W] Pokemon (and everything on it) goes to the hand", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Fireling", "active"); Real(w, "p1", "t:Carracosta", "bench", "water"); Real(w, "p2", "t:Dummy", "active"); }); var wet = w.P1.Bench[0]; Play(w, "p1", Parasol);
            Check.True(w.P1.Hand.Any(c => c.InstanceId == wet.InstanceId)); Check.Eq(0, w.P1.Bench.Count);
        });
        yield return ("Parasol Lady: a [W] Pokemon ex or a non-[W] Pokemon cannot be chosen", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Wet ex", "active"); Real(w, "p1", "t:Fireling", "bench"); Real(w, "p2", "t:Dummy", "active"); }); Check.Throws<RuleViolation>(() => Play(w, "p1", Parasol));
        });

        // ---- Wallace
        yield return ("Wallace: a [W] Pokemon with max HP 50 or less evolves into the random [W] card from the deck that evolves from it", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Water Tot", "active"); Real(w, "p2", "t:Dummy", "active"); }); var tot = w.P1.Active!; tot.Damage = 10; var evo = new CardInstance(w.Db.Get("t:Water Mid").Key, "p1"); w.P1.Deck.Add(evo); w.Engine.RebaselineInvariants();
            Play(w, "p1", Wallace); Check.Eq(w.Db.Get("t:Water Mid").Key, w.P1.Active!.DefinitionKey, "evolved"); Check.Eq(10, w.P1.Active!.Damage, "damage stays");
        });
        yield return ("Wallace: a [W] Pokemon with more than 50 max HP is not a target", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Water Big", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Deck.Add(new CardInstance(w.Db.Get("t:Water Big Evo").Key, "p1")); w.Engine.RebaselineInvariants();
            Check.Throws<RuleViolation>(() => Play(w, "p1", Wallace)); Check.Eq(w.Db.Get("t:Water Big").Key, w.P1.Active!.DefinitionKey);
        });

        yield return ("Wallace: a [W] Pokemon with exactly 50 max HP is a target", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Water Fifty", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Deck.Add(new CardInstance(w.Db.Get("t:Water Fifty Evo").Key, "p1")); w.Engine.RebaselineInvariants();
            Play(w, "p1", Wallace); Check.Eq(w.Db.Get("t:Water Fifty Evo").Key, w.P1.Active!.DefinitionKey);
        });

        // ---- the three "look at the top 4, take all that match, shuffle the rest back" Supporters (LookAtDeck with a filter AND remainder: shuffle; hasAttack filter key)
        foreach (var (card, key, matchKey, wrongKeys) in new[] { ("Traveling Merchant", Merchant, "Leaf Tool", new[] { "t:Plain", "t:Stage One" }), ("Sightseer", Sightseer, "t:Stage One", new[] { "t:Plain", "t:Stage Two" }), ("Puppy-Loving Girl", Puppy, "t:Pup", new[] { "t:Other Pup", "t:Plain" }) })
        {
            CardInstance Mk(World w, string k) => new(k == "Leaf Tool" ? w.Db.Get(LeafCape).Key : w.Db.Get(k).Key, "p1");
            yield return ($"{card}: takes ALL matching cards among the top 4 into the hand, and no other card", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
                var hit1 = Mk(w, matchKey); var hit2 = Mk(w, matchKey); var miss1 = Mk(w, wrongKeys[0]); var miss2 = Mk(w, wrongKeys[1]);
                foreach (var c in new[] { hit1, miss1, miss2, hit2 }.Reverse()) w.P1.Deck.Insert(0, c); w.Engine.RebaselineInvariants(); int deck = w.P1.Deck.Count, hand = w.P1.Hand.Count;
                Play(w, "p1", key);
                Check.True(w.P1.Hand.Any(c => c.InstanceId == hit1.InstanceId) && w.P1.Hand.Any(c => c.InstanceId == hit2.InstanceId), "both matches in the hand");
                Check.False(w.P1.Hand.Any(c => c.InstanceId == miss1.InstanceId || c.InstanceId == miss2.InstanceId), "no other card in the hand"); Check.Eq(hand + 2, w.P1.Hand.Count, "the Supporter left, two cards came");
                Check.Eq(deck - 2, w.P1.Deck.Count, "the rest went back into the deck"); Check.True(w.P1.Deck.Any(c => c.InstanceId == miss1.InstanceId) && w.P1.Deck.Any(c => c.InstanceId == miss2.InstanceId));
                Check.Eq(1, w.Log("DeckShuffled").Count(), "the deck was shuffled");
            });
            yield return ($"{card}: a match BELOW the top 4 is not taken", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
                var deep = Mk(w, matchKey); w.P1.Deck.Insert(4, deep); w.Engine.RebaselineInvariants(); Play(w, "p1", key);
                Check.False(w.P1.Hand.Any(c => c.InstanceId == deep.InstanceId));
            });
        }
        yield return ("Traveling Merchant: when all four cards match nothing is left to shuffle (no shuffle is reported)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); for (int i = 0; i < 4; i++) w.P1.Deck.Insert(0, new CardInstance(w.Db.Get(LeafCape).Key, "p1")); w.Engine.RebaselineInvariants();
            int hand = w.P1.Hand.Count; Play(w, "p1", Merchant); Check.Eq(hand + 4, w.P1.Hand.Count, "all four taken"); Check.Eq(0, w.Log("DeckShuffled").Count());
        });

        yield return ("hasAttack filter key: the same table that a Search reads matches a Pokemon by the name of one of its attacks (and not a card without it)", () =>
        {
            var w = Table(); var f = new Dictionary<string, string> { ["hasAttack"] = "Puppy Pile" };
            Check.True(PocketEngine.Effects.FilterVocabulary.Matches(w.Db.Get("t:Pup"), f), "Puppy Pile"); Check.False(PocketEngine.Effects.FilterVocabulary.Matches(w.Db.Get("t:Other Pup"), f), "another attack"); Check.False(PocketEngine.Effects.FilterVocabulary.Matches(w.Db.Get("t:Dummy"), f), "no attack");
        });

        // ---- Team Rocket's Master Plan
        foreach (var heads in new[] { true, false })
            yield return ($"Team Rocket's Master Plan: the opponent's Active is Confused; coin {(heads ? "heads" : "tails")}: my Active {(heads ? "is not" : "is also")} Confused", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.Rng.Coins.Enqueue(heads); Play(w, "p1", Plan);
                Check.True(w.P2.Active!.StatusConditions.Contains(StatusCondition.Confused), "opponent Confused"); Check.Eq(!heads, w.P1.Active!.StatusConditions.Contains(StatusCondition.Confused));
            });
    }
}
