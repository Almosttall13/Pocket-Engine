using System.Text.Json;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The RESULT CONTRACT (docs/effect-contract.md, `Produces`), checked against a table of scenarios the way <see cref="PauseContractTests"/> checks the pause contract.
/// A primitive declares which results it can leave under an `id` (a selection, a count, a verdict); the loader trusts that to accept or refuse references. For every primitive in
/// the table: it records nothing it did not declare (checked on every step by EffectRunner.VerifyProducts), it records everything it declared (otherwise the loader would accept a reference
/// that reads nothing), what it recorded survives being written out and read back (a saved game paused in the middle of a sequence), and the effect runner marks it as having run.
/// A primitive that produces something and is in neither the table nor the explicit "not covered" list fails, so a new primitive has to be added to one or the other.
/// </summary>
public static class ResultContractTests
{
    private sealed record Row(string Primitive, string Name, Func<World, CardInstance, EffectData> Effect, Action<World, CardInstance>? Prepare = null, bool[]? Coins = null);

    /// <summary>p1: Fire Active (2 Fire Energy, 20 damage) + one Benched Water (a Water Energy); p2: Big Active + a Benched Water. A deck of three cards for p1.</summary>
    private static (World, CardInstance) Table(Action<World, CardInstance>? prepare)
    {
        var w = new World();
        var me = w.Put("p1", "Fire", "active", "fire", "fire"); me.Damage = 20;
        w.Put("p1", "Water", "bench", "water");
        w.Put("p2", "Big", "active"); w.Put("p2", "Water", "bench");
        for (var i = 0; i < 3; i++) w.P1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p1"));
        w.Engine.RebaselineInvariants();
        prepare?.Invoke(w, me);
        return (w, me);
    }

    private static readonly Row[] Rows =
    {
        new("Damage", "a named target", (_, _) => E("Damage", "activeOpponent", amount: 10)),
        new("KnockOut", "a named target", (_, _) => E("KnockOut", "activeOpponent")),
        new("SetRemainingHp", "a named target", (_, _) => E("SetRemainingHp", "activeOpponent", amount: 10)),
        new("Heal", "a named target", (_, _) => E("Heal", "activeSelf", amount: 10)),
        new("ApplyStatus", "a named target", (_, _) => E("ApplyStatus", "activeOpponent", status: "poisoned")),
        new("RemoveStatus", "a named target", (_, _) => E("RemoveStatus", "activeSelf"), (_, me) => me.StatusConditions.Add(StatusCondition.Poisoned)),
        new("ShuffleHandIntoDeck", "my own hand", (_, _) => E("ShuffleHandIntoDeck", "self")),
        new("ShuffleDeck", "my own deck", (_, _) => E("ShuffleDeck", "self")),
        new("Draw", "a fixed number", (_, _) => E("Draw", "self", amount: 2)),
        new("EnergyDiscard", "one named type from a named Pokemon", (_, _) => E("EnergyDiscard", "activeSelf", energyType: "fire", amount: 1)),
        new("AttachEnergy", "from the Energy Zone to a named Pokemon", (_, _) => E("AttachEnergy", "activeSelf", energyType: "fire", source: "energyZone")),
        new("MoveEnergy", "from the only Benched Pokemon to the Active", (_, _) => E("MoveEnergy", source: "benchSelf", destination: "activeSelf", energyType: "water", amount: 1)),
        new("ChangeEnergyType", "a named target holding Energy", (_, _) => E("ChangeEnergyType", "activeOpponent"), (w, _) => w.P2.Active!.AttachedEnergy.Add("fire")),
        new("FlipCoins", "two coins with a pinned target", (_, _) => E("FlipCoins", "activeSelf", coins: 2), Coins: new[] { true, false }),
    };

