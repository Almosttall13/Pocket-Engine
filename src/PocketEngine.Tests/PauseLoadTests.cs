using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Unsupported pauses are refused when the card is LOADED. The engine cannot pause inside a FlipCoins branch or a Reaction's `then` list, and a primitive may ask
/// only one decision; a card that does either used to load happily and throw NotSupportedException when someone played it. Each rule is pinned here: what is
/// refused (with the card key, the path and the way out), what is deliberately still allowed, and that the runtime guards remain as the backstop.
/// </summary>
public static class PauseLoadTests
{
    private static InvalidDataException Refused(params EffectData[] effects) =>
        Check.Throws<InvalidDataException>(() => new CardDatabase().Add(TrainerCard("Probe", effects)));

    private static void Loads(params EffectData[] effects) => new CardDatabase().Add(TrainerCard("Probe", effects)); // throws if refused

    /// <summary>A shallow copy with one change (EffectData is a class, not a record).</summary>
    private static EffectData With(EffectData e, Func<EffectData, EffectData> change) => change(e);

    private static EffectData Flip(List<EffectData>? heads = null, List<EffectData>? tails = null, List<EffectData>? perHeads = null, string? target = null, string? id = null) =>
        new() { Id = id, Type = "FlipCoins", Coins = NumberOrKeyword.OfNumber(2), OnHeads = heads, OnTails = tails, PerHeads = perHeads, Target = target == null ? null : EffectTarget.OfKeyword(target) };

    private static EffectData Reaction(params EffectData[] then) => new()
    {
        Type = "Reaction", On = ReactionTrigger.Damaged, Duration = Duration.Permanent, Then = then.ToList(),
    };

    private static readonly EffectData ChoosyHeal = E("Heal", "chooseOwn", amount: 30);
    private static readonly EffectData FixedDamage = E("Damage", "activeOpponent", amount: 10);

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- FlipCoins branches
        foreach (var (branch, make) in new (string, Func<EffectData, EffectData>)[]
        {
            ("onHeads", e => Flip(heads: new() { e })), ("onTails", e => Flip(tails: new() { e })), ("perHeads", e => Flip(perHeads: new() { e })),
        })
            yield return ($"Load: a player's choice inside a FlipCoins {branch} branch is refused, naming the card, the effect and the way out", () =>
            {
                var ex = Refused(make(ChoosyHeal));
                Check.True(ex.Message.Contains("Probe") && ex.Message.Contains("Heal") && ex.Message.Contains("FlipCoins branch"), ex.Message);
                Check.True(ex.Message.Contains("id/ref"), "it says what to do instead: " + ex.Message);
            });

        yield return ("Load: ... also when the choice is nested deeper (a coin flip inside a coin flip)", () =>
            Check.True(Refused(Flip(heads: new() { Flip(heads: new() { ChoosyHeal }) })).Message.Contains("FlipCoins branch")));

        yield return ("Load: ... and for the primitives that always ask: Search, Switch, ArrangeDeckTop, a player-divided AttachEnergy", () =>
        {
            foreach (var asking in new[]
            {
                E("Search", count: 1, destination: "hand"), E("Switch", "self"), E("ArrangeDeckTop"),
                new EffectData { Type = "AttachEnergy", Target = EffectTarget.OfKeyword("benchSelf"), Distribution = Distribution.PlayerChoice, Pool = NumberOrKeyword.OfNumber(2), EnergyType = Model.EnergyType.Fire, Source = "energyZone" },
            })
                Check.True(Refused(Flip(heads: new() { asking })).Message.Contains(asking.Type), asking.Type + " should be refused in a branch");
        });

        yield return ("Load: ... and a FlipCoins that pins a CHOSEN target inside another's branch (its own pinned choice would pause)", () =>
            Check.True(Refused(Flip(heads: new() { Flip(heads: new() { FixedDamage }, target: "chooseOwn") })).Message.Contains("FlipCoins")));

