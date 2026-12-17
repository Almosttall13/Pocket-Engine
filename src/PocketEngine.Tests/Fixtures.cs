using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>Deterministic IRandomProvider that counts calls: Chance() pops a script (default heads), Pick() takes the first item, IntRange() returns 0.</summary>
public sealed class ScriptedRng : IRandomProvider
{
    public Queue<bool> Coins { get; } = new();
    /// <summary>Scripted answers for IntRange (taken modulo the range); empty means 0, as before. Not part of Snapshot.</summary>
    public Queue<int> Ints { get; } = new();
    public int PickCalls, ChanceCalls, ShuffleCalls, IntRangeCalls;
    public double Next() => 0.0;
    public int IntRange(int maxExclusive) { IntRangeCalls++; return Ints.Count > 0 && maxExclusive > 0 ? Ints.Dequeue() % maxExclusive : 0; }
    public bool Chance(double probability) { ChanceCalls++; return Coins.Count > 0 ? Coins.Dequeue() : true; }
    public List<T> Shuffle<T>(IReadOnlyList<T> source) { ShuffleCalls++; return source.ToList(); }
    /// <summary>Scripted answers for Pick (an index, taken modulo the list's length); empty means the first item, as before. Not part of Snapshot.</summary>
    public Queue<int> Picks { get; } = new();
    public T Pick<T>(IReadOnlyList<T> source) { PickCalls++; return source[Picks.Count > 0 ? Picks.Dequeue() % source.Count : 0]; }

    public string Algorithm => "scripted";
    public int AlgorithmVersion => 1;

    /// <summary>The unspent coin script and the call counters, so a restored double carries on exactly where it stopped.</summary>
    public string Snapshot() => string.Join(",", Coins.Select(c => c ? "1" : "0")) + "|" + string.Join(",", PickCalls, ChanceCalls, ShuffleCalls, IntRangeCalls);

    public IRandomProvider Fork()
    {
        var c = new ScriptedRng { PickCalls = PickCalls, ChanceCalls = ChanceCalls, ShuffleCalls = ShuffleCalls, IntRangeCalls = IntRangeCalls };
        foreach (var coin in Coins) c.Coins.Enqueue(coin);
        foreach (var n in Ints) c.Ints.Enqueue(n);
        foreach (var n in Picks) c.Picks.Enqueue(n);
        return c;
    }

    public void Restore(string snapshot)
    {
        var halves = snapshot.Split('|');
        if (halves.Length != 2) throw new FormatException($"Not a ScriptedRng snapshot: '{snapshot}'");
        Coins.Clear();
        foreach (var c in halves[0].Split(',', StringSplitOptions.RemoveEmptyEntries)) Coins.Enqueue(c == "1");
        var n = halves[1].Split(',').Select(int.Parse).ToArray();
        (PickCalls, ChanceCalls, ShuffleCalls, IntRangeCalls) = (n[0], n[1], n[2], n[3]);
    }
}

/// <summary>Assertion helpers for the targeting tests (thin wrappers so failures print the values compared).</summary>
public static class Check
{
    public static void True(bool cond, string? msg = null) { Assert.Count++; if (!cond) throw new Exception("Expected true. " + msg); }
    public static void False(bool cond, string? msg = null) { Assert.Count++; if (cond) throw new Exception("Expected false. " + msg); }
    public static void Eq<T>(T expected, T actual, string? msg = null)
    {
        Assert.Count++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception(expected is string es && actual is string ac ? $"{msg} {Diff.Strings(es, ac)}".Trim() : $"Expected <{expected}> but was <{actual}>. {msg}");
    }
    public static void Seq<T>(IEnumerable<T> expected, IEnumerable<T> actual, string? msg = null)
    {
        Assert.Count++;
        var e = expected.ToList(); var a = actual.ToList();
        if (!e.SequenceEqual(a))
        {
            int i = 0; while (i < e.Count && i < a.Count && EqualityComparer<T>.Default.Equals(e[i], a[i])) i++;
            throw new Exception($"Expected [{string.Join(", ", e)}] but was [{string.Join(", ", a)}]. First difference at index {i} (expected {(i < e.Count ? e[i] : "<end>")}, actual {(i < a.Count ? a[i] : "<end>")}). {msg}");
        }
    }
    public static T Throws<T>(Action a) where T : Exception
    {
        Assert.Count++;
        try { a(); } catch (T ex) { return ex; }
        throw new Exception($"Expected {typeof(T).Name} but nothing was thrown");
    }
}

