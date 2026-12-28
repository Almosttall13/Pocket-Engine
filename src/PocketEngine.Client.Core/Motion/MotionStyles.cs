using System.Collections.Immutable;
using System.Text.Json;

namespace PocketEngine.Client.Core;

/// <summary>What a step of a <see cref="MotionPlan"/> shows. Each has its time and look in motion.json.</summary>
public enum MotionKind
{
    Deal, Place, Reveal, Turn, Draw, Return, Shuffle, Discard, Play, Evolve, Devolve, Tool, Stadium, Trainer,
    Energy, Switch, Promote, Attack, Ability, Hit, Heal,
    /// <summary>A Pokémon gets a Special Condition.</summary>
    Status,
    /// <summary>A Special Condition ends.</summary>
    Cure,
    Coins, Knockout, Point,
    /// <summary>What no event told: it changes together with the last step.</summary>
    Settle,
}

/// <summary>How a step looks. The scene has one way of drawing each; no card has its own.</summary>
public enum MotionLook
{
    None,
    /// <summary>Straight from one place to the other.</summary>
    Slide,
    /// <summary>Up close to the player, turning over on the way, and then into the hand.</summary>
    CloseUp,
    /// <summary>Lifted over its place on the board and dropped onto it.</summary>
    Land,
    /// <summary>One Pokémon is carried over to the Active Spot and dropped there, while the one that was there slides away.</summary>
    Trade,
    /// <summary>Energy that pops and rushes to its Pokémon.</summary>
    Pop,
    /// <summary>Shown large in the middle of the table, turning a little, and then off to where it belongs.</summary>
    Show,
    /// <summary>The attacker jumps up while a banner names its attack, and falls back onto its place.</summary>
    Lunge,
    /// <summary>The Pokémon shakes with the damage on it, and then its HP drops.</summary>
    Shake,
    /// <summary>The KO stamp comes down on the card, which shrinks away and falls onto the discard pile.</summary>
    Stamp,
    /// <summary>A banner with the player's points, in which the new ones are filled one after another.</summary>
    Score,
    /// <summary>What happened to a card is said on it: healing, a condition.</summary>
    Mark,
    /// <summary>Each coin flips in the air and lands on its result, one after another.</summary>
    Toss,
    /// <summary>The Pokémon glows, and a banner names its Ability.</summary>
    Glow,
    /// <summary>A banner goes through that says whose turn it is.</summary>
    Banner,
    Flip, Shuffle, Fade,
}

/// <summary>How long one card takes and how long after it the next one of the same step starts, in milliseconds.</summary>
/// <param name="Most">The longest all of them may take together; 0 for no limit. Beyond it they follow each other faster.</param>
public readonly record struct MotionTime(int First, int Each = 0, int Most = 0)
{
    public int For(int count) => First + Each * Math.Max(0, count - 1) is var all && Most > 0 ? Math.Min(all, Most) : all;
}

/// <param name="Time">How long the step takes.</param>
/// <param name="Opponent">The same for the opponent's cards, when that is shorter: the player does not see them up close.</param>
/// <param name="Overlap">How much of its time the next step starts before its end, when that is not the same as for every other step.</param>
/// <param name="Rest">How long what it says stays at least before something else is said on the same card, in milliseconds.</param>
/// <param name="Fastest">The player's own cards are never shown at a quicker Animation speed than this, as a multiple of the time at Normal speed; 0 for no limit.</param>
public readonly record struct MotionStyle(MotionTime Time, MotionLook Look, MotionTime? Opponent = null, double? Overlap = null, int Rest = 0, double Fastest = 0)
{
    /// <summary>How many times as long as the Animation speed asks for the player's own cards take, because of <see cref="Fastest"/>.</summary>
    public double Held { get; init; } = 1;
    public MotionTime Of(bool opponent) => opponent && Opponent is { } theirs ? theirs : Time;
}

/// <summary>How long what the player does on the table takes to be seen, in milliseconds. The table is drawn at once and takes input meanwhile.</summary>
/// <param name="Place">A card that goes to its spot in setup, or back to the hand.</param>
/// <param name="Back">What was let go where it can't go returns to where it came from.</param>
/// <param name="Hand">The hand opens, closes or fills a gap.</param>
public readonly record struct GlideTimes(int Place, int Back, int Hand)
{
    internal GlideTimes Each(Func<int, int> change) => new(change(Place), change(Back), change(Hand));
}

