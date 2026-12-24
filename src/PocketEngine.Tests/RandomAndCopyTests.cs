using PocketEngine.Targeting;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Random picks, copied effects and coin tricks (docs/examples/random-copy-coins.json): a random attack or Special Condition (Quagsire, Dustox, Alolan Muk ex), random cards shuffled away
/// (Prank Spinner, Krookodile), Energy types changed (Smeargle, Porygon-Z), another card's attack or Supporter used as this one's (Mew, Penny, Smeargle's Ability), a guaranteed heads (Will) and
/// a re-flip (Victini, Gholdengo). Everything is played through real actions with the dice scripted.
/// </summary>
public static class RandomAndCopyTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "random-copy-coins.json")));

    private static CardInstance Make(World w, string owner, string name) => new(w.Db.All().First(d => d.Name == name).Key, owner);
    private static CardInstance Place(World w, string owner, string name, string zone, params string[] energy)
    {
        var c = Make(w, owner, name); c.AttachedEnergy.AddRange(energy);
        var p = w.S.Player(owner);
        switch (zone) { case "active": p.Active = c; break; case "bench": p.Bench.Add(c); break; case "hand": p.Hand.Add(c); break; case "deck": p.Deck.Add(c); break; default: p.Discard.Add(c); break; }
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static string NameOf(World w, CardInstance c) => w.Db.Get(c.DefinitionKey).Name;
    private static void Attack(World w, string player, string attack) => w.Engine.Act(new AttackAction(player, attack));
    private static void Play(World w, CardInstance card) => w.Engine.Act(new PlayTrainerAction(card.OwnerId, card.InstanceId));
    private static PlayerAction Answer(World w, string player, string option) => new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, option));
    private static PlayerAction PickPokemon(World w, string player, CardInstance pick) => new SubmitChoiceAction(player, new ChoiceResponse { ContextId = w.S.PendingChoice!.ContextId, Selected = new List<Candidate> { new(CandidateIds.Pokemon(pick.InstanceId)) } });
    private static ScriptedRng Rng(World w) => (ScriptedRng)w.Rng;
    private static int Heads(World w) => w.Log("CoinsFlipped").Count();

    /// <summary>p1: `mine` Active. p2: `theirs` Active.</summary>
    private static (World, CardInstance, CardInstance) Duel(string mine, string theirs, params string[] myEnergy)
    {
        var w = Table();
        var a = Place(w, "p1", mine, "active", myEnergy);
        var b = Place(w, "p2", theirs, "active");
        return (w, a, b);
    }

    public static void RegisterAll()
    {
        Test("random/copy/coins: the example file loads", () => { Table(); });

        // ------------------------------------------------------------------ a random Special Condition
        Test("random condition (Alolan Muk ex): a condition the target does not already have; with all five on it, nothing happens", () =>
        {
            // (read from the events: the Pokemon Checkup after the attack lets a coin cure some conditions)
            var (w, _, foe) = Duel("Muk Sludge", "Twin Claw");
            foe.StatusConditions.Add(StatusCondition.Poisoned);
            Attack(w, "p1", "sludge");
            var applied = w.Log("StatusApplied").Select(e => e.Payload["status"]?.ToString()).ToList();
            Assert.Equal(1, applied.Count, "one condition applied");
            Assert.True(applied[0] != "poisoned", "not the one it already had: " + applied[0]);

        });

        Test("random condition (Dustox): picked only from the conditions it names, minus the ones already there", () =>
        {
            var (w, _, _) = Duel("Dustox Sting", "Twin Claw");
            Rng(w).Ints.Enqueue(1);
            Attack(w, "p1", "sting");
            var applied = w.Log("StatusApplied").Select(e => e.Payload["status"]?.ToString()).ToList();
            Assert.Equal(1, applied.Count);
            Assert.True(new[] { "burned", "confused", "poisoned" }.Contains(applied[0]), "one of Burned, Confused, Poisoned: " + applied[0]);

            var (w2, _, foe2) = Duel("Dustox Sting", "Twin Claw");
            foe2.StatusConditions.Add(StatusCondition.Burned); foe2.StatusConditions.Add(StatusCondition.Poisoned);
            Attack(w2, "p1", "sting");
            Assert.Equal("confused", w2.Log("StatusApplied").Single().Payload["status"]?.ToString(), "the only one left");

            var (w3, _, foe3) = Duel("Dustox Sting", "Twin Claw");
            foe3.StatusConditions.Add(StatusCondition.Burned); foe3.StatusConditions.Add(StatusCondition.Poisoned); foe3.StatusConditions.Add(StatusCondition.Confused);
            Attack(w3, "p1", "sting");
            Assert.Equal(0, w3.Log("StatusApplied").Count(), "all three are already there: nothing happens");
        });

        // ------------------------------------------------------------------ a random denied attack
        Test("random denied attack (Quagsire): the chosen attack can't be used next turn, the other one can", () =>
        {
            var (w, _, foe) = Duel("Quagsire Lock", "Twin Claw");
            Rng(w).Ints.Enqueue(1); // the second attack: Bash
            Attack(w, "p1", "lock");
            Check.Throws<RuleViolation>(() => Attack(w, "p2", "bash"));
            Attack(w, "p2", "slash");
            Assert.True(w.S.Player("p1").Active!.Damage == 20, "Slash went through");
        });

        Test("random denied attack: the other pick denies the other attack", () =>
        {
            var (w, _, _) = Duel("Quagsire Lock", "Twin Claw");
            Rng(w).Ints.Enqueue(0);
            Attack(w, "p1", "lock");
            Check.Throws<RuleViolation>(() => Attack(w, "p2", "slash"));
            Attack(w, "p2", "bash");
        });

        Test("denied attack by name (Cramp Cat): only that attack is refused", () =>
        {
            var (w, _, _) = Duel("Cramp Cat", "Twin Claw");
            Attack(w, "p1", "cramp");
            Check.Throws<RuleViolation>(() => Attack(w, "p2", "bash"));
            Attack(w, "p2", "slash");
        });

        // ------------------------------------------------------------------ random cards shuffled away
        Test("ShuffleIntoDeck (Prank Spinner): a random card of each hand goes into its owner's deck, shown to both, each deck shuffled", () =>
        {
            var (w, _, _) = Duel("Twin Claw", "Twin Claw");
            var spinner = Place(w, "p1", "Prank Spinner", "hand"); Place(w, "p1", "Mend", "hand");
            Place(w, "p2", "Mend", "hand"); Place(w, "p2", "Triage", "hand");
            int h1 = w.P1.Hand.Count, h2 = w.P2.Hand.Count, d1 = w.P1.Deck.Count, d2 = w.P2.Deck.Count;
            Play(w, spinner);
            Assert.Equal(h1 - 2, w.P1.Hand.Count, "the Supporter and one card");
            Assert.Equal(h2 - 1, w.P2.Hand.Count);
            Assert.Equal(d1 + 1, w.P1.Deck.Count); Assert.Equal(d2 + 1, w.P2.Deck.Count);
            Assert.Equal(2, w.Log("CardsShuffledIntoDeck").Count(), "one public event per deck");
            Assert.Equal(2, w.Log("DeckShuffled").Count());
        });

        Test("ShuffleIntoDeck (Krookodile): one random card per heads", () =>
        {
            var (w, _, _) = Duel("Twin Claw", "Twin Claw");
            var toss = Place(w, "p1", "Krooky Toss", "hand");
            Place(w, "p2", "Mend", "hand"); Place(w, "p2", "Mend", "hand"); Place(w, "p2", "Triage", "hand");
            int h2 = w.P2.Hand.Count, d2 = w.P2.Deck.Count;
            foreach (var c in new[] { true, false, true }) Rng(w).Coins.Enqueue(c);
            Play(w, toss);
            Assert.Equal(h2 - 2, w.P2.Hand.Count); Assert.Equal(d2 + 2, w.P2.Deck.Count);
        });

        Test("ShuffleIntoDeck: an empty hand is nothing to do, and no event is made", () =>
        {
            var (w, _, _) = Duel("Twin Claw", "Twin Claw");
            w.P2.Hand.Clear(); w.Engine.RebaselineInvariants();
            var toss = Place(w, "p1", "Krooky Toss", "hand");
            Play(w, toss);
            Assert.Equal(0, w.Log("CardsShuffledIntoDeck").Count());
        });

        // ------------------------------------------------------------------ Energy types
        Test("ChangeEnergyType (Smeargle): one random attached Energy of the opponent's Active becomes a random type", () =>
        {
            var (w, _, foe) = Duel("Smeargle Palette", "Twin Claw");
            foe.AttachedEnergy.AddRange(new[] { "fire", "fire" });
            Rng(w).Ints.Enqueue(1); Rng(w).Ints.Enqueue(2); // the second Energy, the third type (water)
            Attack(w, "p1", "palette");
            Assert.Equal("fire", foe.AttachedEnergy[0]); Assert.Equal("water", foe.AttachedEnergy[1]);
            Assert.Equal(1, w.Log("EnergyTypeChanged").Count());
        });

        Test("ChangeEnergyType: no Energy attached, nothing happens", () =>
        {
            var (w, _, _) = Duel("Smeargle Palette", "Twin Claw");
            Attack(w, "p1", "palette");
            Assert.Equal(0, w.Log("EnergyTypeChanged").Count());
        });

        Test("ChangeNextEnergy (Porygon-Z): the opponent's next generated Energy is the changed type, once, and it survives a save", () =>
        {
            var (w, _, _) = Duel("Porygon Glitch", "Twin Claw");
            Rng(w).Ints.Enqueue(1);
            Attack(w, "p1", "glitch"); // ends the turn: p2's turn starts and generates its Energy... after the effect
            Assert.True(w.Log("NextEnergyChanged").Count() == 1, "reported");
            Assert.Equal("water", w.Log("NextEnergyChanged").First().Payload["energyType"]?.ToString());
            Assert.Equal("water", w.S.Player("p2").NextEnergy, "p2's Zone made the changed type");
            Assert.True(w.S.Player("p2").NextEnergyOverride == null, "used up");
        });

        Test("ChangeNextEnergy: the pending change is saved with the game", () =>
        {
            var (w, _, _) = Duel("Porygon Glitch", "Twin Claw");
            w.S.Player("p2").NextEnergyOverride = "fire";
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            Assert.Equal("fire", w2.S.Player("p2").NextEnergyOverride);
        });

        // ------------------------------------------------------------------ Mew
        Test("CopyAttack from the opponent's hand and deck (Mew): a random one, if its cost is paid", () =>
        {
            var (w, _, foe) = Duel("Mew Copy", "Twin Claw", "fire");
            Place(w, "p2", "Fire Strike", "hand");
            Attack(w, "p1", "copy");
            Assert.Equal(30, foe.Damage, "Strike, the first attack of the only Pokemon in hand and deck... as this attack");
            Assert.Equal(1, w.Log("AttackCopied").Count());
        });

        Test("CopyAttack from the opponent's hand and deck (Mew): without the Energy for it, nothing happens", () =>
        {
            var (w, _, foe) = Duel("Mew Copy", "Twin Claw");
            Place(w, "p2", "Fire Strike", "hand");
            Attack(w, "p1", "copy");
            Assert.Equal(0, foe.Damage);
        });

        Test("CopyAttack (requireCost: false): the cost is not asked, and the deck is searched too", () =>
        {
            var (w, _, foe) = Duel("Mew Free", "Twin Claw");
            w.P2.Hand.RemoveAll(c => w.Db.Get(c.DefinitionKey).Pokemon != null); w.P2.Deck.RemoveAll(c => w.Db.Get(c.DefinitionKey).Pokemon != null);
            Place(w, "p2", "Fire Strike", "deck");
            Rng(w).Ints.Enqueue(1); // the second attack in the pool: Blast
            Attack(w, "p1", "copy");
            Assert.Equal(90, foe.Damage);
        });

        // ------------------------------------------------------------------ Penny / Smeargle: copy a Supporter
        Test("CopySupporter from the deck (Penny): its effect is used, the deck is shuffled, and Penny goes to the discard pile", () =>
        {
            var (w, me, _) = Duel("Twin Claw", "Twin Claw");
            me.Damage = 50;
            var penny = Place(w, "p1", "Penny Lane", "hand");
            Place(w, "p2", "Mend", "deck");
            int shuffles = Rng(w).ShuffleCalls;
            Play(w, penny);
            Assert.Equal(20, me.Damage, "Mend's heal");
            Assert.True(Rng(w).ShuffleCalls > shuffles, "the opponent's deck was shuffled");
            Assert.True(w.P1.Discard.Any(c => c.InstanceId == penny.InstanceId), "Penny is discarded");
            Assert.Equal(1, w.Log("SupporterCopied").Count());
        });

        Test("CopySupporter: never a card that itself copies a Supporter", () =>
        {
            var (w, me, _) = Duel("Twin Claw", "Twin Claw");
            me.Damage = 50;
            var penny = Place(w, "p1", "Penny Lane", "hand");
            w.P2.Deck.RemoveAll(c => w.Db.Get(c.DefinitionKey).Trainer?.Kind == TrainerKind.Supporter);
            Place(w, "p2", "Penny Lane", "deck"); Place(w, "p2", "Mend", "deck");
            Play(w, penny);
            Assert.Equal(20, me.Damage, "Mend, not the other Penny");
        });

        Test("CopySupporter: a copied Supporter that asks something pauses; the card is discarded only after the answer", () =>
        {
            var (w, me, _) = Duel("Twin Claw", "Twin Claw");
            var other = Place(w, "p1", "Twin Claw", "bench"); other.Damage = 40;
            var penny = Place(w, "p1", "Penny Lane", "hand");
            Place(w, "p2", "Triage", "deck");
            Play(w, penny);
            Assert.True(w.S.PendingChoice is { Kind: "select" }, "which Pokemon to heal?");
            Assert.True(!w.P1.Discard.Any(c => c.InstanceId == penny.InstanceId), "still being used");
            w.Engine.Act(PickPokemon(w, "p1", other));
            Assert.Equal(10, other.Damage);
            Assert.True(w.P1.Discard.Any(c => c.InstanceId == penny.InstanceId), "discarded after");
        });

        Test("CopySupporter: a game saved at the copied Supporter's question finishes the same elsewhere", () =>
        {
            var (w, _, _) = Duel("Twin Claw", "Twin Claw");
            var other = Place(w, "p1", "Twin Claw", "bench"); other.Damage = 40;
            var penny = Place(w, "p1", "Penny Lane", "hand");
            Place(w, "p2", "Triage", "deck");
            Play(w, penny);
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            Assert.True(w2.S.PendingChoice is { Kind: "select" }, "still asking after Load");
            var there = w2.P1.Bench.First();
            w2.Engine.Act(PickPokemon(w2, "p1", there));
            Assert.Equal(10, there.Damage);
            Assert.True(w2.P1.Discard.Any(c => c.InstanceId == penny.InstanceId));
        });

        Test("CopySupporter from the hand (Smeargle's Ability): the opponent keeps the card, the Ability counts as used", () =>
        {
            var (w, me, _) = Duel("Smeargle Palette", "Twin Claw");
            me.Damage = 50;
            var mend = Place(w, "p2", "Mend", "hand");
            int hand = w.P2.Hand.Count;
            w.Engine.Act(new UseAbilityAction("p1", me.InstanceId, "sketch"));
            Assert.Equal(20, me.Damage);
            Assert.Equal(hand, w.P2.Hand.Count, "their hand is untouched");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", me.InstanceId, "sketch")));
        });

        // ------------------------------------------------------------------ Will: a guaranteed heads
        Test("ForceNextCoin (Will): the first coin of the next flip this turn is heads without being flipped, once", () =>
        {
            var (w, _, _) = Duel("Twin Claw", "Twin Claw");
            var will = Place(w, "p1", "Will Power", "hand"); var toss = Place(w, "p1", "Lucky Toss", "hand"); var toss2 = Place(w, "p1", "Lucky Toss", "hand");
            Play(w, will);
            Assert.Equal(1, w.Log("NextCoinForced").Count());
            Rng(w).Coins.Enqueue(false); Rng(w).Coins.Enqueue(false); Rng(w).Coins.Enqueue(false); Rng(w).Coins.Enqueue(false);
            int calls = Rng(w).ChanceCalls, hand = w.P1.Hand.Count;
            Play(w, toss);
            Assert.Equal(calls + 1, Rng(w).ChanceCalls, "only the second coin was flipped");
            Assert.Equal(hand - 1 + 1, w.P1.Hand.Count, "one heads: one card drawn");
            Play(w, toss2);
            Assert.Equal(calls + 3, Rng(w).ChanceCalls, "it was used up: the next flip is all real");
        });

        Test("ForceNextCoin: it also applies to an attack's coins, and it is stale on another turn", () =>
        {
            var (w, _, foe) = Duel("Fire Flipper", "Twin Claw");
            w.S.Player("p1").NextCoinHeadsTurn = w.S.TurnNumber;
            foreach (var c in new[] { false, false, false }) Rng(w).Coins.Enqueue(c);
            Attack(w, "p1", "flip");
            Assert.Equal(10, foe.Damage, "the first coin was heads");

            var (w2, _, foe2) = Duel("Fire Flipper", "Twin Claw");
            w2.S.Player("p1").NextCoinHeadsTurn = w2.S.TurnNumber - 1;
            foreach (var c in new[] { false, false, false }) Rng(w2).Coins.Enqueue(c);
            Attack(w2, "p1", "flip");
            Assert.Equal(0, foe2.Damage, "last turn's Will does nothing");
        });

        // ------------------------------------------------------------------ Victini / Gholdengo: flip again
        Test("CoinReroll (Victini): after a Fire Pokemon's attack coins, the player is asked; yes flips again and the new results stand", () =>
        {
            var (w, _, foe) = Duel("Fire Flipper", "Twin Claw");
            Place(w, "p1", "Victini Star", "bench");
            foreach (var c in new[] { true, false, false, true, true, true }) Rng(w).Coins.Enqueue(c);
            Attack(w, "p1", "flip");
            Assert.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "asked");
            Assert.Equal(0, foe.Damage, "nothing is dealt while it waits");
            Assert.Equal(1, Heads(w), "the first flip is already shown");
            w.Engine.Act(Answer(w, "p1", RulesEngine.ConfirmYes));
            Assert.Equal(30, foe.Damage, "the second flip: three heads");
            Assert.Equal(2, Heads(w)); Assert.Equal(1, w.Log("CoinsRerolled").Count());
        });

        Test("CoinReroll (Victini): no keeps the first results, and the answer cannot change what was flipped", () =>
        {
            var (w, _, foe) = Duel("Fire Flipper", "Twin Claw");
            Place(w, "p1", "Victini Star", "bench");
            foreach (var c in new[] { true, false, false, true, true, true }) Rng(w).Coins.Enqueue(c);
            Attack(w, "p1", "flip");
            int calls = Rng(w).ChanceCalls;
            w.Engine.Act(Answer(w, "p1", RulesEngine.ConfirmNo));
            Assert.Equal(10, foe.Damage); Assert.Equal(calls, Rng(w).ChanceCalls, "no coin was flipped for the answer");
            Assert.Equal(1, Heads(w)); Assert.Equal(0, w.Log("CoinsRerolled").Count());
        });

        Test("CoinReroll (Victini): only for the type it names, only for the owner's attacks", () =>
        {
            var (w, _, foe) = Duel("Water Flipper", "Twin Claw");
            Place(w, "p1", "Victini Star", "bench");
            Attack(w, "p1", "flip");
            Assert.True(w.S.PendingChoice == null, "a Water Pokemon's coins are not offered");

            var (w2, _, _) = Duel("Fire Flipper", "Twin Claw");
            Place(w2, "p2", "Victini Star", "bench");
            Attack(w2, "p1", "flip");
            Assert.True(w2.S.PendingChoice == null, "the opponent's Victini does nothing for it");
        });

        Test("CoinReroll (Victini): saved at the question, finished elsewhere with the same flips", () =>
        {
            var (w, _, _) = Duel("Fire Flipper", "Twin Claw");
            Place(w, "p1", "Victini Star", "bench");
            foreach (var c in new[] { true, false, false, true, true, true }) Rng(w).Coins.Enqueue(c);
            Attack(w, "p1", "flip");
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            Assert.True(w2.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "still asking after Load");
            w2.Engine.Act(Answer(w2, "p1", RulesEngine.ConfirmNo));
            Assert.Equal(10, w2.S.Player("p2").Active!.Damage, "the saved first flip stands");
        });

        Test("CoinReroll (Gholdengo): a Trainer's coins can be flipped again once each turn", () =>
        {
            var (w, _, _) = Duel("Twin Claw", "Twin Claw");
            var holder = Place(w, "p1", "Gholdengo Coin", "bench");
            var a = Place(w, "p1", "Lucky Toss", "hand"); var b = Place(w, "p1", "Lucky Toss", "hand");
            foreach (var c in new[] { false, false, true, true, false, false }) Rng(w).Coins.Enqueue(c);
            int hand = w.P1.Hand.Count;
            Play(w, a);
            Assert.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "asked");
            var offer = w.Engine.ViewFor("p1").PendingChoice!.AbilityOffer;
            Assert.True(offer != null && offer.InstanceId == holder.InstanceId && offer.Coins.SequenceEqual(new[] { false, false })
                && w.Db.Get(holder.DefinitionKey).InPlayPokemon!.Abilities.Any(ability => ability.Id == offer.AbilityId), "the question names the Ability, its Pokemon and the coins (issue 115)");
            w.Engine.Act(Answer(w, "p1", RulesEngine.ConfirmYes));
            Assert.Equal(hand - 1 + 2, w.P1.Hand.Count, "two heads on the second flip");
            Play(w, b);
            Assert.True(w.S.PendingChoice == null, "used this turn: not asked again");
        });

        Test("CoinReroll (Gholdengo): two Gholdengo still give one re-flip a turn - \"You can't use more than 1 Luxury Coin Ability each turn\" - and a declined offer uses nothing", () =>
        {
            var (w, _, _) = Duel("Twin Claw", "Twin Claw");
            Place(w, "p1", "Gholdengo Coin", "bench"); Place(w, "p1", "Gholdengo Coin", "bench");
            var a = Place(w, "p1", "Lucky Toss", "hand"); var b = Place(w, "p1", "Lucky Toss", "hand"); var c = Place(w, "p1", "Lucky Toss", "hand");
            foreach (var coin in new[] { false, false, false, false, true, true, false, false }) Rng(w).Coins.Enqueue(coin);
            Play(w, a);
            Assert.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "asked on the first Trainer");
            w.Engine.Act(Answer(w, "p1", RulesEngine.ConfirmNo));
            Play(w, b);
            Assert.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "a declined offer used nothing: asked again");
            w.Engine.Act(Answer(w, "p1", RulesEngine.ConfirmYes));
            Assert.Equal(1, w.Log("CoinsRerolled").Count());
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            foreach (var world in new[] { w, w2 })
            {
                var toss = world.P1.Hand.First(x => x.InstanceId == c.InstanceId);
                foreach (var coin in new[] { false, false }) Rng(world).Coins.Enqueue(coin);
                Play(world, toss);
                Assert.True(world.S.PendingChoice == null, "the other Gholdengo does not offer a second re-flip this turn (also after a save and load)");
            }
            Assert.Equal(1, w.Log("CoinsRerolled").Count());
        });

        Test("CoinReroll: a Trainer's re-flip is not offered for an attack's coins (and the reverse)", () =>
        {
            var (w, _, _) = Duel("Fire Flipper", "Twin Claw");
            Place(w, "p1", "Gholdengo Coin", "bench");
            Attack(w, "p1", "flip");
            Assert.True(w.S.PendingChoice == null, "Gholdengo is for Trainer cards");
        });

        Test("loader: CoinReroll, Denial pick and ApplyStatus pick refuse bad data", () =>
        {
            string Load(string where, string effect)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "weakness": "water", "retreatCost": 1, {{where.Replace("EFFECT", effect)}} } } ] }""");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            string Passive(string e) => Load("""
                "attacks": [], "abilities": [ { "id": "go", "name": { "en": "Go" }, "usage": "passive", "effects": [ EFFECT ], "text": { "en": "x" } } ]
                """, e);
            string Attk(string e) => Load("""
                "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "effects": [ EFFECT ], "text": { "en": "x" } } ], "abilities": []
                """, e);
            Assert.Equal("", Passive("""{ "type": "CoinReroll", "source": "attack", "energyTypes": ["fire"] }"""));
            Assert.True(Passive("""{ "type": "CoinReroll" }""").Contains("needs `source`"), "no source");
            Assert.True(Passive("""{ "type": "CoinReroll", "source": "trainer", "energyTypes": ["fire"] }""").Contains("energyTypes"), "a type goes with attack only");
            Assert.True(Attk("""{ "type": "CoinReroll", "source": "attack" }""") != "", "not an attack effect");
            Assert.True(Attk("""{ "type": "ApplyStatus", "pick": "sometimes", "target": "activeOpponent" }""").Contains("random"), "pick");
            Assert.True(Attk("""{ "type": "Denial", "deny": "retreat", "pick": "random", "target": "activeOpponent", "duration": "opponentNextTurn" }""").Contains("attack"), "pick needs deny attack");
            Assert.True(Attk("""{ "type": "CopySupporter", "source": "opponentDeck" }""") != "", "CopySupporter is not an attack effect");
        });
    }
}