public static class DbExtensions
{
    /// <summary>Adds one synthetic card under set "t" (key "t:&lt;Id&gt;"), the same way the existing InjectSyntheticTrainer does.</summary>
    public static CardDatabase Add(this CardDatabase db, CardDefinition card) =>
        db.LoadSet(new CardSetFile { SetId = "t", SetVersion = 1, Cards = new List<CardDefinition> { card } });
}

/// <summary>
/// A running game with hand-arranged boards. Synthetic cards (set "t"): Fire/Water/Grass (100 HP basics), Big (200 HP),
/// Frail (10 HP). Tests add their own attackers/trainers. Uses the REAL ruleset file and the real RulesEngine.
/// </summary>
public sealed class World
{
    public RulesEngine Engine { get; }
    public EventBus Events { get; }
    public CardDatabase Db { get; }
    public ScriptedRng Rng { get; }
    public GameState S => Engine.State;
    public PlayerState P1 => S.Player("p1");
    public PlayerState P2 => S.Player("p2");

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "data"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate repo root (a 'data' folder).");
    }

    public static Ruleset LoadRuleset() => Ruleset.LoadFromFile(Path.Combine(RepoRoot(), "data", "rulesets", "pocket-v1.json"));

    /// <summary>
    /// The ruleset the randomized sweeps (invariants, non-interference, the determinizer) play under: pocket-v1, or pocket-v1 with the Energy Preview on when
    /// POCKET_SWEEP_ENERGY_PREVIEW=1, so the gate can run the same sweeps under both rules without a second copy of them.
    /// </summary>
    public static Ruleset LoadSweepRuleset()
    {
        var ruleset = LoadRuleset();
        if (Environment.GetEnvironmentVariable("POCKET_SWEEP_ENERGY_PREVIEW") == "1") ruleset.Turn.EnergyPreview = true;
        return ruleset;
    }

    public static string K(string name) => "t:" + name;
    public static EffectTarget RefTarget(string id, string of = "target") => new() { RefId = id, RefOf = of };

    public static CardDefinition Mon(string name, string type, int hp, List<AttackDefinition>? attacks = null) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = attacks ?? new() },
    };

    public static CardDefinition TrainerCard(string name, params EffectData[] effects) => new()
    {
        Id = name, Name = name, CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Item, Effects = effects.ToList() },
    };

    public World(Action<CardDatabase>? extraCards = null, IRandomProvider? rng = null, Action<Ruleset>? rules = null)
    {
        CardInstance.ResetInstanceCounterForTests();
        Rng = (rng as ScriptedRng) ?? new ScriptedRng();
        Db = new CardDatabase().Add(Mon("Fire", "fire", 100)).Add(Mon("Water", "water", 100)).Add(Mon("Grass", "grass", 100))
                               .Add(Mon("Big", "fire", 200)).Add(Mon("Frail", "water", 10));
        extraCards?.Invoke(Db);
        Events = new EventBus();
        var ruleset = LoadRuleset(); rules?.Invoke(ruleset);
        Engine = new RulesEngine(ruleset, Db, Events, rng ?? Rng) { VerifyInvariants = true, AllowScenarios = true };
        var deck = new List<DeckListEntry> { new(K("Fire"), 20) };
        Engine.StartGameState("g", new()
        {
            new PlayerSetup("p1", new() { "fire", "water" }, deck),
            new PlayerSetup("p2", new() { "fire", "water" }, deck),
        }, 1, DeckRules.Scenario);
        foreach (var p in S.Players.Values) { p.Hand.Clear(); p.Active = null; p.Bench.Clear(); p.SetupReady = true; p.TurnsTaken = 2; }
        S.Status = GameStatus.InProgress; S.Phase = TurnPhase.Action; S.TurnNumber = 3; foreach (var ps_ in S.Players.Values) ps_.TurnsTaken = 2; S.ActivePlayerId = "p1";
        Engine.RebaselineInvariants(); // the emptied boards are the starting point: no cards, and the registers to match
    }

    public CardInstance Put(string player, string cardName, string zone, params string[] energy)
    {
        var p = S.Player(player);
        var c = new CardInstance(K(cardName), player);
        c.AttachedEnergy.AddRange(energy);
        switch (zone)
        {
            case "active": p.Active = c; break;
            case "bench": p.Bench.Add(c); break;
            case "hand": p.Hand.Add(c); break;
            case "deck": p.Deck.Add(c); break;
            case "discard": p.Discard.Add(c); break;
            default: throw new ArgumentException(zone);
        }
        Engine.RebaselineInvariants(); // the card was conjured, not dealt: card-count history restarts here
        return c;
    }

    public ResolutionContext Ctx(string acting, string source, ChoiceData? choice = null) => new()
    {
        State = S, CardDB = Db, Events = Events, Rng = Rng, Engine = Engine,
        ActingPlayerId = acting, SourceInstanceId = source, Choice = choice ?? ChoiceData.Empty,
    };

    public SelectionEnv Env(string acting, string? source = null, IReadOnlyDictionary<string, ResolvedResult>? results = null) => new()
    {
        State = S, CardDB = Db, ActingPlayerId = acting, SourceInstanceId = source, Rng = Rng,
        Results = results ?? new Dictionary<string, ResolvedResult>(),
        CountResolver = _ => 0,
    };

    public IEnumerable<GameEvent> Log(string type) => Events.GetLog().Where(e => e.Type == type);

    /// <summary>Runs effects like the engine does and returns whether they paused.</summary>
    public (EffectResult Last, IReadOnlyList<EffectData>? Remaining) Run(ResolutionContext ctx, params EffectData[] effects) =>
        EffectRunner.RunEffectsResumable(ctx, effects);

    /// <summary>What the engine's EffectsFrame does after an answer: validate against the pending choice, then re-run with it as ChoiceData.</summary>
    public (EffectResult Last, IReadOnlyList<EffectData>? Remaining) Answer(ResolutionContext ctx, PendingChoice pending, ChoiceResponse response, IReadOnlyList<EffectData> effects)
    {
        var validated = ChoiceResolver.Validate(pending, response);
        return EffectRunner.RunEffectsResumable(ctx with { Choice = ChoiceResolver.ToChoiceData(validated) }, effects);
    }

    public static EffectData E(string type, string? target = null, int? amount = null, string? energyType = null, string? id = null, string? amountKw = null,
        string? chooser = null, string? status = null, List<EffectData>? onHeads = null, int? coins = null, string? source = null, string? destination = null,
        int? count = null, Dictionary<string, string>? filter = null) => new()
    {
        Type = type, Id = id,
        Target = target == null ? null : target.StartsWith("ref:") ? new EffectTarget { RefId = target[4..], RefOf = "target" } : EffectTarget.OfKeyword(target),
        Amount = amountKw != null ? NumberOrKeyword.OfKeyword(amountKw) : amount != null ? NumberOrKeyword.OfNumber(amount.Value) : null,
        EnergyType = energyType == null ? null : EnergyChoice.TryParse(energyType, out var ec) ? ec : throw new ArgumentException(energyType),
        Chooser = chooser == null ? null : Enum.Parse<Chooser>(chooser, true),
        Status = status == null ? null : Enum.Parse<StatusCondition>(status, true), OnHeads = onHeads,
        Coins = coins != null ? NumberOrKeyword.OfNumber(coins.Value) : null, Source = source, Destination = destination, Count = count, Filter = filter,
    };
}


/// <summary>
/// Test fixtures arrange scenario tables by hand between actions. The ENGINE never adopts such edits by itself (a refused or ordinary action must not rewrite the
/// card register, and Save must not either); a fixture says so explicitly, here, once per action: for a scenario game the table is declared the register
/// (<see cref="RulesEngine.RebaselineInvariants"/>), then the action is performed. For a real (Standard) game this is exactly PerformAction.
/// </summary>
public static class ScenarioActExtensions
{
    /// <summary>
    /// The damage counters `card` was given by the actions in this transition, from its DamageApplied events. For a hit that is LETHAL: a Pokemon that leaves
    /// play is wiped (damage, conditions, tags), so its own `Damage` reads 0 afterwards and cannot say how hard it was hit.
    /// </summary>
    public static int Dealt(this StateTransition t, CardInstance card) =>
        t.Events.Select(e => e.Data).OfType<DamageApplied>().Where(d => d.InstanceId == card.InstanceId).Sum(d => d.Amount);

    public static StateTransition Act(this RulesEngine engine, PlayerAction action)
    {
        if (engine.State is { Scenario: true }) engine.RebaselineInvariants();
        return engine.PerformAction(action);
    }
}