/// <summary>How what lies over the table comes and goes: sheets, screens, a card that is read and the deck's row. It takes input meanwhile. Times are in milliseconds.</summary>
/// <param name="Sheet">A sheet comes in from its edge.</param>
/// <param name="Leave">A sheet or a screen goes.</param>
/// <param name="Screen">The card browser, the decks or one of their pages comes in.</param>
/// <param name="Card">A card grows from its place to be read, or shrinks back.</param>
/// <param name="Row">A card comes into the deck's row or leaves it, and the others close up.</param>
/// <param name="Rise">How far a screen rises as it comes in, in dp.</param>
/// <param name="Pop">How large a card gets as it comes into the row, for its size.</param>
public sealed record MenuStyles(int Sheet, int Leave, int Screen, int Card, int Row, double Rise, double Pop)
{
    /// <summary>The longest any of it may take at Normal speed: menus never make the player wait.</summary>
    public const int Longest = 200;
    internal MenuStyles Each(Func<int, int> change) => this with { Sheet = change(Sheet), Leave = change(Leave), Screen = change(Screen), Card = change(Card), Row = change(Row) };

    internal static MenuStyles Parse(JsonElement root)
    {
        if (!root.TryGetProperty("menus", out var menus)) throw new InvalidDataException("Motion data has no times for menus.");
        int Time(string name) => menus.TryGetProperty(name, out var given) && given.GetInt32() is var time && time > 0 && time <= Longest ? time : throw new InvalidDataException("The menu time '" + name + "' is missing or out of range.");
        double Amount(string name, double least, double most) => menus.TryGetProperty(name, out var given) && given.GetDouble() is var amount && amount >= least && amount <= most ? amount : throw new InvalidDataException("The menu amount '" + name + "' is missing or out of range.");
        return new(Time("sheet"), Time("leave"), Time("screen"), Time("card"), Time("row"), Amount("rise", 0, 100), Amount("pop", 1, 1.5));
    }
}

/// <summary>How the result of a match comes in. It takes input meanwhile, and a tap ends the count.</summary>
/// <param name="Fade">A loss or a draw fades in, in milliseconds.</param>
/// <param name="Count">How long one line of numbers counts up; the next one follows it.</param>
/// <param name="Burst">Around the title of a win.</param>
public sealed record ResultStyle(int Fade, int Count, StreakEffect Burst)
{
    internal ResultStyle Each(Func<int, int> change) => new(change(Fade), change(Count), Burst with { Time = change(Burst.Time) });

    internal static ResultStyle Parse(JsonElement root)
    {
        if (!root.TryGetProperty("result", out var result)) throw new InvalidDataException("Motion data has no times for the result.");
        int Time(string name) => result.TryGetProperty(name, out var given) && given.GetInt32() is var time && time > 0 && time <= 1000 ? time : throw new InvalidDataException("The result's time '" + name + "' is missing or out of range.");
        if (!result.TryGetProperty("burst", out var burst)) throw new InvalidDataException("Motion data has no burst for a win.");
        return new(Time("fade"), Time("count"), MotionEffects.Streaks(burst, "burst"));
    }
}

/// <summary>
/// The times and looks of card motion, parsed from Assets/Layout/motion.json, which lies beside table.json. They are data so that they can be tuned without code.
/// </summary>
public sealed class MotionStyles
{
    private readonly ImmutableDictionary<MotionKind, MotionStyle> _styles;
    /// <summary>How much of a step's time the next one starts before its end: 0 is one after the other.</summary>
    public double Overlap { get; }
    /// <summary>The longest a plan may take, in milliseconds. A longer chain plays faster.</summary>
    public int Longest { get; }
    /// <summary>The same for a plan with an attack, a hit, a heal, a Knock Out or points in it, which is a story told in parts: it plays in full (owner, 2026-12-24).</summary>
    public int LongestAttack { get; }
    /// <summary>The longest a plan with these steps may take, in milliseconds.</summary>
    public int LongestOf(IEnumerable<MotionKind> steps) => steps.Any(s => s is MotionKind.Attack or MotionKind.Hit or MotionKind.Heal or MotionKind.Status or MotionKind.Knockout or MotionKind.Point) ? LongestAttack : Longest;
    /// <summary>With reduced motion: how long a fade takes at most, and how long a card that is shown to the player stays, in milliseconds.</summary>
    private readonly int _fade, _show;
    public GlideTimes Glides { get; private init; }
    public MenuStyles Menus { get; }
    public ResultStyle Result { get; }
    public MotionStyle this[MotionKind kind] => _styles[kind];
    /// <summary>The colors and amounts of what is not a card.</summary>
    public MotionEffects Effects { get; }
    /// <summary>How long after its start the step after one of this kind starts, as a share of its time.</summary>
    public double Before(MotionKind kind) => 1 - (_styles[kind].Overlap ?? Overlap);

