using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Ai;

/// <summary>What an attack is expected to do: damage to the opponent's Active Pokemon (Weakness not counted), what it does to its own user, and everything else it does, worth as much as this much damage.</summary>
public readonly record struct AttackEstimate(double Damage, double Recoil, double Side);

/// <summary>
/// Reads what an attack's effects are worth from the card data, so that <see cref="TacticalScorer"/> can weigh any card without knowing it by name. It is an estimate for ranking moves, not the rules:
/// coins count as their average, a condition it cannot tell from the table counts as not met, and an effect it does not know counts as nothing. What really happens is always left to the engine.
/// It reads only a <see cref="GameView"/>, holds no state of a game and is safe to share between threads.
/// </summary>
public sealed class EffectReader
{
    private static readonly ConditionalWeakTable<CardDatabase, EffectReader> Shared = new();
    /// <summary>The reader for these cards. One is kept for each card database, because a search makes many scorers and the cards never change.</summary>
    public static EffectReader For(CardDatabase db) => Shared.GetValue(db, static d => new EffectReader(d));

    private readonly CardDatabase _db;
    private EffectReader(CardDatabase db) => _db = db;

    /// <summary>Whom an effect is aimed at, as far as a rough estimate needs it.</summary>
    public enum Aim { Unknown, Self, OwnActive, OwnAny, TheirActive, TheirBench, TheirAny }

    private sealed record Aimed(Aim Aim, bool All, int Count);

    private readonly ConcurrentDictionary<EffectTarget, Aimed> _aims = new(ReferenceEqualityComparer.Instance);

    public Aim AimOf(EffectTarget? target) => target == null ? Aim.Unknown : Read(target).Aim;

    private Aimed Read(EffectTarget target) => _aims.GetOrAdd(target, static t =>
    {
        switch (t.Keyword)
        {
            case "self": return new(Aim.Self, false, 1);
            case "activeSelf": return new(Aim.OwnActive, false, 1);
            case "activeOpponent": return new(Aim.TheirActive, false, 1);
            case "benchOpponent" or "allBenchOpponent": return new(Aim.TheirBench, true, 1);
            case "allOpponent": return new(Aim.TheirAny, true, 1);
            case { } k when k.StartsWith("chooseOpponentBench", StringComparison.Ordinal): return new(Aim.TheirBench, false, 1);
            case { } k when k.StartsWith("chooseOpponent", StringComparison.Ordinal): return new(Aim.TheirAny, false, 1);
            case { } k when k.StartsWith("chooseOwn", StringComparison.Ordinal): return new(Aim.OwnAny, false, 1);
        }
        if (t.Spec is SelfTarget) return new(Aim.Self, false, 1);
        if (t.Spec is not QueryTarget { Query: { Entity: "pokemon" } q } target) return new(Aim.Unknown, false, 1);
        bool active = q.Zone.Locations.Contains(Zones.Active), bench = q.Zone.Locations.Contains(Zones.Bench), all = target.Selection.Cardinality is AllCardinality;
        int count = target.Selection.Cardinality is ExactlyCardinality { Value: var n } ? n : 1;
        var aim = (q.Owner, active, bench) switch
        {
            ("self", true, false) => Aim.OwnActive,
            ("self", _, _) => Aim.OwnAny,
            ("opponent", true, false) => Aim.TheirActive,
            ("opponent", false, true) => Aim.TheirBench,
            ("opponent", true, true) => Aim.TheirAny,
            _ => Aim.Unknown,
        };
        return new(aim, all, count);
    });

    /// <summary>The table as one attack sees it: its user, the two sides from that user's point of view, and one more Energy on the user when that is what is being weighed.</summary>
    public readonly struct Table(GameView view, CardView user, CardView? defender, EnergyType? extra = null)
    {
        public readonly GameView View = view;
        public readonly CardView User = user;
        public readonly CardView? Defender = defender;
        public readonly EnergyType? Extra = extra;
        public PlayerView Mine => View.Player(User.OwnerId);
        public PlayerView Theirs => View.OpponentOf(User.OwnerId);
    }

    private sealed class Tally { public double Damage, Recoil, Side, Miss; public Dictionary<string, (double Heads, double Chance)>? Flips; }

    /// <summary>What `attack` would do if `table.User` used it now.</summary>
    public AttackEstimate Estimate(in Table table, AttackDefinition attack)
    {
        double printed = attack.Damage ?? 0;
        if (attack.Effects.Count == 0) return new(printed, 0, 0);
        var tally = new Tally { Damage = printed };
        Add(attack.Effects, 1, table, attack, tally);
        double lands = 1 - Math.Min(1, tally.Miss);
        return new(Math.Max(0, tally.Damage) * lands, tally.Recoil, tally.Side);
    }

