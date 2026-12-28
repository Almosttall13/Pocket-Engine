using System.Text;
using PocketEngine.Engine;
using PocketEngine.Model;
using CardMarkup = PocketEngine.Presentation.CardMarkup;

namespace PocketEngine.Cli;

/// <summary>ANSI colour, off when the output is not a terminal (a pipe, a test) or the person asked for none.</summary>
public sealed class Style
{
    public bool Enabled { get; }
    public Style(bool enabled) => Enabled = enabled;

    /// <summary>Colour on unless output is redirected, NO_COLOR is set, or `--no-color` was given.</summary>
    public static Style Detect(bool noColorFlag) =>
        new(!noColorFlag && !Console.IsOutputRedirected && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")));

    private string Wrap(string code, string s) => Enabled ? $"\u001b[{code}m{s}\u001b[0m" : s;
    public string Bold(string s) => Wrap("1", s);
    public string Dim(string s) => Wrap("2", s);
    public string Red(string s) => Wrap("31", s);
    public string Green(string s) => Wrap("32", s);
    public string Yellow(string s) => Wrap("33", s);
    public string Cyan(string s) => Wrap("36", s);

    /// <summary>One Energy as its coloured letter: Grass G, Fire R, Water W, Lightning L, Psychic P, Fighting F, Darkness D, Metal M, Dragon N, Colorless C.</summary>
    public string Energy(string type) => Wrap(type switch
    {
        "grass" => "32", "fire" => "31", "water" => "34", "lightning" => "33", "psychic" => "35",
        "fighting" => "38;5;172", "darkness" => "38;5;61", "metal" => "37", "dragon" => "38;5;178", _ => "97",
    }, EnergyLetter(type));

    public string Energy(EnergyType type) => Energy(type.Camel());

    public static string EnergyLetter(string type) => type switch
    {
        "grass" => "G", "fire" => "R", "water" => "W", "lightning" => "L", "psychic" => "P",
        "fighting" => "F", "darkness" => "D", "metal" => "M", "dragon" => "N", "colorless" => "C", _ => "?",
    };
}

/// <summary>
/// Draws the game as text for ONE player: <c>engine.ViewFor(me)</c> - their own hand, only the SIZE of the opponent's, no deck contents. Rules are never decided
/// here; this only reads the view (and asks the engine for the one derived number a view lacks, a Pokemon's current maximum HP).
/// </summary>
public sealed class BoardRenderer
{
    private readonly CardDatabase _cardDB;
    private readonly RulesEngine _engine;
    private readonly Style _style;
    private readonly string _me;

    public BoardRenderer(CardDatabase cardDB, RulesEngine engine, Style style, string me)
    {
        _cardDB = cardDB;
        _engine = engine;
        _style = style;
        _me = me;
    }

    public string Name(CardView c) => _cardDB.Get(c.DefinitionKey).Name;

    public string Energies(IEnumerable<EnergyType> types) => Energies(types.Select(t => t.Camel()));

    public string Energies(IEnumerable<string> types)
    {
        var list = types.OrderBy(t => EnergyTypes.All.ToList().IndexOf(t)).Select(_style.Energy).ToList();
        return list.Count == 0 ? _style.Dim("-") : string.Join("", list);
    }

    /// <summary>The names the player can refer to a card by: A / B1.. (their board), oA / oB1.. (the opponent's), H1.. (their hand).</summary>
    public static IEnumerable<(string Ref, CardView Card)> References(GameView view, string me)
    {
        var mine = view.Player(me);
        var theirs = view.OpponentOf(me);
        if (mine.Active != null) yield return ("A", mine.Active);
        for (int i = 0; i < mine.Bench.Count; i++) yield return ($"B{mine.BenchSlots[i] + 1}", mine.Bench[i]);
        if (theirs.Active != null) yield return ("OA", theirs.Active);
        for (int i = 0; i < theirs.Bench.Count; i++) yield return ($"OB{theirs.BenchSlots[i] + 1}", theirs.Bench[i]);
        for (int i = 0; i < mine.Hand.Count; i++) yield return ($"H{i + 1}", mine.Hand[i]);
    }