    private MotionStyles(ImmutableDictionary<MotionKind, MotionStyle> styles, double overlap, int longest, int longestAttack, int fade, int show, MotionEffects effects, MenuStyles menus, ResultStyle result) { Effects = effects; Menus = menus; Result = result; _styles = styles; Overlap = overlap; Longest = longest; LongestAttack = longestAttack; _fade = fade; _show = show; }

    /// <summary>
    /// The times for reduced motion: the same steps in the same order, each a short fade however many cards take part. A card that is shown to the player,
    /// the name of an attack or an Ability, whose turn it is, coins, hits, heals, a new Special Condition, a Knock Out and points stay long enough to be recognised. A shuffle is nothing but movement, so it takes no time.
    /// </summary>
    public MotionStyles Reduced()
    {
        return new(_styles.ToImmutableDictionary(s => s.Key, s => s.Value with { Time = Short(s.Value.Time, s.Key), Fastest = 0, Opponent = s.Value.Opponent is { } theirs ? Short(theirs, s.Key) : null }), Overlap, Longest, LongestAttack, _fade, _show, Effects, Menus.Each(time => Math.Min(time, _fade)), Result.Each(time => Math.Min(time, _fade))) { Glides = Glides.Each(time => Math.Min(time, _fade)) };
        MotionTime Short(MotionTime time, MotionKind kind) => new(_styles[kind].Look == MotionLook.Shuffle ? 0
            : Math.Min(time.First, _styles[kind].Look == MotionLook.Show || kind is MotionKind.Attack or MotionKind.Hit or MotionKind.Heal or MotionKind.Ability or MotionKind.Turn or MotionKind.Coins or MotionKind.Status or MotionKind.Knockout or MotionKind.Point ? _show : _fade));
    }

    /// <summary>
    /// The same motion at another Animation speed: every time, and the longest a plan may take, is <paramref name="pace"/> times what the data says (0.7 is faster, 1.5 slower),
    /// but no quicker than a step's <see cref="MotionStyle.Fastest"/>.
    /// The display watchdog waits for a plan however long it is, because the table says how long it takes.
    /// </summary>
    public MotionStyles AtPace(double pace) => Times(pace, style => Math.Max(1, style.Fastest / pace));
    /// <summary>All of it <paramref name="times"/> as long, whatever the data says about how quick a step may be.</summary>
    public MotionStyles Stretched(double times) => Times(times, _ => 1);
    private MotionStyles Times(double pace, Func<MotionStyle, double> held)
    {
        if (!(pace > 0 && double.IsFinite(pace))) throw new ArgumentOutOfRangeException(nameof(pace));
        return new(_styles.ToImmutableDictionary(s => s.Key, s => s.Value with { Time = At(s.Value.Time, pace * held(s.Value)), Held = s.Value.Held * held(s.Value), Opponent = s.Value.Opponent is { } theirs ? At(theirs, pace) : null, Rest = (int)Math.Round(s.Value.Rest * pace) }), Overlap, (int)Math.Round(Longest * pace), (int)Math.Round(LongestAttack * pace), (int)Math.Round(_fade * pace), (int)Math.Round(_show * pace), Effects, Menus.Each(Paced), Result.Each(Paced)) { Glides = Glides.Each(Paced) };
        int Paced(int time) => (int)Math.Round(time * pace);
        MotionTime At(MotionTime time, double by) => new((int)Math.Round(time.First * by), (int)Math.Round(time.Each * by), (int)Math.Round(time.Most * by));
    }