    private void Add(List<EffectData> effects, double chance, in Table t, AttackDefinition attack, Tally tally)
    {
        foreach (var e in effects)
        {
            double p = chance * Chance(e.Condition, t, attack, tally.Flips);
            if (p <= 0 && e.Type != "FlipCoins") continue;
            var aimed = e.Target == null ? new Aimed(Aim.Unknown, false, 1) : Read(e.Target);
            double amount = e.Amount == null ? 0 : e.Amount.Number ?? (e.Amount.Measure is { } m ? Count(m, t, tally.Flips) : e.Amount.RefId is { } r && tally.Flips?.TryGetValue(r, out var f) == true ? f.Heads : 0);
            switch (e.Type)
            {
                case "FlipCoins":
                {
                    bool untilTails = e.Coins?.IsKeyword("untilTails") == true;
                    double coins = e.Coins?.Number ?? (e.Coins?.Measure is { } measure ? Count(measure, t, tally.Flips) : 1);
                    double heads = untilTails ? 1 : coins / 2, any = untilTails ? .5 : e.Mode == FlipMode.All ? Math.Pow(.5, coins) : 1 - Math.Pow(.5, coins);
                    if (e.Id != null) (tally.Flips ??= new())[e.Id] = (heads * p, any);
                    if (e.OnHeads != null) Add(e.OnHeads, p * any, t, attack, tally);
                    if (e.OnTails != null) Add(e.OnTails, p * (1 - any), t, attack, tally);
                    if (e.PerHeads != null) Add(e.PerHeads, p * heads, t, attack, tally);
                    break;
                }
                case "VariableDamage" when e.Per is { } per:
                {
                    double count = Count(per, t, tally.Flips);
                    tally.Damage += p * (e.Amounts is { Count: > 0 } steps ? steps[(int)Math.Clamp(Math.Round(count), 0, steps.Count - 1)] : amount * count);
                    break;
                }
                case "DamageModifier" when e.Duration is null or Duration.Instant:
                    if (e.Direction == Direction.Outgoing) tally.Damage += p * amount;
                    break;
                case "DamageModifier" when e.Duration == Duration.OpponentNextTurn:
                    tally.Side += p * .4 * Math.Abs(amount);
                    break;
                case "DamageModifier" when e.Duration == Duration.YourNextTurn:
                    tally.Side += p * .3 * amount;
                    break;
                case "DamagePrevention" when e.Duration is null or Duration.Instant:
                    if (e.Direction == Direction.Outgoing) tally.Miss += p;
                    break;
                case "DamagePrevention":
                    tally.Side += p * 45;
                    break;
                case "Damage":
                    if (aimed.Aim == Aim.Self) tally.Recoil += p * amount;
                    else if (aimed.Aim == Aim.TheirActive) tally.Damage += p * amount;
                    else if (aimed.Aim == Aim.TheirAny && (attack.Damage ?? 0) == 0) tally.Damage += p * amount;
                    else if (aimed.Aim is Aim.TheirBench or Aim.TheirAny) tally.Side += p * .6 * amount * (aimed.All ? t.Theirs.Bench.Count : Math.Min(aimed.Count, t.Theirs.Bench.Count));
                    else if (aimed.Aim is Aim.OwnAny) tally.Side -= p * .4 * amount;
                    break;
                case "ApplyStatus":
                {
                    double worth = e.Status switch { StatusCondition.Paralyzed => 45, StatusCondition.Asleep => 25, StatusCondition.Confused => 22, StatusCondition.Burned => 20, _ => 18 };
                    if (e.Status is { } s && (aimed.Aim == Aim.Self ? t.User : t.Defender)?.StatusConditions.Contains(s) == true) worth = 0;
                    tally.Side += p * (aimed.Aim == Aim.Self ? -worth : worth);
                    break;
                }
                case "Heal":
                    tally.Side += p * .5 * (aimed.Aim == Aim.Self ? Math.Min(amount, t.User.Damage) : Math.Min(amount, t.Mine.AllBoardPokemon().Max(m => m.Damage)));
                    break;
                case "EnergyDiscard":
                {
                    bool own = aimed.Aim is Aim.Self or Aim.OwnActive or Aim.OwnAny;
                    int has = (own ? t.User : t.Defender)?.AttachedEnergy.Count ?? 0;
                    double gone = e.Amount?.IsKeyword("all") == true ? has : Math.Min(amount, has);
                    tally.Side += p * gone * (own ? -12 : 20);
                    break;
                }
                case "Denial":
                    tally.Side += p * (e.Deny, aimed.Aim) switch
                    {
                        ("attack", Aim.Self) => -.35 * tally.Damage,
                        ("attack", _) => e.Gate == null ? 40 : 20,
                        ("retreat", Aim.Self) => -5,
                        ("retreat", _) => 5,
                        _ => 8,
                    };
                    break;
                case "AttachEnergy": tally.Side += p * 22 * Math.Max(1, amount); break;
                case "Draw": tally.Side += p * 9 * Math.Max(1, amount); break;
                case "Search" or "SearchRandom" or "PutOnBench": tally.Side += p * 9 * Math.Max(1, e.Count ?? aimed.Count); break;
                case "MoveEnergy": tally.Side += p * 5; break;
                case "Discard": tally.Side += p * 3; break;
                case "CopyAttack": if (attack.Damage == null) tally.Damage += p * 40; break;
            }
        }
    }