    /// <summary>"Charmander  40/60 HP  RR  [Poisoned]  weak: Water  retreat 1" - one Pokemon on the board.</summary>
    private string PokemonLine(string label, CardView c)
    {
        var def = _cardDB.Get(c.DefinitionKey);
        var pokemon = def.InPlayPokemon!;
        int max = _engine.MaxHpInPlay(c.InstanceId) ?? pokemon.Hp;
        int hp = Math.Max(0, max - c.Damage);
        var hpText = $"{hp}/{max} HP";
        hpText = c.Damage == 0 ? _style.Green(hpText) : hp * 3 <= max ? _style.Red(hpText) : _style.Yellow(hpText);

        var sb = new StringBuilder();
        sb.Append($"  {_style.Cyan(label.PadRight(3))} {_style.Bold(def.Name)}  {hpText}  {Energies(c.AttachedEnergy)}");
        if (c.AttachedTools.Count > 0) sb.Append("  tool: " + string.Join(", ", c.AttachedTools.Select(t => _cardDB.Has(t) ? _cardDB.Get(t).Name : t)));
        if (c.StatusConditions.Count > 0) sb.Append("  " + _style.Red("[" + string.Join(", ", c.StatusConditions.Select(x => Text.Cap(x.Camel()))) + "]"));
        sb.Append(_style.Dim($"  weak: {(pokemon.Weakness == null ? "-" : Text.Cap(pokemon.Weakness))}  retreat {pokemon.RetreatCost}"));
        return sb.ToString();
    }

    private string PlayerHeader(PlayerView p, string title, int toWin)
    {
        return $" {_style.Bold(title)}  points {_style.Yellow($"{p.Points}/{toWin}")}  hand {p.HandCount}  deck {p.DeckCount}  discard {p.Discard.Count}"
               + $"  energy zone: {string.Join("/", p.EnergyTypes.Select(t => _style.Energy(t)))}"
               + (p.EnergyPreview is { } preview ? $"  preview: {_style.Energy(preview)}" : ""); // the Energy Preview is public: both players' headers show it
    }

    /// <param name="pointsToWin">The ruleset's points needed to win.</param>
    public string Board(GameView view, int pointsToWin)
    {
        var mine = view.Player(_me);
        var theirs = view.OpponentOf(_me);
        var sb = new StringBuilder();
        string rule = _style.Dim(new string('-', 78));

        sb.AppendLine(rule);
        sb.AppendLine(PlayerHeader(theirs, theirs.PlayerId, pointsToWin));
        // The opponent on top, bench first, so that the two Active Pokemon face each other across the middle.
        for (int i = theirs.Bench.Count - 1; i >= 0; i--) sb.AppendLine(PokemonLine($"oB{theirs.BenchSlots[i] + 1}", theirs.Bench[i]));
        if (theirs.Active != null) sb.AppendLine(PokemonLine("oA", theirs.Active));
        sb.AppendLine(rule);
        if (view.Stadium != null) sb.AppendLine($"  Stadium: {_style.Bold(_cardDB.Has(view.Stadium.DefinitionKey) ? _cardDB.Get(view.Stadium.DefinitionKey).Name : view.Stadium.DefinitionKey)}  ({view.Stadium.OwnerId}'s)");
        if (mine.Active != null) sb.AppendLine(PokemonLine("A", mine.Active));
        for (int i = 0; i < mine.Bench.Count; i++) sb.AppendLine(PokemonLine($"B{mine.BenchSlots[i] + 1}", mine.Bench[i]));
        sb.AppendLine(PlayerHeader(mine, mine.PlayerId + " (you)", pointsToWin)
                      + (mine.NextEnergy != null && view.ActivePlayerId == _me ? $"  next energy: {_style.Energy(mine.NextEnergy.Value)}" : ""));
        sb.Append(rule);
        return sb.ToString();
    }