    /// <summary>The same, with no time for the steps that are not among <paramref name="drawn"/>: a table that cannot show them does not wait for them.</summary>
    public MotionStyles Only(IReadOnlySet<MotionKind> drawn) =>
        new(_styles.ToImmutableDictionary(s => s.Key, s => drawn.Contains(s.Key) ? s.Value : new MotionStyle(default, s.Value.Look)), Overlap, Longest, LongestAttack, _fade, _show, Effects, Menus, Result) { Glides = Glides };

    public static MotionStyles Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        if (root.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("Unsupported motion data version.");
        double overlap = root.GetProperty("overlap").GetDouble();
        int longest = root.GetProperty("longest").GetInt32(), longestAttack = root.GetProperty("longestAttack").GetInt32();
        if (!(overlap >= 0 && overlap < 1)) throw new InvalidDataException("Motion overlap must be from 0 to less than 1.");
        if (longest <= 0 || longestAttack < longest) throw new InvalidDataException("The longest motion must be positive, and an attack may not take less.");
        if (!root.TryGetProperty("reduced", out var reduced)) throw new InvalidDataException("Motion data has no times for reduced motion.");
        int fade = reduced.GetProperty("fade").GetInt32(), show = reduced.GetProperty("show").GetInt32();
        if (fade <= 0 || show < fade) throw new InvalidDataException("The times for reduced motion are out of range.");
        if (!root.TryGetProperty("glides", out var times)) throw new InvalidDataException("Motion data has no times for glides.");
        int Glide(string name) => times.TryGetProperty(name, out var time) && time.GetInt32() is var given && given > 0 && given <= 500 ? given : throw new InvalidDataException("The time of the glide '" + name + "' is missing or out of range.");
        var glides = new GlideTimes(Glide("place"), Glide("back"), Glide("hand"));
        var styles = ImmutableDictionary.CreateBuilder<MotionKind, MotionStyle>();
        foreach (var step in root.GetProperty("steps").EnumerateObject())
        {
            var kind = Named<MotionKind>(step.Name);
            MotionTime Time(JsonElement of)
            {
                var time = new MotionTime(of.GetProperty("time").GetInt32(), of.TryGetProperty("each", out var each) ? each.GetInt32() : 0, of.TryGetProperty("most", out var most) ? most.GetInt32() : 0);
                return time.First >= 0 && time.First <= longest && time.Each >= 0 && time.Each <= longest && (time.Most == 0 || time.Most >= time.First && time.Most <= longest) ? time : throw new InvalidDataException("The time of motion step '" + step.Name + "' is out of range.");
            }
            MotionTime? opponent = step.Value.TryGetProperty("opponent", out var theirs) ? Time(theirs) : null;
            double? over = step.Value.TryGetProperty("overlap", out var share) ? share.GetDouble() : null;
            int rest = step.Value.TryGetProperty("rest", out var stays) ? stays.GetInt32() : 0;
            double fastest = step.Value.TryGetProperty("fastest", out var quick) ? quick.GetDouble() : 0;
            if (!(fastest >= 0 && fastest <= 1)) throw new InvalidDataException("The fastest speed of motion step '" + step.Name + "' is out of range.");
            if (over is { } o && !(o >= 0 && o < 1) || rest < 0 || rest > longest) throw new InvalidDataException("The overlap or rest of motion step '" + step.Name + "' is out of range.");
            if (!styles.TryAdd(kind, new(Time(step.Value), Named<MotionLook>(step.Value.GetProperty("look").GetString()), opponent, over, rest, fastest))) throw new InvalidDataException("Motion step '" + step.Name + "' is given twice.");
        }
        foreach (var kind in Enum.GetValues<MotionKind>())
            if (!styles.ContainsKey(kind)) throw new InvalidDataException("Motion data has no step '" + Name(kind) + "'.");
        return new(styles.ToImmutable(), overlap, longest, longestAttack, fade, show, MotionEffects.Parse(root), MenuStyles.Parse(root), ResultStyle.Parse(root)) { Glides = glides };
    }

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
    internal static T Named<T>(string? name) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>()) if (Name(value) == name) return value;
        throw new InvalidDataException("Motion data names an unknown " + typeof(T).Name + " '" + name + "'.");
    }
}