    /// <summary>The chance that every condition holds: 1 or 0 for what the table shows, the coins' chance for "if heads", 0 for what it cannot tell.</summary>
    private double Chance(List<EffectCondition>? conditions, in Table t, AttackDefinition? attack, Dictionary<string, (double Heads, double Chance)>? flips)
    {
        if (conditions == null) return 1;
        double chance = 1;
        foreach (var c in conditions)
        {
            double one = c.AnyOf is { Count: > 0 } any ? AnyOf(any, t, attack, flips) : c.AllOf is { Count: > 0 } all ? Chance(all, t, attack, flips) : One(c, t, attack, flips) ?? 0;
            chance *= c.Negate == true ? 1 - one : one;
        }
        return chance;
    }

    private double AnyOf(List<EffectCondition> any, in Table t, AttackDefinition? attack, Dictionary<string, (double Heads, double Chance)>? flips)
    {
        double none = 1;
        foreach (var c in any) none *= 1 - Chance([c], t, attack, flips);
        return 1 - none;
    }

    /// <summary>Whether the conditions of a lasting effect ("your Ninetales", "a Pokemon ex") hold for this attacker and defender.</summary>
    public bool Holds(List<EffectCondition>? conditions, in Table t) => Chance(conditions, t, null, null) > 0;

    private double? One(EffectCondition c, in Table t, AttackDefinition? attack, Dictionary<string, (double Heads, double Chance)>? flips)
    {
        string? flip = c.Ref ?? c.SubjectRefId;
        if (c.Check == "triggered")
        {
            if (flip == null || flips == null || !flips.TryGetValue(flip, out var f)) return null;
            return c.Value.ValueKind == JsonValueKind.False ? 1 - f.Chance : f.Chance;
        }
        if (c.Check == "ran") return 1;
        bool theirs = c.Subject is "activeOpponent" or "opponent" or "benchOpponent";
        var player = theirs ? t.Theirs : t.Mine;
        if (c.Subject is "player" or "opponent")
            return c.Check switch
            {
                "points" => Compare(player.Points, c, t),
                "handSize" => Compare(player.HandCount, c, t),
                "benchSize" => Compare(player.Bench.Count, c, t),
                "energyInPlay" => Compare(InPlay(player, c.EnergyType, t), c, t),
                "energyTypesInPlay" => Compare(player.AllBoardPokemon().SelectMany(m => m.AttachedEnergy).Distinct().Count(), c, t),
                "stadiumInPlay" => t.View.Stadium != null ? 1 : 0,
                _ => null,
            };
        if (c.Subject is "benchSelf" or "benchOpponent")
        {
            foreach (var mon in player.Bench) if (On(c, mon, t, attack) is > 0) return 1;
            return 0;
        }
        var subject = c.Subject switch { "self" => t.User, "activeSelf" => t.Mine.Active, "activeOpponent" => t.Defender, _ => null };
        return subject == null ? null : On(c, subject, t, attack);
    }

    private double? On(EffectCondition c, CardView mon, in Table t, AttackDefinition? attack)
    {
        if (_db.Get(mon.DefinitionKey).InPlayPokemon is not { } printed) return null;
        return c.Check switch
        {
            "isEx" => Said((printed.KnockoutPoints ?? 1) > 1, c),
            "status" => mon.StatusConditions.Any(s => Named(c.Value, s.Camel())) || (c.Value.ValueKind == JsonValueKind.Undefined && mon.StatusConditions.Count > 0) ? 1 : 0,
            "toolAttached" => Said(mon.AttachedTools.Count > 0, c),
            "damage" => Compare(mon.Damage, c, t),
            "remainingHp" => Compare(printed.Hp - mon.Damage, c, t),
            "energyAttached" => Compare(Energy(mon, c.EnergyType, t), c, t),
            "energyAttachedBeyondCost" when attack != null => Compare(Beyond(mon, attack, c.EnergyType, t), c, t),
            "stage" => Named(c.Value, printed.Stage.Camel()) ? 1 : 0,
            "type" => printed.Types.Any(x => Named(c.Value, x)) ? 1 : 0,
            "name" => Named(c.Value, _db.Get(mon.DefinitionKey).Name) ? 1 : 0,
            "hasAbility" => Said(printed.Abilities.Count > 0, c),
            "zone" => Named(c.Value, mon.InstanceId == t.View.Player(mon.OwnerId).Active?.InstanceId ? Zones.Active : Zones.Bench) ? 1 : 0,
            _ => null,
        };
    }