    /// <summary>Everything a player may know about one card: its printed text, and what is on it if it is on the board.</summary>
    public string CardInfo(CardView c)
    {
        var def = _cardDB.Get(c.DefinitionKey);
        var sb = new StringBuilder();
        var pokemon = def.InPlayPokemon;
        if (pokemon != null)
        {
            string stage = def.Trainer?.PlayAsPokemon != null ? "Fossil (plays as a Basic Pokemon)" : pokemon.Stage switch { PokemonStage.Basic => "Basic", PokemonStage.Stage1 => "Stage 1", _ => "Stage 2" };
            sb.AppendLine($"{_style.Bold(def.Name)}  -  {stage}{(pokemon.EvolvesFrom != null ? $", evolves from {pokemon.EvolvesFrom}" : "")}");
            int max = _engine.MaxHpInPlay(c.InstanceId) ?? pokemon.Hp;
            sb.AppendLine($"  Type: {string.Join("/", pokemon.Types.Select(Text.Cap))}   HP: {(max - c.Damage)}/{max}   Weakness: {(pokemon.Weakness == null ? "none" : Text.Cap(pokemon.Weakness))}   Retreat cost: {(pokemon.CanRetreat ? pokemon.RetreatCost.ToString() : "can't retreat")}"
                          + (pokemon.KnockoutPoints is > 1 ? $"   Worth {pokemon.KnockoutPoints} points" : ""));
            foreach (var ability in pokemon.Abilities)
            {
                sb.AppendLine($"  Ability: {_style.Bold(ability.Name.English)}{(ability.Usage == AbilityUsage.Passive ? " (always on)" : ability.Usage == AbilityUsage.OnceEachTurn ? " (once per turn)" : "")}");
                if (ability.Text?.English is { Length: > 0 } t) sb.AppendLine($"      {CardMarkup.Plain(t)}");
            }
            foreach (var attack in pokemon.Attacks)
            {
                sb.AppendLine($"  Attack: {_style.Bold(attack.Name.English)}  [{AttackCost(attack)}]  {(attack.Damage is { } d ? d.ToString() : "-")}");
                if (attack.Text?.English is { Length: > 0 } t) sb.AppendLine($"      {CardMarkup.Plain(t)}");
            }
            if (def.Trainer?.Text?.English is { Length: > 0 } fossilText) sb.AppendLine($"  {CardMarkup.Plain(fossilText)}");
        }
        else if (def.Trainer != null)
        {
            sb.AppendLine($"{_style.Bold(def.Name)}  -  {Text.Cap(def.Trainer.Kind.Wire())}");
            if (def.Trainer.Text?.English is { Length: > 0 } t) sb.AppendLine($"  {CardMarkup.Plain(t)}");
        }

        if (c.AttachedEnergy.Count > 0 || c.Damage > 0 || c.StatusConditions.Count > 0 || c.AttachedTools.Count > 0)
        {
            sb.AppendLine($"  On the board: damage {c.Damage}, energy {Energies(c.AttachedEnergy)}"
                          + (c.StatusConditions.Count > 0 ? $", {string.Join(", ", c.StatusConditions.Select(x => Text.Cap(x.Camel())))}" : "")
                          + (c.AttachedTools.Count > 0 ? $", tool {string.Join(", ", c.AttachedTools.Select(t => _cardDB.Has(t) ? _cardDB.Get(t).Name : t))}" : ""));
        }
        if (c.Under.Count > 0) sb.AppendLine($"  Evolved from: {string.Join(" > ", c.Under.Select(u => _cardDB.Has(u) ? _cardDB.Get(u).Name : u))}");
        return sb.ToString().TrimEnd();
    }

    /// <summary>An attack's Energy cost as coloured letters, e.g. "RRC".</summary>
    public string AttackCost(AttackDefinition attack) =>
        attack.Cost.Count == 0 ? "free" : string.Join("", attack.Cost.Select(_style.Energy));

    /// <summary>The hand, one card per line with a one-line summary (use `info H#` for the full text). `why` explains a card the engine would not let the player play right now.</summary>
    public string Hand(GameView view, Func<CardView, string?> why)
    {
        var hand = view.Player(_me).Hand;
        if (hand.Count == 0) return "  (your hand is empty)";
        var sb = new StringBuilder();
        for (int i = 0; i < hand.Count; i++)
        {
            var c = hand[i];
            var def = _cardDB.Get(c.DefinitionKey);
            string summary = def.Pokemon is { } p
                ? $"{(p.Stage == PokemonStage.Basic ? "Basic" : p.Stage == PokemonStage.Stage1 ? "Stage 1" : "Stage 2")} {string.Join("/", p.Types.Select(Text.Cap))}, {p.Hp} HP" + (p.EvolvesFrom != null ? $", from {p.EvolvesFrom}" : "")
                : $"{Text.Cap((def.Trainer?.Kind ?? TrainerKind.Item).Wire())}" + (def.Trainer?.PlayAsPokemon != null ? $" (Fossil, {def.Trainer.PlayAsPokemon.Hp} HP)" : "");
            string text = def.Trainer?.Text?.English is { Length: > 0 } t ? "  " + _style.Dim(CardMarkup.Plain(t)) : "";
            var reason = why(c);
            sb.AppendLine($"  {_style.Cyan($"H{i + 1}".PadRight(3))} {_style.Bold(def.Name)}  ({summary}){text}" + (reason != null ? _style.Dim($"  [can't play now: {reason}]") : ""));
        }
        return sb.ToString().TrimEnd();
    }
}
