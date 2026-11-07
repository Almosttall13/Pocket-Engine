using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.InformationAndBoardCardTests;

namespace PocketEngine.Tests;

/// <summary>The second batch of A1 cards, each introducing one mechanic: Moltres ex (Energy split by coin count), Ditto (copy any opposing attack), Dragonite (random hits with repeats), Nidoran F (random Pokemon from the deck onto the Bench).</summary>
public static class EnergySplitAndRandomHitCardTests
{
    private const string MoltresEx = "A1:A1-047", Ditto = "A1:A1-205", Dragonite = "A1:A1-185", NidoranF = "A1:A1-166", NidoranM = "A1:A1-169", ArticunoEx = "A1:A1-084", MewEx = "A1a:A1a-032";


    public static IEnumerable<(string Name, Action Body)> All()
    {
        // ============================================================ Moltres ex: Inferno Dance
        yield return ("Moltres ex's Inferno Dance: one Fire Energy per heads, split among the Benched Fire Pokemon however the player likes", () =>
        {
            var w = W(); var moltres = Put(w, "p1", MoltresEx, "active", "fire"); Put(w, "p2", "t:Blob", "active");
            var a = Put(w, "p1", "t:Egg", "bench"); var b = Put(w, "p1", "t:Rapidash", "bench"); var water = Put(w, "p1", "t:Blob", "bench");
            foreach (var c in new[] { true, true, false }) w.Rng.Coins.Enqueue(c);
            P1Attacks(w, "inferno-dance");
            var pending = w.S.PendingChoice!;
            Check.Eq(2, ((DistributeCardinality)pending.Cardinality!).Total);
            Check.Seq(new[] { CandidateIds.Pokemon(a.InstanceId), CandidateIds.Pokemon(b.InstanceId) }.OrderBy(x => x), pending.Candidates!.Select(c => c.Id).OrderBy(x => x));
            Check.Eq(0, a.AttachedEnergy.Count + b.AttachedEnergy.Count, "nothing is attached before the answer");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(a.InstanceId), 1), new Candidate(CandidateIds.Pokemon(b.InstanceId), 1) })));
            Check.Eq(1, a.AttachedEnergy.Count); Check.Eq(1, b.AttachedEnergy.Count); Check.Eq(0, water.AttachedEnergy.Count);
            Check.True(a.AttachedEnergy.All(e => e == "fire"));
            Check.Eq(2, w.Log("EnergyAttached").Count(e => (string)e.Payload["source"]! == "energyZone"));
            Check.Eq("p2", w.S.ActivePlayerId, "the turn ends as after any attack");
        });

        yield return ("Moltres ex's Inferno Dance: all of it may go onto one Pokemon; and the choice survives a save and a load", () =>
        {
            var w = W(); Put(w, "p1", MoltresEx, "active", "fire"); Put(w, "p2", "t:Blob", "active");
            var a = Put(w, "p1", "t:Egg", "bench"); Put(w, "p1", "t:Rapidash", "bench");
            foreach (var c in new[] { true, true, true }) w.Rng.Coins.Enqueue(c);
            P1Attacks(w, "inferno-dance");
            w.Engine.Load(w.Engine.Save());
            var pending = w.S.PendingChoice!; Check.Eq(3, ((DistributeCardinality)pending.Cardinality!).Total);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(a.InstanceId), 3) })));
            Check.Eq(3, w.S.Player("p1").Bench.First(c => c.InstanceId == a.InstanceId).AttachedEnergy.Count);
        });

        yield return ("Moltres ex's Inferno Dance: no heads, or no Benched Fire Pokemon, is not a decision: the attack goes through and attaches nothing", () =>
        {
            var w = W(); Put(w, "p1", MoltresEx, "active", "fire"); Put(w, "p2", "t:Blob", "active"); var a = Put(w, "p1", "t:Egg", "bench");
            foreach (var c in new[] { false, false, false }) w.Rng.Coins.Enqueue(c);
            P1Attacks(w, "inferno-dance");
            Check.True(w.S.PendingChoice == null); Check.Eq(0, a.AttachedEnergy.Count); Check.Eq(1, w.Log("CoinsFlipped").Count());

            var w2 = W(); Put(w2, "p1", MoltresEx, "active", "fire"); Put(w2, "p2", "t:Blob", "active"); var water = Put(w2, "p1", "t:Blob", "bench");
            P1Attacks(w2, "inferno-dance"); // every coin heads by default
            Check.True(w2.S.PendingChoice == null); Check.Eq(0, water.AttachedEnergy.Count); Check.Eq("p2", w2.S.ActivePlayerId);
        });

        // ============================================================ Dragonite: Draco Meteor
        yield return ("Dragonite's Draco Meteor: four random hits of 50 over ALL the opponent's Pokemon (Active and Bench); the same one can be chosen again", () =>
        {
            Func<long, (int[], World)> Run = seed =>
            {
                var w = W(rng: new Rng(seed)); Put(w, "p1", Dragonite, "active", "water", "lightning", "fire", "fire");
                var a = Put(w, "p2", "t:Foe", "active"); var b = Put(w, "p2", "t:Foe", "bench"); var c = Put(w, "p2", "t:Foe", "bench");
                P1Attacks(w, "draco-meteor");
                return (new[] { a.Damage, b.Damage, c.Damage }, w);
            };
            var seen = new HashSet<string>(); var hit = new bool[3];
            for (long seed = 1; seed <= 40; seed++)
            {
                var (damage, w) = Run(seed);
                if (w.P1.Points == 0) Check.Eq(200, damage.Sum(), $"seed {seed}: 4 x 50"); else Check.Eq(200, damage.Sum() + 200, $"seed {seed}: all four hit one Pokemon and Knocked it Out (it leaves play, taking its damage with it)");
                Check.True(damage.All(d => d % 50 == 0));
                var hits = w.Log("DamageApplied").Select(e => e.Data).OfType<DamageApplied>().ToList();
                Check.Eq(200, hits.Sum(h => h.Amount), $"seed {seed}: 4 x 50 in all");
                Check.Eq(hits.Count, hits.Select(h => h.InstanceId).Distinct().Count(), $"seed {seed}: one hit per Pokemon chosen, however many times it was chosen");
                seen.Add(string.Join(",", damage)); for (int i = 0; i < 3; i++) hit[i] |= damage[i] > 0;
                Check.Seq(damage, Run(seed).Item1, "the same seed picks the same Pokemon");
            }
            Check.True(seen.Count > 3, "different seeds give different spreads"); Check.True(hit.All(h => h), "Active and both Benched Pokemon can be hit");
            Check.True(seen.Any(s => s.Split(',').Any(d => d is "100" or "150" or "200")), "a Pokemon can be chosen more than once");
        });

        yield return ("Dragonite's Draco Meteor: a Pokemon chosen every time takes ONE hit of all of it (4 x 50 = 200), and the knockout scores its points", () =>
        {
            var w = W(); Put(w, "p1", Dragonite, "active", "water", "lightning", "fire", "fire"); // the scripted RNG always picks the first candidate
            var first = Put(w, "p2", "t:Blob", "active"); var other = Put(w, "p2", "t:Blob", "bench");
            P1Attacks(w, "draco-meteor");
            Check.Eq(1, w.P1.Points); Check.Eq(0, other.Damage);
            var hit = w.Log("DamageApplied").Select(e => e.Data).OfType<DamageApplied>().Single();
            Check.Eq(200, hit.Amount, "one attack: the four times it was chosen are one hit");
            Check.False(w.P2.AllBoardPokemon().Any(p => p.InstanceId == first.InstanceId));
        });

        yield return ("Dragonite's Draco Meteor with only an Active Pokemon: all four hits land on it", () =>
        {
            var w = W(rng: new Rng(3)); Put(w, "p1", Dragonite, "active", "water", "lightning", "fire", "fire");
            var foe = Put(w, "p2", "t:Psychic Foe", "active");
            P1Attacks(w, "draco-meteor");
            Check.Eq(1, w.P1.Points, "knocked out by exactly 4 x 50"); Check.True(w.P2.Active == null || w.P2.Active.InstanceId != foe.InstanceId);
        });

        yield return ("`withReplacement` is only for a random 'exactly' selection: the loader says so otherwise", () =>
        {
            Func<string, string> Card = selection => $@"{{""setId"":""t"",""setVersion"":1,""cards"":[{{""id"":""T-1"",""name"":""Test"",""cardType"":""pokemon"",""pokemon"":{{""stage"":""basic"",""hp"":50,""types"":[""fire""],""retreatCost"":1,
                ""attacks"":[{{""id"":""a"",""name"":{{""en"":""A""}},""cost"":[""fire""],""effects"":[{{""type"":""Damage"",""amount"":10,""target"":{{""query"":{{""entity"":""pokemon"",""zone"":{{""location"":""bench""}},""owner"":""opponent""}},""selection"":{selection}}}}}]}}]}}}}]}}";
            LoadJson(Card(@"{""cardinality"":{""mode"":""exactly"",""value"":2},""selectionMode"":""random"",""withReplacement"":true}"));
            var ex = Check.Throws<Exception>(() => LoadJson(Card(@"{""cardinality"":{""mode"":""exactly"",""value"":1},""selectionMode"":""choose"",""chooser"":""controller"",""withReplacement"":true}")));
            Check.True(ex.Message.Contains("withReplacement"), ex.Message);
        });

        // ============================================================ Multi-target Damage: Articuno ex
        yield return ("Articuno ex's Blizzard: 80 to the Defending Pokemon and 10 to EACH of the opponent's Benched Pokemon (no weakness on the Bench); a Benched Pokemon that is Knocked Out scores", () =>
        {
            var w = W(); Put(w, "p1", ArticunoEx, "active", "water", "water", "water");
            var foe = Put(w, "p2", "t:Foe", "active"); var b1 = Put(w, "p2", "t:Blob", "bench"); var b2 = Put(w, "p2", "t:Foe", "bench"); var frail = Put(w, "p2", "t:Frail", "bench");
            P1Attacks(w, "blizzard");
            Check.Eq(80, foe.Damage); Check.Eq(10, b1.Damage); Check.Eq(10, b2.Damage);
            Check.False(w.P2.Bench.Any(p => p.InstanceId == frail.InstanceId), "10 damage knocks out a 10 HP Pokemon"); Check.Eq(1, w.P1.Points);
            Check.Eq("p2", w.S.ActivePlayerId);

            var w2 = W(); Put(w2, "p1", ArticunoEx, "active", "water", "water", "water"); var lone = Put(w2, "p2", "t:Foe", "active");
            P1Attacks(w2, "blizzard"); Check.Eq(80, lone.Damage, "no Bench: just the 80");
        });

        // ============================================================ Nidoran F: Call for Family
        yield return ("Nidoran F's Call for Family: a random Nidoran M from the deck goes onto the Bench (and only a Nidoran M); no Nidoran M, or a full Bench, leaves everything as it was", () =>
        {
            Action<CardDatabase> cards = db => { db.Add(World.Mon("Nidoran♂", "darkness", 50)); db.Add(World.Mon("Nidorino", "darkness", 80)); };
            var w = W(cards); Put(w, "p1", NidoranF, "active", "darkness"); Put(w, "p2", "t:Blob", "active");
            Put(w, "p1", "t:Blob", "deck"); Put(w, "p1", "t:Nidorino", "deck"); var m = Put(w, "p1", "t:Nidoran♂", "deck"); Put(w, "p1", "t:Nidoran♂", "deck");
            P1Attacks(w, "call-for-family");
            Check.Eq(1, w.P1.Bench.Count); Check.Eq(m.InstanceId, w.P1.Bench[0].InstanceId); Check.Eq(3, w.P1.Deck.Count);
            Check.True(w.Log("PokemonPlayed").Any(e => (bool)e.Payload["fromEffect"]!));

            var w2 = W(cards); Put(w2, "p1", NidoranF, "active", "darkness"); Put(w2, "p2", "t:Blob", "active"); Put(w2, "p1", "t:Nidorino", "deck");
            P1Attacks(w2, "call-for-family"); Check.Eq(0, w2.P1.Bench.Count); Check.Eq(1, w2.P1.Deck.Count); Check.Eq("p2", w2.S.ActivePlayerId, "the attack was still usable");

            var w3 = W(cards); Put(w3, "p1", NidoranF, "active", "darkness"); Put(w3, "p2", "t:Blob", "active"); Put(w3, "p1", "t:Nidoran♂", "deck");
            for (int i = 0; i < 3; i++) Put(w3, "p1", "t:Blob", "bench");
            P1Attacks(w3, "call-for-family"); Check.Eq(3, w3.P1.Bench.Count); Check.Eq(1, w3.P1.Deck.Count, "a full Bench leaves the card in the deck");
        });

        // ============================================================ Ditto: Copy Anything
        yield return ("Ditto's Copy Anything: any attack of any of the opponent's Pokemon (Active or Benched) is on offer; a payable one is used as this attack against the Defending Pokemon", () =>
        {
            var w = W(); Put(w, "p1", Ditto, "active", "psychic", "psychic"); var foe = Put(w, "p2", "t:Foe", "active"); Put(w, "p2", "t:Psychic Foe", "bench");
            P1Attacks(w, "copy-anything");
            var pending = w.S.PendingChoice!; Check.Eq("attack", pending.Kind);
            Check.Seq(new[] { "t:Foe|ember", "t:Foe|sting", "t:Psychic Foe|mind" }, pending.Options);
            Check.Eq(0, foe.Damage, "nothing happens before the choice");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, "t:Psychic Foe|mind")));
            Check.Eq(40, foe.Damage, "the BENCHED Pokemon's attack, used against the Defending Pokemon");
            Check.Eq("t:Psychic Foe", (string)w.Log("AttackCopied").Single().Payload["fromCardKey"]!); Check.Eq("p2", w.S.ActivePlayerId);
        });

        yield return ("Ditto's Copy Anything: an attack Ditto cannot pay for may be chosen - and then the attack does nothing", () =>
        {
            var w = W(); Put(w, "p1", Ditto, "active", "fire"); var foe = Put(w, "p2", "t:Foe", "active"); Put(w, "p2", "t:Psychic Foe", "bench");
            P1Attacks(w, "copy-anything");
            var pending = w.S.PendingChoice!; Check.Eq(3, pending.Options.Count, "everything is offered, payable or not");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, "t:Psychic Foe|mind")));
            Check.Eq(0, foe.Damage); Check.Eq(0, w.Log("AttackCopied").Count()); Check.Eq("p2", w.S.ActivePlayerId, "the turn still ends");

            var w2 = W(); Put(w2, "p1", Ditto, "active", "fire"); var foe2 = Put(w2, "p2", "t:Foe", "active"); // Sting needs Fire + 1 more
            P1Attacks(w2, "copy-anything", new ChoiceData { InstanceIds = new[] { "t:Foe|sting" } });
            Check.Eq(0, foe2.Damage); Check.False(foe2.StatusConditions.Contains(StatusCondition.Poisoned));
        });

        yield return ("Ditto's Copy Anything: the copied attack's effects apply too; one single attack in play is no decision; only copying attacks in play means nothing to copy", () =>
        {
            var w = W(); Put(w, "p1", Ditto, "active", "fire", "fire"); var foe = Put(w, "p2", "t:Foe", "active");
            P1Attacks(w, "copy-anything", new ChoiceData { InstanceIds = new[] { "t:Foe|sting" } });
            Check.True(foe.StatusConditions.Contains(StatusCondition.Poisoned) || foe.Damage == 10, "Sting's damage and Poison");
            Check.Eq(10 + 10, foe.Damage, "10, and the Poison checkup after the turn ends"); Check.True(foe.StatusConditions.Contains(StatusCondition.Poisoned));

            var w2 = W(); Put(w2, "p1", Ditto, "active", "psychic"); var lone = Put(w2, "p2", "t:Blob", "active"); Put(w2, "p2", "t:Psychic Foe", "bench");
            // two Pokemon but only one has attacks: auto-picked
            P1Attacks(w2, "copy-anything"); Check.True(w2.S.PendingChoice == null);

            var w3 = W(); Put(w3, "p1", Ditto, "active", "colorless"); var other = Put(w3, "p2", Ditto, "active");
            P1Attacks(w3, "copy-anything"); Check.True(w3.S.PendingChoice == null); Check.Eq(0, other.Damage); Check.Eq("p2", w3.S.ActivePlayerId, "Ditto cannot copy Ditto");
        });

        yield return ("Ditto's Copy Anything survives a save and a load in the middle of the choice, and a Mew ex's Genome Hacking still only offers the Defending Pokemon's payable attacks", () =>
        {
            var w = W(); Put(w, "p1", Ditto, "active", "psychic", "psychic"); var foe = Put(w, "p2", "t:Foe", "active"); Put(w, "p2", "t:Psychic Foe", "bench");
            P1Attacks(w, "copy-anything"); w.Engine.Load(w.Engine.Save());
            var pending = w.S.PendingChoice!; Check.Eq(3, pending.Options.Count);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, "t:Psychic Foe|mind")));
            var after = w.S.Player("p2").Active!; Check.Eq(40, after.Damage - (after.StatusConditions.Contains(StatusCondition.Poisoned) ? 10 : 0));

            var w2 = W(); Put(w2, "p1", MewEx, "active", "fire", "fire", "fire"); Put(w2, "p2", "t:Foe", "active"); Put(w2, "p2", "t:Psychic Foe", "bench");
            P1Attacks(w2, "genome-hacking"); Check.Seq(new[] { "ember", "sting" }, w2.S.PendingChoice!.Options);
        });
    }
}
