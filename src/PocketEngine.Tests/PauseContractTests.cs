using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The PAUSE CONTRACT (docs/effect-contract.md), checked for every primitive that declares MayPause.
/// A primitive that asks a player for a decision must, at that moment, have changed nothing, emitted nothing and drawn no
/// randomness - and answering the question and re-running it must give exactly what it would have given with the answer in hand from the start.
/// One generic check runs against a table of scenarios (one per way a primitive can pause), so a new primitive is covered by adding a row.
/// </summary>
public static class PauseContractTests
{
    /// <summary>One way a primitive can pause: how to build the world, and what to run in it.</summary>
    private sealed record Scenario(string Primitive, string Name, Func<Setup> Make);

    private sealed record Setup(World World, string Acting, string Source, EffectData[] Effects, Func<ResolutionContext, ResolutionContext>? Tweak = null);

    /// <summary>Primitives that never ask for a decision, and so must say so. (Passive-only primitives are never run at all.)</summary>
    private static readonly string[] NeverPause = { "Draw", "ReturnTrainerToHand", "KnockoutDestination", "SearchRandom", "TakeRandomFromOpponentDiscard", "VariableDamage", "HpModifier", "StatusDamageModifier", "WeaknessMultiplier", "EnergyMultiplier", "RevealHand", "RevealDeck", "ToolSlots", "ShuffleHandIntoDeck", "ShuffleDeck", "PreviousEvolutionAttacks", "ReduceDamage", "SurviveKnockout", "KnockoutPoints", "ChangeNextEnergy", "CopySupporter", "ForceNextCoin", "EndTurn", "CoinReroll", "CoinModifier", "ExtraRandomPick", "CreateCard", "RerollNextEnergy", "EarlyEvolution", "EvolvesAs", "RepeatAttack" };

    private static EffectData Raw(string type, EffectData e) => e;

    /// <summary>p1: Active + two Bench (Water, Grass); p2: Active + two Bench. p1's Active is the acting card.</summary>
    private static (World, CardInstance me) Boards(Action<CardDatabase>? cards = null)
    {
        var w = new World(cards);
        var me = w.Put("p1", "Fire", "active");
        w.Put("p1", "Water", "bench"); w.Put("p1", "Grass", "bench");
        w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
        return (w, me);
    }

    private static Scenario S(string primitive, string name, Func<World, CardInstance, EffectData[]> effects, Action<World, CardInstance>? prepare = null,
        Func<ResolutionContext, ResolutionContext>? tweak = null) =>
        new(primitive, name, () =>
        {
            var (w, me) = Boards();
            prepare?.Invoke(w, me);
            return new Setup(w, "p1", me.InstanceId, effects(w, me), tweak);
        });

