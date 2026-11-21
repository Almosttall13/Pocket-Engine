using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, wave 2 (Phase 4b): 15 Supporters and 5 Tools, each PLAYED as its real file from `data/cards/review-needed`.
/// Rows follow the PRINTED text (data/reference/cards.json), not the encoding.
/// </summary>
public static class TrainerWave2Tests
{
    private const string Grunt = "A2:A2-151", Cynthia = "A2:A2-152", Elder = "A2a:A2a-073", Barry = "A2a:A2a-074", Adaman = "A2a:A2a-075", RocketGrunt = "A2B:A2B-072", Ilima = "A3:A3-149",
        Guzma = "A3:A3-151", Sophocles = "A3:A3-153", Mallow = "A3:A3-154", Hau = "A3B:A3B-068", Penny = "A3B:A3B-069", Will = "A4:A4-156", Lyra = "A4:A4-157", Fisher = "A4:A4-159",
        LuckyEgg = "B3:B3-148", SmallBalloon = "B3B:B3B-064", ElegantCape = "B3B:B3B-065", Needle = "B4:B4-148", ClearVeil = "B4:B4-149", LeafCape = "A3:A3-147";

    private static CardDefinition Mon(string name, string type, int hp, int retreat = 0, int damage = 0, int cost = 0, PokemonStage stage = PokemonStage.Basic, StatusCondition? status = null)
    {
        var attacks = new List<AttackDefinition>();
        if (damage > 0 || status != null)
        {
            var fx = status != null ? new List<EffectData> { new() { Type = "ApplyStatus", Target = "activeOpponent", Status = status.Value } } : new List<EffectData>();
            attacks.Add(new AttackDefinition { Id = "hit", Name = LocalizedText.FromPlainString("Hit"), Cost = Enumerable.Repeat("colorless", cost).ToList(), Damage = damage > 0 ? damage : null, Effects = fx });
        }
        return new() { Id = name, Name = name, CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = hp, Stage = stage, Types = new() { type }, Attacks = attacks, RetreatCost = retreat, EvolvesFrom = stage == PokemonStage.Basic ? null : "Dummy" } };
    }

    private static World Table() => new(db =>
    {
        LoadRealCards(db);
        foreach (var m in new[] { Mon("Dummy", "colorless", 1000), Mon("Glameow", "colorless", 60), Mon("Stunky", "darkness", 60), Mon("Croagunk", "darkness", 60), Mon("Splash", "water", 60), Mon("Ember", "fire", 60), Mon("Rocky", "fighting", 60), Mon("Striker", "colorless", 100, damage: 50), Mon("Slugger", "colorless", 100, damage: 80),
            Mon("Garchomp", "fighting", 100, damage: 50), Mon("Togekiss", "psychic", 100, damage: 50), Mon("Vikavolt", "lightning", 100, damage: 50), Mon("Alolan Golem", "fighting", 100, damage: 50), Mon("Togedemaru", "lightning", 100, damage: 50),
            Mon("Decidueye ex", "grass", 100, damage: 50), Mon("Incineroar ex", "fire", 100, damage: 50), Mon("Primarina ex", "water", 100, damage: 50),
            Mon("Snorlax", "colorless", 100, damage: 50, cost: 2), Mon("Heracross", "grass", 100, damage: 50, cost: 2), Mon("Staraptor", "colorless", 100, damage: 50, cost: 2), Mon("Plain", "colorless", 100, damage: 50, cost: 2),
            Mon("Steelix", "metal", 100, damage: 50), Mon("Fireling", "fire", 100, damage: 50), Mon("Shiinotic", "grass", 100), Mon("Tsareena", "grass", 100), Mon("Darky", "darkness", 100), Mon("Brightling", "psychic", 100),
            Mon("Mid", "colorless", 60, stage: PokemonStage.Stage1), Mon("Sleeper", "colorless", 100, damage: 10, status: StatusCondition.Asleep), Mon("Heavy", "colorless", 100, retreat: 2), Mon("Heavier", "colorless", 100, retreat: 3), Mon("Free", "colorless", 100) })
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

    public static IEnumerable<(string, Action)> All()
    {
        // ---- Team Galactic Grunt / Celestic Town Elder: random searches
        yield return ("Team Galactic Grunt: puts 1 random Glameow, Stunky or Croagunk from the deck into the hand - and nothing else", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
            var ok = new[] { "Glameow", "Stunky", "Croagunk" }.Select(n => new CardInstance(w.Db.Get("t:" + n).Key, "p1")).ToList(); foreach (var c in ok) w.P1.Deck.Add(c);
            w.P1.Deck.Add(new CardInstance(RealKey(w, "Wartortle"), "p1")); w.Engine.RebaselineInvariants(); int before = w.P1.Hand.Count;
            Play(w, "p1", Grunt);
            Check.Eq(before + 1, w.P1.Hand.Count, "the Grunt left, one card came"); Check.Eq(1, w.P1.Hand.Count(c => ok.Any(o => o.InstanceId == c.InstanceId)), "exactly one of the three");
        });
        yield return ("Team Galactic Grunt: with none of the three in the deck it does nothing", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Deck.Add(new CardInstance(RealKey(w, "Wartortle"), "p1")); w.Engine.RebaselineInvariants();
            int before = w.P1.Hand.Count; Play(w, "p1", Grunt); Check.Eq(before, w.P1.Hand.Count, "the Grunt left, nothing came");
        });
        yield return ("Celestic Town Elder: a random Basic Pokemon from the discard pile into the hand - never a Stage 1 or a Trainer", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
            ToDiscard(w, "p1", RealKey(w, "Wartortle")); var basic = new CardInstance(w.Db.Get("t:Splash").Key, "p1"); w.P1.Discard.Add(basic); ToDiscard(w, "p1", w.Db.Get("A3:A3-147").Key);
            Play(w, "p1", Elder);
            Check.True(w.P1.Hand.Any(c => c.InstanceId == basic.InstanceId), "the Basic came to hand"); Check.False(w.P1.Hand.Any(c => c.DefinitionKey == RealKey(w, "Wartortle")), "no Stage 1");
        });

        // ---- the damage boosters: Cynthia, Sophocles, Hau
        foreach (var (key, card, names, amount) in new[] { (Cynthia, "Cynthia", new[] { "Garchomp", "Togekiss" }, 50), (Sophocles, "Sophocles", new[] { "Alolan Golem", "Vikavolt", "Togedemaru" }, 30), (Hau, "Hau", new[] { "Decidueye ex", "Incineroar ex", "Primarina ex" }, 30) })
            foreach (var attacker in names.Append("Striker"))
                yield return ($"{card}: {attacker}'s attack does {(attacker == "Striker" ? "no extra" : "+" + amount)} damage to the opponent's Active", () =>
                {
                    var w = Ready(w => { Real(w, "p1", "t:" + attacker, "active"); Real(w, "p2", "t:Dummy", "active"); });
                    Play(w, "p1", key); w.Engine.Act(new AttackAction("p1", "hit"));
                    Check.Eq(50 + (attacker == "Striker" ? 0 : amount), w.P2.Active!.Damage);
                });
        yield return ("Cynthia: this turn only", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Garchomp", "active"); Real(w, "p2", "t:Dummy", "active"); });
            Play(w, "p1", Cynthia); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(50, w.P2.Active!.Damage, "no bonus on a later turn");
        });

        // ---- Barry: attacks cost 2 less [C]
        foreach (var (name, can) in new[] { ("Snorlax", true), ("Heracross", true), ("Staraptor", true), ("Plain", false) })
            yield return ($"Barry: {name} (cost [C][C], no Energy) {(can ? "can" : "can't")} attack after Barry", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active"); Real(w, "p2", "t:Dummy", "active"); });
                Check.False(CanAttack(w, "p1"), "no Energy, no Barry: can't"); Play(w, "p1", Barry); Check.Eq(can, CanAttack(w, "p1"));
            });

        // ---- Adaman: [M] Pokemon take 20 less during the opponent's next turn
        foreach (var (name, taken) in new[] { ("Steelix", 30), ("Fireling", 50) })
            yield return ($"Adaman: a {name} takes {taken} from a 50-damage attack on the opponent's next turn", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active"); Real(w, "p2", "t:Striker", "active"); });
                Play(w, "p1", Adaman); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit"));
                Check.Eq(taken, w.P1.Active!.Damage);
            });
        yield return ("Adaman: only the opponent's NEXT turn - the turn after that the reduction is gone", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Steelix", "active"); Real(w, "p2", "t:Striker", "active"); });
            Play(w, "p1", Adaman); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1")); w.Engine.Act(new AttackAction("p2", "hit"));
            Check.Eq(50, w.P1.Active!.Damage);
        });

        // ---- Team Rocket Grunt: flip until tails; each heads discards a random Energy from the opponent's Active
        foreach (var (flips, left) in new[] { (new[] { true, true, false }, 1), (new[] { true, false }, 2), (new[] { false }, 3) })
            yield return ($"Team Rocket Grunt: coins {string.Join(",", flips)} leave {left} of 3 Energy on the opponent's Active", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active", "fire", "water", "grass"); });
                foreach (var f in flips) w.Rng.Coins.Enqueue(f);
                Play(w, "p1", RocketGrunt); Check.Eq(left, w.P2.Active!.AttachedEnergy.Count);
            });

        // ---- Ilima: 1 of your [C] Pokemon that has damage on it back to your hand
        yield return ("Ilima: a damaged [C] Pokemon goes to the hand; an undamaged one and a damaged non-[C] one stay", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Striker", "active"); Real(w, "p1", "t:Rocky", "bench"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Dummy", "active"); });
            var hurtC = w.P1.Active!; hurtC.Damage = 20; w.P1.Bench.First(b => b.DefinitionKey == w.Db.Get("t:Rocky").Key).Damage = 20; w.Engine.RebaselineInvariants();
            Play(w, "p1", Ilima);
            Check.True(w.P1.Hand.Any(c => c.InstanceId == hurtC.InstanceId), "the damaged [C] Pokemon is in the hand");
            Check.Eq(2, w.P1.Bench.Count + (w.P1.Active == null ? 0 : 1) , "the other two are still in play (one may have been promoted)");
        });
        yield return ("Ilima: with no damaged [C] Pokemon in play nothing is returned", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Striker", "active"); Real(w, "p1", "t:Rocky", "bench"); Real(w, "p2", "t:Dummy", "active"); });
            w.P1.Bench[0].Damage = 20; w.Engine.RebaselineInvariants(); Check.Throws<RuleViolation>(() => Play(w, "p1", Ilima));
            Check.Eq(2, (w.P1.Active == null ? 0 : 1) + w.P1.Bench.Count);
        });

        // ---- Guzma: discard all Tools attached to each of the opponent's Pokemon
        yield return ("Guzma: every Tool on every one of the opponent's Pokemon is discarded; your own stay", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench"); }, "p2");
            Tool(w, "p2", LeafCape, w.P2.Active!); Tool(w, "p2", "A3B:A3B-067", w.P2.Bench[0]); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            Tool(w, "p1", "A3B:A3B-067", w.P1.Active!); Check.Eq(1, w.P1.Active!.AttachedTools.Count); w.S.Phase = TurnPhase.Action;
            Play(w, "p1", Guzma);
            Check.Eq(0, w.P2.Active!.AttachedTools.Count + w.P2.Bench[0].AttachedTools.Count, "no Tools left on the opponent's Pokemon"); Check.Eq(2, w.P2.Discard.Count(c => w.Db.Get(c.DefinitionKey).Trainer?.Kind == TrainerKind.Tool));
            Check.Eq(1, w.P1.Active!.AttachedTools.Count, "my own Tool stays");
        });

        // ---- Mallow: heal all damage from your Shiinotic or Tsareena; if you do, discard all its Energy
        yield return ("Mallow: heals ALL damage from a damaged Shiinotic and discards all its Energy", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Shiinotic", "active", "grass", "grass", "fire"); Real(w, "p2", "t:Dummy", "active"); });
            w.P1.Active!.Damage = 70; w.Engine.RebaselineInvariants(); Play(w, "p1", Mallow);
            Check.Eq(0, w.P1.Active!.Damage, "all damage healed"); Check.Eq(0, w.P1.Active!.AttachedEnergy.Count, "all Energy discarded");
        });
        yield return ("Mallow: an undamaged Shiinotic keeps its Energy (nothing healed, so 'if you do' fails)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Shiinotic", "active", "grass", "grass"); Real(w, "p2", "t:Dummy", "active"); }); Play(w, "p1", Mallow);
            Check.Eq(2, w.P1.Active!.AttachedEnergy.Count);
        });
        yield return ("Mallow: other Pokemon are not touched - only Shiinotic or Tsareena can be picked", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Striker", "active", "fire", "fire"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 40; w.Engine.RebaselineInvariants();
            Check.Throws<RuleViolation>(() => Play(w, "p1", Mallow)); Check.Eq(40, w.P1.Active!.Damage); Check.Eq(2, w.P1.Active!.AttachedEnergy.Count);
        });

        // ---- Penny: copy the effect of a random Supporter (not Penny) from the opponent's deck, which goes back into the deck
        yield return ("Penny: uses the effect of a Supporter from the opponent's deck, which is shuffled back (the opponent's deck keeps its size)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); });
            var basic = new CardInstance(w.Db.Get("t:Splash").Key, "p1"); w.P1.Discard.Add(basic); Real(w, "p2", Elder, "deck"); w.Engine.RebaselineInvariants(); int deck2 = w.P2.Deck.Count;
            Play(w, "p1", Penny);
            Check.True(w.P1.Hand.Any(c => c.InstanceId == basic.InstanceId), "Elder's effect ran for ME (my Basic came from MY discard pile)"); Check.Eq(deck2, w.P2.Deck.Count, "the opponent's deck is the same size");
            Check.True(w.P2.Deck.Any(c => w.Db.Get(c.DefinitionKey).Name == "Celestic Town Elder"), "and still holds the Supporter");
        });
        yield return ("Penny: with no other Supporter in the opponent's deck it does nothing", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); Real(w, "p2", Penny, "deck"); w.Engine.RebaselineInvariants(); int h = w.P1.Hand.Count;
            Play(w, "p1", Penny); Check.Eq(h, w.P1.Hand.Count, "Penny left, nothing came");
        });

        // ---- Will + Fisher: the first coin is heads
        foreach (var willPlayed in new[] { true, false })
            yield return ($"Fisher: three tails bring back {(willPlayed ? 1 : 0)} [W] Pokemon{(willPlayed ? " after Will (the first coin is heads)" : " without Will")}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 3; i++) ToDiscard(w, "p1", w.Db.Get("t:Splash").Key); });
                if (willPlayed) { Play(w, "p1", Will); w.P1.SupportersPlayedThisTurn = 0; } foreach (var _ in new[] { 0, 1, 2 }) w.Rng.Coins.Enqueue(false);
                Play(w, "p1", Fisher); Check.Eq(willPlayed ? 1 : 0, w.P1.Hand.Count(c => c.DefinitionKey == w.Db.Get("t:Splash").Key));
            });
        yield return ("Fisher: heads, heads, tails brings back two [W] Pokemon, chosen at random from the discard pile, and never a Fire one", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 3; i++) { ToDiscard(w, "p1", w.Db.Get("t:Splash").Key); ToDiscard(w, "p1", w.Db.Get("t:Ember").Key); } });
            foreach (var f in new[] { true, true, false }) w.Rng.Coins.Enqueue(f); Play(w, "p1", Fisher);
            Check.Eq(2, w.P1.Hand.Count(c => c.DefinitionKey == w.Db.Get("t:Splash").Key), "two [W]"); Check.Eq(0, w.P1.Hand.Count(c => c.DefinitionKey == w.Db.Get("t:Ember").Key), "no [R]");
        });

        // ---- Lyra: switch your damaged Active with a Benched Pokemon
        yield return ("Lyra: a damaged Active is switched with the Benched Pokemon", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Striker", "active"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Dummy", "active"); });
            var hurt = w.P1.Active!; hurt.Damage = 10; w.Engine.RebaselineInvariants(); Play(w, "p1", Lyra); Settle(w);
            Check.True(w.P1.Bench.Any(b => b.InstanceId == hurt.InstanceId), "the damaged Pokemon is on the Bench"); Check.False(w.P1.Active!.InstanceId == hurt.InstanceId, "another one is Active");
        });
        yield return ("Lyra: an undamaged Active stays where it is", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Striker", "active"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Dummy", "active"); });
            var act = w.P1.Active!; Check.Throws<RuleViolation>(() => Play(w, "p1", Lyra)); Check.True(w.P1.Active!.InstanceId == act.InstanceId);
        });

        // ---- Lucky Egg
        foreach (var (hand, expected) in new[] { (2, 5), (7, 7) })
            yield return ($"Lucky Egg: the holder Knocked Out by an attack with {hand} cards in hand leaves you with {expected}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Slugger", "active"); Real(w, "p2", "t:Rocky", "active"); Real(w, "p2", "t:Dummy", "bench"); }, "p2");
                Tool(w, "p2", LuckyEgg, w.P2.Active!); w.P2.Hand.Clear(); for (int i = 0; i < hand; i++) Real(w, "p2", "t:Dummy", "hand"); for (int i = 0; i < 8; i++) Real(w, "p2", "t:Dummy", "deck");
                w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction("p1", "hit")); Settle(w);
                Check.Eq(expected + 1, w.P2.Hand.Count, "refilled to 5 (or kept), plus the draw at the start of their own turn");
            });
        yield return ("Lucky Egg: a Knockout that is not an attack's damage (Poison at Checkup) draws nothing", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Rocky", "active"); Real(w, "p2", "t:Dummy", "bench"); }, "p2");
            Tool(w, "p2", LuckyEgg, w.P2.Active!); w.P2.Hand.Clear(); w.P2.Active!.Damage = 50; w.P2.Active!.StatusConditions.Add(StatusCondition.Poisoned); w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p2")); Settle(w);
            Check.True(w.P2.Discard.Any(c => c.DefinitionKey == w.Db.Get("t:Rocky").Key), "Rocky was Knocked Out by Poison");
            Check.Eq(0, w.P2.Hand.Count, "nothing was drawn: not an attack's damage");
        });

        // ---- Small Balloon / Elegant Cape
        foreach (var (name, can) in new[] { ("Heavy", true), ("Mid", false) })
            yield return ($"Small Balloon: a {name} (Retreat Cost 2, one Energy) {(can ? "can retreat: a Basic pays 1 less" : "still can't: only a Basic gets the reduction")}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:" + name, "active", "fire"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Dummy", "active"); });
                if (name == "Mid") w.Db.Get("t:Mid").Pokemon!.GetType().GetProperty("RetreatCost")!.SetValue(w.Db.Get("t:Mid").Pokemon, 2);
                Check.False(CanRetreat(w, "p1"), "without the Balloon: can't"); Tool(w, "p1", SmallBalloon, w.P1.Active!); Check.Eq(can, CanRetreat(w, "p1"));
            });
        foreach (var (name, survives) in new[] { ("Mid", true), ("Rocky", false) })
            yield return ($"Elegant Cape: a {(name == "Mid" ? "Stage 1" : "Basic")} holder (60 HP) hit for 80 {(survives ? "survives with 10 HP" : "is Knocked Out - the Cape only helps a Stage 1")}", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Slugger", "active"); Real(w, "p2", "t:" + name, "active"); Real(w, "p2", "t:Dummy", "bench"); }, "p2");
                Tool(w, "p2", ElegantCape, w.P2.Active!); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction("p1", "hit")); Settle(w);
                if (survives) Check.Eq(80, w.P2.Active!.Damage); else Check.True(w.P2.Discard.Any(c => c.DefinitionKey == w.Db.Get("t:Rocky").Key), "Knocked Out");
            });

        // ---- Deceptive Needle: at the end of your turn, a [D] holder in the Active Spot does 10 to the opponent's Active
        yield return ("Deceptive Needle: a [D] Active holder does 10 damage to the opponent's Active at the end of your turn - and not at the end of the opponent's", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Darky", "active"); Real(w, "p2", "t:Dummy", "active"); });
            Tool(w, "p1", Needle, w.P1.Active!); w.Engine.Act(new EndTurnAction("p1")); Check.Eq(10, w.P2.Active!.Damage, "10 at the end of my turn");
            w.Engine.Act(new EndTurnAction("p2")); Check.Eq(10, w.P2.Active!.Damage, "nothing at the end of the opponent's turn");
        });
        yield return ("Deceptive Needle: nothing for a non-[D] holder", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Brightling", "active"); Real(w, "p2", "t:Dummy", "active"); });
            Tool(w, "p1", Needle, w.P1.Active!); w.Engine.Act(new EndTurnAction("p1")); Check.Eq(0, w.P2.Active!.Damage);
        });
        yield return ("Deceptive Needle: nothing from the Bench", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Free", "active"); Real(w, "p1", "t:Darky", "bench"); Real(w, "p2", "t:Dummy", "active"); });
            Tool(w, "p1", Needle, w.P1.Bench[0]); w.Engine.Act(new EndTurnAction("p1")); Check.Eq(0, w.P2.Active!.Damage);
        });

        // ---- Clear Veil: prevent all effects of attacks (damage still happens); existing effects stay
        yield return ("Clear Veil: an attack's damage still lands, but its Special Condition does not", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Sleeper", "active"); Real(w, "p2", "t:Dummy", "active"); }, "p2");
            Tool(w, "p2", ClearVeil, w.P2.Active!); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Rng.Coins.Enqueue(false); w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(10, w.P2.Active!.Damage, "damage is not an effect"); Check.Eq(0, w.P2.Active!.StatusConditions.Count, "no Asleep");
        });
        yield return ("Clear Veil: without it the same attack puts the Pokemon to sleep (control)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Sleeper", "active"); Real(w, "p2", "t:Dummy", "active"); }); w.Rng.Coins.Enqueue(false); w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(1, w.P2.Active!.StatusConditions.Count);
        });
        yield return ("Clear Veil: a Special Condition the Pokemon already has is not removed ('existing effects are not removed')", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }, "p2");
            w.P2.Active!.StatusConditions.Add(StatusCondition.Poisoned); w.Engine.RebaselineInvariants(); Tool(w, "p2", ClearVeil, w.P2.Active!); Check.Eq(1, w.P2.Active!.StatusConditions.Count);
        });

        // ---- closing mutation survivors
        foreach (var only in new[] { "Glameow", "Stunky", "Croagunk" })
            yield return ($"Team Galactic Grunt: {only} alone in the deck is found", () =>
            {
                var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); var c = new CardInstance(w.Db.Get("t:" + only).Key, "p1"); w.P1.Deck.Add(c); w.Engine.RebaselineInvariants();
                Play(w, "p1", Grunt); Check.True(w.P1.Hand.Any(h => h.InstanceId == c.InstanceId));
            });
        yield return ("Celestic Town Elder: only ONE Basic comes back even with two in the discard pile", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); }); ToDiscard(w, "p1", w.Db.Get("t:Splash").Key); ToDiscard(w, "p1", w.Db.Get("t:Ember").Key);
            int before = w.P1.Hand.Count; Play(w, "p1", Elder); Check.Eq(before + 1, w.P1.Hand.Count); Check.Eq(1, w.P1.Discard.Count(c => w.Db.Get(c.DefinitionKey).Name is "Splash" or "Ember") );
        });
        yield return ("Mallow: tsareena is healed too (the other name on the card)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Tsareena", "active", "grass"); Real(w, "p2", "t:Dummy", "active"); }); w.P1.Active!.Damage = 30; w.Engine.RebaselineInvariants(); Play(w, "p1", Mallow);
            Check.Eq(0, w.P1.Active!.Damage); Check.Eq(0, w.P1.Active!.AttachedEnergy.Count);
        });
        yield return ("Fisher: three heads bring back three [W] Pokemon", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 4; i++) ToDiscard(w, "p1", w.Db.Get("t:Splash").Key); });
            for (int i = 0; i < 3; i++) w.Rng.Coins.Enqueue(true); Play(w, "p1", Fisher); Check.Eq(3, w.P1.Hand.Count(c => c.DefinitionKey == w.Db.Get("t:Splash").Key));
        });
        yield return ("Small Balloon: a Basic with Retreat Cost 3 and one Energy still can't retreat (it only pays 1 less)", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Heavier", "active", "fire"); Real(w, "p1", "t:Free", "bench"); Real(w, "p2", "t:Dummy", "active"); });
            Tool(w, "p1", SmallBalloon, w.P1.Active!); Check.False(CanRetreat(w, "p1"));
        });
    }
}