    /// <summary>
    /// Primitives that declare a result and are not in the table yet, each with why. The test fails when one of these gains a row (delete it from here) or stops existing,
    /// so the list cannot go stale; and a new primitive that produces a result has to be added to the table or to this list - on purpose.
    /// </summary>
    private static readonly Dictionary<string, string> NotCovered = new()
    {
        ["CreateCard"] = "needs a card of that name in the database; its Count (1 when the card was made) and the hand it lands in are checked in C1RentalTests",
        ["Search"] = "asks the player which card (a pause), covered by the pause table",
        ["TakeRandomFromOpponentDiscard"] = "needs an Item in the opponent's discard pile; its Count (1 when a card was taken) and the card's change of owner are checked in ThievingMachineTests",
        ["SearchRandom"] = "needs a deck holding matching cards; its Count is covered by the Draw-style checks in CardEffectTests",
        ["Discard"] = "needs a hand/deck arrangement and a choice",
        ["RevealDeck"] = "needs a deck holding known cards; its Targets and Count are read by Golurk's and Wobbuffet's attacks in MissingCardEffectTests",
        ["ShuffleIntoDeck"] = "needs hands holding cards and a canonical target; its Count and Targets are checked in RandomAndCopyTests",
        ["SwapWithDeck"] = "needs a hand and a deck holding matching cards and a canonical target; its Count (1 when a switch happened, 0 when the deck had no match) and the Targets (the card chosen from the hand) are checked in TrainerWave4cTests",
        ["EvolveFromHand"] = "needs an evolution line in the hand (the built-in test cards have none); its Targets and Count are checked in C1EvolveFromHandTests",
        ["EvolveFromDeck"] = "needs an evolution line in the deck (the built-in test cards have none); its Targets and Count are checked in TriggerPrimitiveTests",
        ["PutOnBench"] = "needs a Basic Pokemon in hand and a choice",
        ["AttachTool"] = "needs a Tool in hand",
        ["MoveDamage"] = "needs damage on two Pokemon and a choice",
        ["Switch"] = "asks which Benched Pokemon comes up (a pause)",
        ["ReturnPokemon"] = "needs an evolved or tooled Pokemon",
        ["Devolve"] = "needs an evolved Pokemon",
        ["ArrangeDeckTop"] = "asks for an order (a pause)",
        ["Reaction"] = "standing: its target is recorded, nothing else",
        ["DamageModifier"] = "standing: its target is recorded, nothing else",
        ["DamagePrevention"] = "standing: its target is recorded, nothing else",
        ["EffectPrevention"] = "standing: its target is recorded, nothing else",
        ["VariableDamage"] = "attack-only: needs an attack in progress",
        ["Denial"] = "standing: its target is recorded, nothing else",
        ["ExtraRandomPick"] = "standing: leaves a timed tag, records nothing",
        ["CostModifier"] = "standing: its target is recorded, nothing else",
        ["RetreatCost"] = "standing: its target is recorded, nothing else (the old name of CostModifier)",
    };

    private static ResultKinds Kinds(ResolvedResult r) => (r.Targets != null ? ResultKinds.Targets : 0) | (r.Count != null ? ResultKinds.Count : 0) | (r.Triggered != null ? ResultKinds.Verdict : 0);

    public static void RegisterAll()
    {
        var observed = new Dictionary<string, ResultKinds>();

        foreach (var row in Rows)
        {
            Test($"result contract: {row.Primitive} - {row.Name}", () =>
            {
                var (w, me) = Table(row.Prepare);
                foreach (var c in row.Coins ?? Array.Empty<bool>()) w.Rng.Coins.Enqueue(c);
                var effect = row.Effect(w, me) with { Id = "x" };
                var ctx = w.Ctx("p1", me.InstanceId);
                var (_, remaining) = EffectRunner.RunEffectsResumable(ctx, new[] { effect });
                Assert.True(remaining == null, "the scenario must run to completion without asking anything");
                Assert.True(ctx.Results.TryGetValue("x", out var result), "the effect left no result under its id");
                Assert.True(result!.Ran == true, "the runner marks a completed effect as having run");
                observed[row.Primitive] = (observed.TryGetValue(row.Primitive, out var seen) ? seen : 0) | Kinds(result);

                var written = JsonSerializer.Serialize(ctx.Results);
                var readBack = JsonSerializer.Deserialize<Dictionary<string, ResolvedResult>>(written)!;
                Assert.Equal(written, JsonSerializer.Serialize(readBack), "results written to a save and read back are the same");
            });
        }

        Test("result contract: each primitive in the table records everything it declares", () =>
        {
            var registry = new Registries().Effects;
            foreach (var primitive in Rows.Select(r => r.Primitive).Distinct())
            {
                var declared = registry.Get(primitive).Produces!.Value;
                Assert.True(observed.TryGetValue(primitive, out var got), $"{primitive} was never run (did a row fail?)");
                Assert.True((declared & ~got) == 0, $"{primitive} declares {declared} but the scenarios only ever recorded {got}: either the declaration over-promises (the loader would accept references that read nothing) or a row is missing");
            }
        });

        Test("result contract: every primitive that produces a result is in the table or explicitly marked not covered", () =>
        {
            var registry = new Registries().Effects;
            var covered = Rows.Select(r => r.Primitive).ToHashSet();
            foreach (var type in registry.Types)
            {
                var produces = registry.Get(type).Produces!.Value;
                if (produces == ResultKinds.None) continue;
                Assert.True(covered.Contains(type) || NotCovered.ContainsKey(type), $"'{type}' produces {produces} but has no row in ResultContractTests.Rows and is not listed in NotCovered");
            }
            foreach (var (type, why) in NotCovered)
            {
                Assert.True(registry.TryGet(type, out _), $"NotCovered lists '{type}', which no longer exists ({why})");
                Assert.False(covered.Contains(type), $"'{type}' now has a row: remove it from NotCovered");
            }
        });
    }
}