    private static readonly Scenario[] Scenarios =
    {
        // ---- one Pokemon chosen from several
        S("Damage", "chosen target", (_, _) => new[] { E("Damage", "chooseOpponent", amount: 30) }),
        S("Damage", "chosen target, with a `chance`", (_, _) => new[] { Raw("Damage", new EffectData { Type = "Damage", Target = "chooseOpponent", Amount = NumberOrKeyword.OfNumber(30), Chance = 0.5 }) }),
        S("EvolveFromDeck", "chosen target", (_, _) => new[] { E("EvolveFromDeck", "chooseOwn") }),
        S("EvolveFromHand", "chosen target", (_, _) => new[] { E("EvolveFromHand", "chooseOwn") }),
        S("Heal", "chosen target", (w, me) => new[] { E("Heal", "chooseOwn", amount: 20) }, (w, me) => me.Damage = 40),
        S("Heal", "chosen target, with a `chance`", (_, _) => new[] { Raw("Heal", new EffectData { Type = "Heal", Target = "chooseOwn", Amount = NumberOrKeyword.OfNumber(20), Chance = 0.5 }) }),
        S("ApplyStatus", "chosen target", (_, _) => new[] { E("ApplyStatus", "chooseOpponent", status: "poisoned") }),
        S("ApplyStatus", "chosen target, with a `chance`", (_, _) => new[] { Raw("ApplyStatus", new EffectData { Type = "ApplyStatus", Target = "chooseOpponent", Status = StatusCondition.Poisoned, Chance = 0.5 }) }),
        S("RemoveStatus", "chosen target", (_, _) => new[] { E("RemoveStatus", "chooseOwn") }, (w, me) => { me.StatusConditions.Add(StatusCondition.Poisoned); w.P1.Bench[0].StatusConditions.Add(StatusCondition.Burned); }),
        S("Reaction", "chosen target", (_, _) => new[] { Raw("Reaction", new EffectData { Type = "Reaction", Target = "chooseOwn", On = ReactionTrigger.Damaged, Duration = Duration.OpponentNextTurn, Then = new() { E("Damage", "self", amount: 10) } }) }),
        S("DamageModifier", "chosen target (instance-bound)", (_, _) => new[] { Raw("DamageModifier", new EffectData { Type = "DamageModifier", Binding = Binding.Instance, Target = "chooseOwn", Amount = NumberOrKeyword.OfNumber(10), Duration = Duration.ThisTurn }) }),
        S("Denial", "chosen target", (_, _) => new[] { Raw("Denial", new EffectData { Type = "Denial", Deny = "attack", Target = "chooseOpponent", Duration = Duration.OpponentNextTurn }) }),
        S("DamagePrevention", "chosen target", (_, _) => new[] { Raw("DamagePrevention", new EffectData { Type = "DamagePrevention", Target = "chooseOwn", Duration = Duration.OpponentNextTurn }) }),
        S("EffectPrevention", "chosen target", (_, _) => new[] { Raw("EffectPrevention", new EffectData { Type = "EffectPrevention", Target = "chooseOwn", Duration = Duration.OpponentNextTurn }) }),
        S("CostModifier", "chosen target", (_, _) => new[] { Raw("CostModifier", new EffectData { Type = "CostModifier", Target = "chooseOwn", Amount = NumberOrKeyword.OfNumber(-1), Duration = Duration.ThisTurn }) }),
        S("RetreatCost", "chosen target (the old name)", (_, _) => new[] { Raw("RetreatCost", new EffectData { Type = "RetreatCost", Target = "chooseOwn", Amount = NumberOrKeyword.OfNumber(-1), Duration = Duration.ThisTurn }) }),
        S("FlipCoins", "target pinned before any coin is flipped", (_, _) => new[] { Raw("FlipCoins", new EffectData
        {
            Type = "FlipCoins", Target = "chooseOwn", Coins = NumberOrKeyword.OfNumber(2), Mode = FlipMode.Any, OnHeads = new() { E("Draw", "self", amount: 1) },
        }) }),
        S("AttachEnergy", "Energy Zone onto a chosen Pokemon", (_, _) => new[] { E("AttachEnergy", "chooseOwn", energyType: "fire", source: "energyZone") }),
        S("AttachEnergy", "from the discard pile, a choice among Energy types", (_, _) => new[] { E("AttachEnergy", "activeSelf", amount: 1, source: "discardPile") },
            (w, _) => w.P1.EnergyDiscard.AddRange(new[] { "fire", "water" })),
        S("AttachEnergy", "divided among several Pokemon", (_, _) => new[] { Raw("AttachEnergy", new EffectData { Type = "AttachEnergy", Target = "benchSelf", EnergyType = Model.EnergyType.Fire, Distribution = Distribution.PlayerChoice, Pool = NumberOrKeyword.OfNumber(2) }) }),
        S("EnergyDiscard", "a choice among the Energy attached", (_, _) => new[] { E("EnergyDiscard", "activeSelf", energyType: "any", amount: 1) },
            (_, me) => me.AttachedEnergy.AddRange(new[] { "fire", "water" })),
        S("EnergyDiscard", "another Pokemon is shielded from the attack (nothing may be reported before the pause)",
            (_, _) => new[] { E("EnergyDiscard", "allOpponent", energyType: "any", amount: 1) },
            (w, _) =>
            {
                w.P2.Active!.AttachedEnergy.Add("fire");
                w.P2.Active.IncomingEffectImmunities.Add(new ModifierTag { Amount = 0, ValidAtTurnNumber = w.S.TurnNumber });
                w.P2.Bench[0].AttachedEnergy.AddRange(new[] { "fire", "water" });
            },
            ctx => ctx with { DeclaredOrigin = EffectOrigin.Attack }),
        S("MoveEnergy", "a choice of which Benched Pokemon gives the Energy", (_, _) => new[] { E("MoveEnergy", source: "benchSelf", destination: "activeSelf", energyType: "water", amount: 1) },
            (w, _) => { w.P1.Bench[0].AttachedEnergy.Add("water"); w.P1.Bench[1].AttachedEnergy.Add("water"); }),
        S("MoveEnergy", "all Energy from one chosen source Pokemon", (_, _) => new[]
            { new EffectData { Type = "MoveEnergy", Source = "benchSelf", Target = new EffectTarget { Spec = TargetSpecs.BenchChoice("self", SelectionModes.Controller, "Choose a donor") }, Destination = "activeSelf", EnergyType = EnergyChoice.Of(EnergyType.Water), Amount = NumberOrKeyword.OfKeyword("all") } },
            (w, _) => { w.P1.Bench[0].AttachedEnergy.Add("water"); w.P1.Bench[1].AttachedEnergy.Add("water"); }),
        S("EnergyDiscard", "the host was picked without a real choice (its report must wait for the pause too)", (_, _) => new[] { E("EnergyDiscard", "chooseOpponent", energyType: "any", amount: 1) },
            (w, _) => { w.P2.Bench.Clear(); w.P2.Active!.AttachedEnergy.AddRange(new[] { "fire", "water" }); }),
        S("MoveEnergy", "the destination was picked without a real choice (its report must wait for the pause too)", (_, _) => new[] { E("MoveEnergy", source: "benchSelf", destination: "chooseOpponent", energyType: "water", amount: 1) },
            (w, _) => { w.P2.Bench.Clear(); w.P1.Bench[0].AttachedEnergy.Add("water"); w.P1.Bench[1].AttachedEnergy.Add("water"); }),
        S("MoveEnergy", "a chosen destination", (_, _) => new[] { E("MoveEnergy", source: "benchSelf", destination: "chooseOwn", energyType: "water", amountKw: "all") },
            (w, _) => w.P1.Bench[0].AttachedEnergy.Add("water")),
        S("ChangeEnergyType", "chosen target", (_, _) => new[] { E("ChangeEnergyType", "chooseOpponent") }),
        S("ShuffleIntoDeck", "the opponent chooses which card of their hand", (_, _) => new[]
            { new EffectData { Type = "ShuffleIntoDeck", Target = new EffectTarget { Spec = TargetSpecs.HandChoice("opponent", SelectionModes.Opponent, 1) } } },
            (w, _) => { w.Put("p2", "Fire", "hand"); w.Put("p2", "Water", "hand"); w.Put("p2", "Grass", "hand"); }),
        S("SwapWithDeck", "which card of the hand is sent back to the deck", (_, _) => new[]
            { new EffectData { Type = "SwapWithDeck", Target = new EffectTarget { Spec = TargetSpecs.HandChoice("self", SelectionModes.Controller, 1) } } },
            (w, _) => { w.Put("p1", "Fire", "hand"); w.Put("p1", "Water", "hand"); w.Put("p1", "Grass", "hand"); }),
        S("Discard", "the opponent chooses which of their cards to discard", (_, _) => new[]
            { new EffectData { Type = "Discard", Target = new EffectTarget { Spec = TargetSpecs.HandChoice("opponent", SelectionModes.Opponent, 1) } } },
            (w, _) => { w.Put("p2", "Fire", "hand"); w.Put("p2", "Water", "hand"); w.Put("p2", "Grass", "hand"); }),
        S("Switch", "the controller chooses the replacement", (_, _) => new[] { E("Switch", "self") }),
        S("Switch", "the opponent chooses the replacement", (_, _) => new[] { E("Switch", "allOpponent", chooser: "opponent") }),
        S("Search", "a choice among more matches than may be taken", (_, _) => new[] { E("Search", count: 1, destination: "hand") },
            (w, _) => { for (int i = 0; i < 3; i++) w.Put("p1", "Fire", "deck"); }),
        S("LookAtDeck", "choosing which of the cards looked at to take", (_, _) => new[] { E("LookAtDeck", count: 3, destination: "hand") with { Take = 1, Remainder = DeckRemainder.Shuffle } },
            (w, _) => { for (int i = 0; i < 4; i++) w.Put("p1", "Fire", "deck"); }),
        S("ArrangeDeckTop", "an ordering", (_, _) => new[] { E("ArrangeDeckTop", count: 3) },
            (w, _) => { for (int i = 0; i < 4; i++) w.Put("p1", "Fire", "deck"); }),
        S("ArrangeDeckTop", "an ordering of the OPPONENT's deck (Morty)", (_, _) => new[] { Raw("ArrangeDeckTop", new EffectData { Type = "ArrangeDeckTop", Count = 3, Target = "allOpponent" }) },
            (w, _) => { for (int i = 0; i < 4; i++) w.Put("p2", "Fire", "deck"); }),
        S("KnockOut", "a chosen opposing Benched Pokemon is Knocked Out", (_, _) => new[] { Raw("KnockOut", new EffectData { Type = "KnockOut", Target = new EffectTarget { Spec = TargetSpecs.BenchChoice("opponent", SelectionModes.Controller, "Choose a Benched Pokemon") } }) }),
        S("SetRemainingHp", "a chosen opposing Benched Pokemon is left with 10 HP", (_, _) => new[] { Raw("SetRemainingHp", new EffectData { Type = "SetRemainingHp", Amount = NumberOrKeyword.OfNumber(10), Target = new EffectTarget { Spec = TargetSpecs.BenchChoice("opponent", SelectionModes.Controller, "Choose a Benched Pokemon") } }) }),
        S("ReturnPokemon", "a chosen Pokemon goes back to the hand", (_, _) => new[] { Raw("ReturnPokemon", new EffectData { Type = "ReturnPokemon", Target = new EffectTarget { Spec = TargetSpecs.BenchChoice("self", SelectionModes.Controller, "Choose a Benched Pokemon") }, Destination = "hand" }) }),
        S("ReturnPokemon", "a chosen opposing Pokemon is shuffled into the deck", (_, _) => new[] { Raw("ReturnPokemon", new EffectData { Type = "ReturnPokemon", Target = new EffectTarget { Spec = TargetSpecs.BenchChoice("opponent", SelectionModes.Controller, "Choose a Benched Pokemon") }, Destination = "deck" }) },
            (w, _) => { w.Put("p2", "Fire", "deck"); w.Put("p2", "Water", "deck"); }),
        S("Devolve", "a chosen evolved Pokemon", (_, _) => new[] { E("Devolve", "chooseOpponent") },
            (w, _) => { foreach (var mon in w.P2.AllBoardPokemon()) mon.Under.Add(new CardRef(mon.InstanceId, mon.DefinitionKey)); }),
        S("MoveDamage", "a choice among the Pokemon the damage may come from", (_, _) => new[] { Raw("MoveDamage", new EffectData { Type = "MoveDamage", Target = "chooseOwn", Destination = "self" }) },
            (w, _) => { w.P1.Bench[0].Damage = 20; w.P1.Bench[1].Damage = 30; }),
        S("PutOnBench", "a choice among the cards in a discard pile", (_, _) => new[] { Raw("PutOnBench", new EffectData { Type = "PutOnBench", Target = new EffectTarget { Spec = new QueryTarget(
                new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { Zones.Discard }), Owner = "opponent" },
                new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller }) } }) },
            (w, _) => { w.Put("p2", "Fire", "discard"); w.Put("p2", "Water", "discard"); w.P2.Bench.RemoveAt(1); }),
        new("CopyAttack", "a choice among the Defending Pokemon's attacks", () =>
        {
            var (w, me) = Boards(db => db.Add(Mon("Foe", "fire", 80, new()
            {
                new AttackDefinition { Id = "ember", Name = LocalizedText.FromPlainString("Ember"), Cost = new() { "fire" }, Damage = 30 },
                new AttackDefinition { Id = "blaze", Name = LocalizedText.FromPlainString("Blaze"), Cost = new() { "fire", "colorless" }, Damage = 60 },
            })));
            me.AttachedEnergy.AddRange(new[] { "fire", "fire" });
            var foe = w.Put("p2", "Foe", "active");
            return new Setup(w, "p1", me.InstanceId, new[] { E("CopyAttack") }, ctx =>
            {
                ctx.Outcome.PinnedDefenderId = foe.InstanceId; ctx.Outcome.PinnedDefenderOwnerId = "p2";
                return ctx with { CurrentAttackId = "genome-hacking", CurrentAttackCost = new() { "colorless", "colorless", "colorless" }, DeclaredOrigin = EffectOrigin.Attack };
            });
        }),
        S("Choose", "which of two options", (_, _) => new[] { Raw("Choose", new EffectData { Type = "Choose", Options = new()
        {
            new EffectOption { Id = "first", Label = LocalizedText.FromPlainString("First"), Effects = new() { new EffectData { Type = "Draw" } } },
            new EffectOption { Id = "second", Label = LocalizedText.FromPlainString("Second"), Effects = new() { new EffectData { Type = "Draw" } } },
        } }) }),
        new("AttachTool", "chosen host", () =>
        {
            var (w, me) = Boards(db => db.Add(new CardDefinition { Id = "Cape", Name = "Cape", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Tool, Effects = new() } }));
            var tool = w.Put("p1", "Cape", "hand");
            return new Setup(w, "p1", tool.InstanceId, new[] { E("AttachTool") });
        }),
    };

    // ------------------------------------------------------------------ helpers

    /// <summary>Everything about the game that an effect can change, as one string. (Not the choice counter: raising a choice is allowed to advance it.)</summary>
    private static string Fingerprint(World w)
    {
        var s = w.S;
        string Mon(CardInstance? c) => c == null ? "-" : string.Join("|",
            c.InstanceId, c.DefinitionKey, c.Damage, string.Join(",", c.AttachedEnergy), string.Join(",", c.AttachedTools.Select(t => t.DefinitionKey)),
            string.Join(",", c.StatusConditions.Select(x => x.Camel())), c.TurnPlayed, c.MovedToActiveOnTurn,
            c.OutgoingDamageModifiers.Count, c.IncomingDamageModifiers.Count, c.IncomingDamageImmunities.Count, c.IncomingEffectImmunities.Count,
            c.Denials.Count, c.RetreatCostModifiers.Count, c.Reactions.Count);
        string Ids(IEnumerable<CardInstance> cs) => string.Join(",", cs.Select(c => c.InstanceId));
        var parts = new List<string> { s.Status.Wire(), s.ActivePlayerId ?? "-", s.TurnNumber.ToString(), s.StadiumInPlay?.InstanceId ?? "-", s.WinnerId ?? "-" };
        foreach (var p in s.Players.Values.OrderBy(p => p.PlayerId, StringComparer.Ordinal))
        {
            parts.Add($"{p.PlayerId} pts={p.Points} deck=[{Ids(p.Deck)}] hand=[{Ids(p.Hand)}] discard=[{Ids(p.Discard)}] edisc=[{string.Join(",", p.EnergyDiscard)}]");
            parts.Add($"{p.PlayerId} active={Mon(p.Active)} bench=[{string.Join(";", p.Bench.Select(Mon))}] denials={p.Denials.Count} tagsOut={p.TeamOutgoingDamageModifiers.Count}");
        }
        return string.Join("\n", parts);
    }

    private static List<string> EventLines(World w) =>
        w.Events.GetLog().Select(e => e.Type + ":" + JsonSerializer.Serialize(e.Payload)).ToList();

    private static (int, int, int, int) RngCalls(World w) => (w.Rng.ChanceCalls, w.Rng.PickCalls, w.Rng.ShuffleCalls, w.Rng.IntRangeCalls);

    /// <summary>A legal answer to any pending choice: the first thing it offers (an ordering is reversed, so it is a real change).</summary>
    private static ChoiceResponse Respond(PendingChoice p)
    {
        switch (p.Kind)
        {
            case "select":
            {
                int want = Math.Max(p.MinCount, Math.Min(1, p.MaxCount)), left = want;
                var picks = new List<Candidate>();
                foreach (var c in p.Candidates)
                {
                    if (left == 0) break;
                    int n = Math.Min(c.Count, left);
                    picks.Add(new Candidate(c.Id, n)); left -= n;
                }
                return ChoiceResponse.ForSelected(p.ContextId, picks);
            }
            case "distribute":
                return ChoiceResponse.ForAllocations(p.ContextId, new[] { new Candidate(p.Candidates[0].Id, ((DistributeCardinality)p.Cardinality!).Total) });
            case "order": return ChoiceResponse.ForInstances(p.ContextId, p.Options.Reverse().ToList());
            case "energyType": return ChoiceResponse.ForEnergyType(p.ContextId, p.Options[0]);
            default: return ChoiceResponse.ForInstances(p.ContextId, p.Options.Take(Math.Max(p.MinCount, Math.Min(1, p.MaxCount))).ToList());
        }
    }

    private static ResolutionContext CtxOf(Setup s, ChoiceData? choice = null)
    {
        var ctx = s.World.Ctx(s.Acting, s.Source, choice);
        return s.Tweak != null ? s.Tweak(ctx) : ctx;
    }

    // ------------------------------------------------------------------ tests

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var scenario in Scenarios)
        {
            var sc = scenario;
            yield return ($"Pause contract: {sc.Primitive} ({sc.Name}) pauses without touching anything", () =>
            {
                var s = sc.Make();
                var w = s.World;
                var (fp, events, rng) = (Fingerprint(w), EventLines(w), RngCalls(w));

                var (last, remaining) = EffectRunner.RunEffectsResumable(CtxOf(s), s.Effects);

                Check.True(last.IsPaused, "the scenario must make the primitive ask for a decision");
                Check.True(remaining is { Count: > 0 } && ReferenceEquals(remaining[0], s.Effects[0]), "the effect that paused is the first thing left to run");
                Check.Eq(fp, Fingerprint(w), "a pause must not change the game");
                Check.Seq(events, EventLines(w), "a pause must not emit events");
                Check.Eq(rng, RngCalls(w), "a pause must not draw randomness");
            });

            yield return ($"Pause contract: {sc.Primitive} ({sc.Name}) pausing and then answering equals having the answer from the start", () =>
            {
                // A: run to the pause, answer, re-run what is left - what the engine's continuation frames do.
                var a = sc.Make();
                var (paused, remaining) = EffectRunner.RunEffectsResumable(CtxOf(a), a.Effects);
                Check.True(paused.IsPaused);
                var pending = paused.PendingChoice!;
                var response = ChoiceResolver.Validate(pending, Respond(pending));
                var resumeCtx = CtxOf(a) with { Choice = ChoiceResolver.ToChoiceData(response), ChoiceConsumed = new ChoiceConsumption() };
                var (done, rest) = EffectRunner.RunEffectsResumable(resumeCtx, remaining!);
                Check.False(done.IsPaused, "the answered effect must finish");
                Check.True(rest == null, "and nothing is left over");

                // B: the same game, the same answer supplied before anything runs.
                var b = sc.Make();
                var (direct, none) = EffectRunner.RunEffectsResumable(CtxOf(b, ChoiceResolver.ToChoiceData(response)), b.Effects);
                Check.False(direct.IsPaused);
                Check.True(none == null);

                Check.Eq(Fingerprint(b.World), Fingerprint(a.World), "same resulting game");
                Check.Seq(EventLines(b.World), EventLines(a.World), "same events, in the same order");
                Check.Eq(RngCalls(b.World), RngCalls(a.World), "same randomness drawn");
            });
        }

        // ---------------------------------------------------------------- the declaration itself
        yield return ("Pause contract: every registered primitive is either covered by a scenario or declared never to pause", () =>
        {
            var covered = Scenarios.Select(sc => sc.Primitive).ToHashSet();
            var registry = new Registries().Effects;
            foreach (var type in registry.Types)
            {
                var primitive = registry.Get(type);
                if (covered.Contains(type)) Check.True(primitive.MayPause, $"{type} has a pause scenario, so it must declare MayPause");
                else
                {
                    Check.True(NeverPause.Contains(type), $"{type} has no pause scenario: add one to PauseContractTests, or list it in NeverPause if it can never ask for a decision");
                    Check.False(primitive.MayPause, $"{type} is listed as never pausing");
                }
            }
            foreach (var type in covered.Concat(NeverPause)) Check.True(registry.TryGet(type, out _), $"{type} is not a registered primitive");
        });

        yield return ("Pause contract: a primitive that pauses without declaring MayPause is caught by the runner", () =>
        {
            var w = new World(db => db.Registries.Effects.Register(new EffectPrimitive
            {
                Type = "TestUndeclaredPauser",
                Execute = (ctx, _) => EffectResult.Pause(new PendingChoice { PlayerId = ctx.ActingPlayerId, Kind = "instance", Options = new[] { "x" } }),
            }));
            var me = w.Put("p1", "Fire", "active");
            var ex = Check.Throws<InvalidOperationException>(() => w.Run(w.Ctx("p1", me.InstanceId), E("TestUndeclaredPauser")));
            Check.True(ex.Message.Contains("MayPause"), ex.Message);
        });

        // ---------------------------------------------------------------- one answer answers one decision
        yield return ("Pause contract: the answer to one effect's choice is not taken by a later Search", () =>
        {
            var (w, me) = Boards();
            me.Damage = 50;
            for (int i = 0; i < 3; i++) w.Put("p1", "Fire", "deck");
            int deckBefore = w.P1.Deck.Count;
            var effects = new[] { E("Heal", "chooseOwn", amount: 20), E("Search", count: 1, destination: "hand") };

            var ctx = w.Ctx("p1", me.InstanceId);
            var (first, rest) = w.Run(ctx, effects);
            Check.True(first.IsPaused && first.PendingChoice!.Kind == "select");
            var answered = ChoiceResolver.Validate(first.PendingChoice!, ChoiceResponse.ForInstance(first.PendingChoice!.ContextId, me.InstanceId));
            var (second, remaining) = EffectRunner.RunEffectsResumable(
                ctx with { Choice = ChoiceResolver.ToChoiceData(answered), ChoiceConsumed = new ChoiceConsumption() }, rest!);

            Check.Eq(30, me.Damage, "the Heal took its answer");
            Check.True(second.IsPaused, "the Search must ask its own question, not read the Pokemon pick as its answer");
            Check.Eq("instance", second.PendingChoice!.Kind);
            Check.Eq(0, w.P1.Hand.Count, "nothing was taken from the deck on the strength of the wrong answer");
            Check.Eq(deckBefore, w.P1.Deck.Count);
        });

        yield return ("Pause contract: one Search's answer is not reused by a second Search", () =>
        {
            var (w, me) = Boards();
            for (int i = 0; i < 4; i++) w.Put("p1", "Fire", "deck");
            var effects = new[] { E("Search", count: 1, destination: "hand"), E("Search", count: 1, destination: "hand") };

            var ctx = w.Ctx("p1", me.InstanceId);
            var (first, rest) = w.Run(ctx, effects);
            Check.True(first.IsPaused);
            var pick = first.PendingChoice!.Options[1];
            var answered = ChoiceResolver.Validate(first.PendingChoice, ChoiceResponse.ForInstance(first.PendingChoice!.ContextId, pick));
            var (second, _) = EffectRunner.RunEffectsResumable(
                ctx with { Choice = ChoiceResolver.ToChoiceData(answered), ChoiceConsumed = new ChoiceConsumption() }, rest!);

            Check.Eq(1, w.P1.Hand.Count);
            Check.Eq(pick, w.P1.Hand[0].InstanceId);
            Check.True(second.IsPaused, "the second Search asks its own question");
        });

        // ---------------------------------------------------------------- one decision, and no random pick before it
        yield return ("Pause contract: a random pick followed by a choice in one primitive is refused, not silently re-drawn", () =>
        {
            TargetSpec RandomOpponentPokemon() => new QueryTarget(
                new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Active, Zones.Bench }), Owner = "opponent" },
                new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Random });

            // EnergyDiscard: a random host, then Energy that needs choosing
            var (w, me) = Boards();
            foreach (var p in w.P2.AllBoardPokemon()) p.AttachedEnergy.AddRange(new[] { "fire", "water" });
            var ex = Check.Throws<NotSupportedException>(() => w.Run(w.Ctx("p1", me.InstanceId),
                new EffectData { Type = "EnergyDiscard", Target = new EffectTarget { Spec = RandomOpponentPokemon() }, EnergyType = EnergyKeyword.Any, Amount = NumberOrKeyword.OfNumber(1) }));
            Check.True(ex.Message.Contains("at random"), ex.Message);

            // MoveEnergy: a random destination, then which Energy moves
            var (w2, me2) = Boards();
            w2.P1.Bench[0].AttachedEnergy.Add("water"); w2.P1.Bench[1].AttachedEnergy.Add("water");
            var dest = new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Active }), Owner = "any" };
            Check.Throws<NotSupportedException>(() => w2.Run(w2.Ctx("p1", me2.InstanceId), new EffectData
            {
                Type = "MoveEnergy", Source = "benchSelf", EnergyType = Model.EnergyType.Water, Amount = NumberOrKeyword.OfNumber(1),
                Destination = new EffectTarget { Spec = new QueryTarget(dest, new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Random }) },
            }));

            // AttachEnergy from the discard pile: a random recipient, then which Energy
            var (w3, me3) = Boards();
            w3.P1.EnergyDiscard.AddRange(new[] { "fire", "water" });
            var own = new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Active, Zones.Bench }), Owner = "self" };
            Check.Throws<NotSupportedException>(() => w3.Run(w3.Ctx("p1", me3.InstanceId), new EffectData
            {
                Type = "AttachEnergy", Source = "discardPile", Amount = NumberOrKeyword.OfNumber(1),
                Target = new EffectTarget { Spec = new QueryTarget(own, new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Random }) },
            }));
        });

        yield return ("Pause contract: a random pick that is NOT followed by a choice still works (random Energy discard on a fixed host)", () =>
        {
            var (w, me) = Boards();
            me.AttachedEnergy.AddRange(new[] { "fire", "water" });
            var (last, rest) = w.Run(w.Ctx("p1", me.InstanceId), E("EnergyDiscard", "activeSelf", energyType: "random", amount: 1));
            Check.False(last.IsPaused);
            Check.True(rest == null);
            Check.Eq(1, me.AttachedEnergy.Count);
        });

        yield return ("Pause contract: Draw and SearchRandom never pause, even with nothing to draw or find", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active");
            var (last, rest) = w.Run(w.Ctx("p1", me.InstanceId), E("Draw", "self", amount: 2), E("SearchRandom", count: 1, destination: "hand"));
            Check.False(last.IsPaused);
            Check.True(rest == null);
        });
    }
}