    private static int InPlay(PlayerView player, EnergyType? type, in Table t)
    {
        int sum = 0;
        foreach (var mon in player.AllBoardPokemon()) sum += Energy(mon, type, t);
        return sum;
    }

    private static int Beyond(CardView mon, AttackDefinition attack, EnergyType? type, in Table t)
    {
        int spare = Energy(mon, (EnergyType?)null, t) - attack.Cost.Count;
        if (type is not { } wanted) return spare;
        string name = wanted.Camel();
        return Math.Min(spare, Energy(mon, type, t) - attack.Cost.Count(c => c == name));
    }

    private static double Said(bool holds, EffectCondition c) => holds != (c.Value.ValueKind == JsonValueKind.False) ? 1 : 0;

    private static bool Named(JsonElement value, string name) => value.ValueKind switch
    {
        JsonValueKind.String => string.Equals(value.GetString(), name, StringComparison.Ordinal),
        JsonValueKind.Array => value.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.String && v.GetString() == name),
        _ => false,
    };

    private double? Compare(double left, EffectCondition c, in Table t)
    {
        double right;
        if (c.Value.ValueKind == JsonValueKind.Number) right = c.Value.GetDouble();
        else if (c.Value.ValueKind == JsonValueKind.Object && c.Value.TryGetProperty("subject", out var subject) && c.Value.TryGetProperty("count", out var count))
            right = Count(new EffectPer { Subject = subject.GetString()!, Count = count.GetString()! }, t, null);
        else return null;
        return c.Operator switch { ">" => left > right, "<" => left < right, "<=" => left <= right, "==" => left == right, "!=" => left != right, _ => left >= right } ? 1 : 0;
    }

    private static int Energy(CardView mon, EnergyType? type, in Table t)
    {
        int n = 0;
        foreach (var e in mon.AttachedEnergy) if (type == null || e == type) n++;
        if (t.Extra is { } extra && mon.InstanceId == t.User.InstanceId && (type == null || extra == type)) n++;
        return n;
    }

    /// <summary>A number read off the table ("for each of your Benched [L] Pokemon"); 0 for one it does not know.</summary>
    private double Count(EffectPer per, in Table t, Dictionary<string, (double Heads, double Chance)>? flips)
    {
        if (per.Ref is { } id) return flips != null && flips.TryGetValue(id, out var f) ? per.Of == "triggered" ? f.Chance : f.Heads : 0;
        var player = per.Subject == "opponent" ? t.Theirs : t.Mine;
        switch (per.Count)
        {
            case "benchSize": return Matching(player.Bench, per.Filter);
            case "boardSize": return Matching(player.AllBoardPokemon(), per.Filter);
            case "handSize": return per.Filter == null ? player.HandCount : 0;
            case "energyInPlay": { int sum = 0; foreach (var m in player.AllBoardPokemon()) sum += Energy(m, per.Filter, t); return sum; }
        }
        var mon = per.Subject switch { "self" => t.User, "activeSelf" => t.Mine.Active, "activeOpponent" or "target" => t.Defender, _ => null };
        if (mon == null) return 0;
        return per.Count switch
        {
            "energyAttached" => Energy(mon, per.Filter, t),
            "energyTypesAttached" => mon.AttachedEnergy.Distinct().Count(),
            "damage" => mon.Damage,
            "remainingHp" => (_db.Get(mon.DefinitionKey).InPlayPokemon?.Hp ?? 0) - mon.Damage,
            "retreatCost" => _db.Get(mon.DefinitionKey).InPlayPokemon?.RetreatCost ?? 0,
            _ => 0,
        };
    }

    private int Matching(IReadOnlyList<CardView> mons, Dictionary<string, string>? filter)
    {
        if (filter == null || filter.Count == 0) return mons.Count;
        int n = 0;
        foreach (var mon in mons) if (FilterVocabulary.Matches(_db.Get(mon.DefinitionKey), filter)) n++;
        return n;
    }

    /// <summary>The Energy on a Pokemon that a filter asks for: of any of its types, or all of it without one.</summary>
    private static int Energy(CardView mon, Dictionary<string, string>? filter, in Table t)
    {
        if (filter == null || !filter.TryGetValue("type", out var types)) return Energy(mon, (EnergyType?)null, t);
        int n = 0;
        foreach (var name in FilterConverter.Split(types)) if (Enum.TryParse<EnergyType>(name, true, out var type)) n += Energy(mon, type, t);
        return n;
    }
}