        yield return ("Load: what a branch may still contain: fixed targets, random picks, references to earlier choices, no target at all", () =>
        {
            var randomOne = new EffectData
            {
                Type = "Damage", Amount = NumberOrKeyword.OfNumber(20),
                Target = new EffectTarget { Spec = new QueryTarget(
                    new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Bench }), Owner = "opponent" },
                    new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Random }) },
            };
            Loads(Flip(heads: new() { FixedDamage, randomOne, E("Draw", "self", amount: 1), E("Heal", "benchSelf", amount: 10) }, tails: new() { E("ApplyStatus", "activeOpponent", status: "poisoned") }));
            // The documented way to do it: choose first (a top-level effect may pause), then refer back to the choice from inside the branch.
            Loads(E("Heal", "chooseOwn", amount: 0, id: "pick"), Flip(heads: new() { E("Heal", "ref:pick", amount: 30) }));
            Loads(Flip(heads: new() { E("Heal", "ref:flip", amount: 30) }, target: "chooseOwn", id: "flip"));
        });

        yield return ("Load: a top-level choice is of course still fine, and so is a top-level FlipCoins that pins a chosen target", () =>
        {
            Loads(ChoosyHeal, E("Search", count: 1, destination: "hand"), E("Switch", "self"));
            Loads(Flip(heads: new() { FixedDamage }, target: "chooseOwn"));
        });

        // ---------------------------------------------------------------- Reaction `then`
        yield return ("Load: a Reaction whose `then` asks a player to choose is refused", () =>
        {
            var ex = Refused(Reaction(ChoosyHeal));
            Check.True(ex.Message.Contains("Reaction") && ex.Message.Contains("then") && ex.Message.Contains("Heal"), ex.Message);
            Check.True(Refused(Reaction(E("Search", count: 1, destination: "hand"))).Message.Contains("Search"));
        });

        yield return ("Load: a Reaction whose `then` uses fixed or random targets loads", () =>
            Loads(Reaction(E("Damage", "activeOpponent", amount: 20), E("Heal", "self", amount: 10))));

        yield return ("Load: a choice inside a FlipCoins inside a Reaction's `then` is refused, for the outermost reason", () =>
        {
            var message = Refused(Reaction(Flip(heads: new() { ChoosyHeal }))).Message;
            Check.True(message.Contains("Reaction's `then`") && message.Contains("Heal"), message);
        });

        // ---------------------------------------------------------------- two dependent decisions
        yield return ("Load: EnergyDiscard that chooses a Pokemon and then may need to choose Energy is refused (any type, several Pokemon, or a player-chosen amount)", () =>
        {
            foreach (var bad in new[]
            {
                E("EnergyDiscard", "chooseOwn", energyType: "any", amount: 1),
                E("EnergyDiscard", "chooseOpponent", energyType: "any", amount: 1),
                E("EnergyDiscard", "chooseOwn", energyType: "fire", amountKw: "playerChoice"),
            })
            {
                var ex = Refused(bad);
                Check.True(ex.Message.Contains("EnergyDiscard") && ex.Message.Contains("id/ref"), ex.Message);
            }
        });

        yield return ("Load: EnergyDiscard that is fine: a Pokemon chosen and ONE named Energy type, all Energy, random Energy, a fixed host, or the two linked by id/ref", () =>
        {
            Loads(E("EnergyDiscard", "chooseOwn", energyType: "fire", amount: 1));          // one Pokemon, one type: nothing left to decide
            Loads(E("EnergyDiscard", "chooseOwn", energyType: "all"));
            Loads(E("EnergyDiscard", "chooseOwn", energyType: "random", amount: 1));
            Loads(E("EnergyDiscard", "activeOpponent", energyType: "any", amount: 1));      // the host is fixed, so only the Energy is a decision
            Loads(E("Heal", "chooseOwn", amount: 0, id: "pick"), E("EnergyDiscard", "ref:pick", energyType: "any", amount: 1)); // the documented split
        });

        yield return ("Load: AttachEnergy from the discard pile that chooses a Pokemon and may need to choose among Energy types is refused; naming the type is fine", () =>
        {
            var pile = new EffectData { Type = "AttachEnergy", Target = EffectTarget.OfKeyword("chooseOwn"), Source = "discardPile", EnergyType = EnergyKeyword.Any, Amount = NumberOrKeyword.OfNumber(1) };
            var ex = Refused(pile);
            Check.True(ex.Message.Contains("Energy Discard Pile") && ex.Message.Contains("name the Energy type"), ex.Message);
            Loads(With(pile, e => e with { EnergyType = Model.EnergyType.Fire }));
            Loads(With(pile, e => e with { Target = EffectTarget.OfKeyword("activeSelf") }));
        });

        yield return ("Load: MoveEnergy that chooses its destination and may need to choose which Energy moves is refused; a keyword destination or amount \"all\" is fine", () =>
        {
            var move = new EffectData
            {
                Type = "MoveEnergy", Source = "benchSelf", EnergyType = Model.EnergyType.Fire, Amount = NumberOrKeyword.OfNumber(1),
                Destination = new EffectTarget { Spec = TargetSpecs.BenchChoice("self", SelectionModes.Controller) },
            };
            var ex = Refused(move);
            Check.True(ex.Message.Contains("MoveEnergy") && ex.Message.Contains("destination"), ex.Message);
            Loads(With(move, e => e with { Amount = NumberOrKeyword.OfKeyword("all") }));
            Loads(With(move, e => e with { Destination = EffectTarget.OfKeyword("activeSelf") }));
        });

        // ---------------------------------------------------------------- reported with everything else, in the same load
        yield return ("Load: every unsupported pause in a card is reported at once, with the others problems of that card", () =>
        {
            var ex = Refused(Flip(heads: new() { ChoosyHeal }), E("EnergyDiscard", "chooseOwn", energyType: "any", amount: 1), E("NoSuchEffect"));
            Check.True(ex.Message.Contains("FlipCoins branch") && ex.Message.Contains("EnergyDiscard") && ex.Message.Contains("NoSuchEffect"), ex.Message);
        });

        yield return ("Load: the same rules apply to attacks and abilities, not only Trainers", () =>
        {
            Check.Throws<InvalidDataException>(() => new CardDatabase().Add(Mon("Atk", "fire", 60, new() { new AttackDefinition { Id = "a", Cost = new(), Damage = 10, Effects = new() { Flip(heads: new() { ChoosyHeal }) } } })));
            var withAbility = Mon("Abi", "fire", 60);
            withAbility.Pokemon!.Abilities.Add(new AbilityDefinition { Id = "ab", Effects = new() { Flip(tails: new() { ChoosyHeal }) } });
            Check.Throws<InvalidDataException>(() => new CardDatabase().Add(withAbility));
        });

        // ---------------------------------------------------------------- the analysis itself
        yield return ("Analysis: only primitives that can pause may declare that they ask", () =>
        {
            var registry = new Registries().Effects;
            foreach (var type in registry.Types)
            {
                var primitive = registry.Get(type);
                if (primitive.AsksPlayer != null) Check.True(primitive.MayPause, $"{type} says it can ask a player but is not registered with MayPause");
            }
        });

        yield return ("Analysis: it is not vacuous - it finds the effects that ask among the real cards, and none of them in a branch", () =>
        {
            var db = TestData.All;
            int asking = 0;
            foreach (var card in db.All())
            {
                foreach (var e in card.Trainer?.Effects ?? new()) if (PauseAnalysis.Asks(db.Registries, e)) asking++;
                foreach (var a in card.Pokemon?.Attacks ?? new()) foreach (var e in a.Effects) if (PauseAnalysis.Asks(db.Registries, e)) asking++;
                foreach (var a in card.Pokemon?.Abilities ?? new()) foreach (var e in a.Effects) if (PauseAnalysis.Asks(db.Registries, e)) asking++;
            }
            Check.True(asking >= 20, $"only {asking} real effects were found to ask a player something");
        });

        yield return ("Runtime backstop: an effect list that bypasses the loader still fails loudly when a nested effect pauses", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active"); w.Put("p1", "Water", "bench"); w.Put("p1", "Grass", "bench"); w.Put("p2", "Fire", "active");
            var nested = Flip(heads: new() { ChoosyHeal });
            w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(true);
            Check.Throws<NotSupportedException>(() => w.Run(w.Ctx("p1", me.InstanceId), nested));
        });
    }
}
