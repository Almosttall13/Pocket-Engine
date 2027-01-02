using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Effects;

namespace PocketEngine.Model;

/// <summary>
/// Holds immutable card definitions, keyed by "{setId}:{cardId}". Definitions
/// are pure data (loaded from JSON) - never subclassed, never mutated at
/// runtime. This is what makes balance patches / new sets a data change
/// rather than a code change.
/// </summary>
public sealed class CardDatabase
{
    // A misspelled member ("effect" for "effects") used to be dropped silently, leaving an ability or attack that loads and does nothing,
    // so an unknown member is an error. Compile-time contracts: see ContentReadContext.
    private static JsonSerializerOptions JsonOptions => ContentJson.Strict;

    private readonly Dictionary<string, CardDefinition> _definitions = new();
    private readonly SortedDictionary<string, int> _sets = new(StringComparer.Ordinal); // set id -> set version
    private ContentIdentity? _identity;

    /// <summary>The rules vocabulary this database's cards are validated against and its games play by (effect primitives, predicate checks, denial kinds, measures). One per database, so registering something here reaches no other.</summary>
    public Registries Registries { get; }

    public CardDatabase(Registries? registries = null) => Registries = registries ?? new Registries();

    /// <summary>
    /// Off (the default): a set file with a member the loader does not know in a condition or a filter is refused (see <see cref="CardMemberCheck"/>). On: it loads, and each such member is listed in
    /// <see cref="Warnings"/> instead. For a person trying a new card idea or play testing; CI, the review gate and `promote` always load strictly.
    /// </summary>
    public bool LenientMembers { get; set; }

    /// <summary>What a lenient load let through: one line per unknown member (path included). Empty after a strict load.</summary>
    public List<string> Warnings { get; } = new();

    public static CardDatabase FromFiles(IEnumerable<string> paths, TagVocabulary? tags = null, bool lenientMembers = false)
    {
        var db = new CardDatabase { LenientMembers = lenientMembers };
        if (tags != null) db.Registries.Tags = tags;
        foreach (var path in paths) db.LoadSetFile(path);
        db.ValidateEvolutionLinks(); // a whole database is loaded from here, so every evolution's base must be in it
        return db;
    }

    /// <summary>
    /// Every `evolvesFrom` must name a Pokemon that exists, matched by exact name as the evolve rule does (Legality / Evolve admission compare names), and
    /// that sits one stage below: a Stage 1 evolves from a Basic (a Fossil played as a Pokemon counts), a Stage 2 from a Stage 1, and a Basic from nothing.
    /// A link that matches nothing - a misspelt or differently-cased name, a card that was never added - does not fail anywhere else: the evolution just never
    /// becomes legal. So the whole database is checked here, once everything is loaded; a set loaded on its own through <see cref="LoadSet"/> is not (its
    /// evolutions may rely on another set), which is why this is a separate step. Throws <see cref="InvalidDataException"/> listing every bad link.
    /// </summary>
    public CardDatabase ValidateEvolutionLinks()
    {
        var stagesByName = _definitions.Values
            .Where(d => d.InPlayPokemon != null)
            .GroupBy(d => d.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(d => d.InPlayPokemon!.Stage).ToHashSet(), StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var card in _definitions.Values.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var mon = card.Pokemon;
            if (mon == null) continue;
            if (mon.EvolvesFrom == null)
            {
                if (mon.Stage != PokemonStage.Basic) errors.Add($"{card.Key} ({card.Name}) is a {mon.Stage} but has no `evolvesFrom`");
                continue;
            }
            if (mon.Stage == PokemonStage.Basic) { errors.Add($"{card.Key} ({card.Name}) is a Basic but has `evolvesFrom` \"{mon.EvolvesFrom}\""); continue; }
            if (!stagesByName.TryGetValue(mon.EvolvesFrom, out var stages))
            {
                var near = stagesByName.Keys.Where(n => string.Equals(n, mon.EvolvesFrom, StringComparison.OrdinalIgnoreCase)).ToList();
                errors.Add($"{card.Key} ({card.Name}) evolves from \"{mon.EvolvesFrom}\", which is not the name of any card in the database" +
                           (near.Count > 0 ? $" (did you mean \"{near[0]}\"? names are matched exactly)" : ""));
            }
            else if (!stages.Contains(mon.Stage - 1))
                errors.Add($"{card.Key} ({card.Name}) is a {mon.Stage} and evolves from \"{mon.EvolvesFrom}\", but no card of that name is a {mon.Stage - 1}");
        }
        // A `CreateCard` must name a card that exists, or playing it would only fail mid-game.
        foreach (var card in _definitions.Values.OrderBy(d => d.Key, StringComparer.Ordinal))
            foreach (var effect in EffectsOf(card).Where(e => e.Type == "CreateCard"))
                if (!FindByName(effect.Card ?? "").Any()) errors.Add($"{card.Key} ({card.Name}) makes a card named \"{effect.Card}\", which is not the name of any card in the database");
        // So must an `EvolvesAs`: a misspelt name would leave the Ability doing nothing.
        foreach (var card in _definitions.Values.OrderBy(d => d.Key, StringComparer.Ordinal))
            foreach (var effect in EffectsOf(card).Where(e => e.Type == "EvolvesAs"))
                if (!stagesByName.ContainsKey(effect.Card ?? "")) errors.Add($"{card.Key} ({card.Name}) evolves as \"{effect.Card}\", which is not the name of any Pokemon in the database");
        // A named measure ("handCount:Sweet Honey", "attackUses:Sweets Relay") must name a card or an attack that exists, or it would read 0 for the whole game.
        var cardNames = _definitions.Values.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var attackNames = _definitions.Values.Where(d => d.Pokemon != null).SelectMany(d => d.Pokemon!.Attacks).Select(a => a.Name.English).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var card in _definitions.Values.OrderBy(d => d.Key, StringComparer.Ordinal))
            foreach (var per in EffectsOf(card).Select(e => e.Per).Where(p => p is { Ref: null } && Effects.MeasureRegistry.IsPlayerSubject(p.Subject)))
                if (Effects.MeasureRegistry.TryParameterised(per!.Count, out var measure, out var named))
                {
                    bool real = measure == "handCount" ? cardNames.Contains(named) : attackNames.Contains(named);
                    if (!real) errors.Add($"{card.Key} ({card.Name}) counts \"{per.Count}\", but no {(measure == "handCount" ? "card" : "attack")} is named \"{named}\"");
                }
        if (errors.Count > 0) throw new InvalidDataException("Evolution links that can never be played:\n  " + string.Join("\n  ", errors));
        return this;
    }

    /// <summary>
    /// "Move all Energy from this Pokemon to your Benched Pokemon in any way you like" (Lunala) is written as ONE effect: a MoveEnergy with `energyType: "all"`, `amount: "all"` and
    /// `distribution: "playerChoice"`. The player divides each KIND of Energy separately - [P] among the Bench, then [W] among the Bench - and the pause contract allows one decision per
    /// primitive, so it is stored as one such effect per Energy type, each naming its type and its whole `pool`. Types the Pokemon has none of ask nothing and change nothing.
    /// </summary>
    private static void ExpandMoveAllEnergy(CardDefinition card)
    {
        static void Visit(List<EffectData>? list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                Visit(e.OnHeads); Visit(e.OnTails); Visit(e.PerHeads); Visit(e.Then); if (e.Options != null) foreach (var o in e.Options) Visit(o.Effects);
                if (e.Type != "MoveEnergy" || e.Distribution != Distribution.PlayerChoice || e.EnergyType is not { IsAll: true } || e.Id != null) continue;
                var expanded = Enum.GetValues<EnergyType>().Select(t => e with { EnergyType = EnergyChoice.Of(t), Amount = NumberOrKeyword.OfKeyword("all"), Pool = NumberOrKeyword.OfKeyword("all") }).ToList();
                list.RemoveAt(i); list.InsertRange(i, expanded); i += expanded.Count - 1;
            }
        }
        if (card.Trainer != null) { Visit(card.Trainer.Effects); Visit(card.Trainer.EndOfTurn); }
        if (card.Pokemon != null)
        {
            foreach (var a in card.Pokemon.Attacks) Visit(a.Effects);
            foreach (var a in card.Pokemon.Abilities) Visit(a.Effects);
        }
    }

    /// <summary>Every effect of a card, nested ones (a coin flip's branches) included.</summary>
    public static IEnumerable<EffectData> EffectsOf(CardDefinition card)
    {
        IEnumerable<EffectData> Walk(IEnumerable<EffectData>? list) => (list ?? Enumerable.Empty<EffectData>()).SelectMany(e => new[] { e }.Concat(Walk(e.OnHeads)).Concat(Walk(e.OnTails)).Concat(Walk(e.PerHeads)).Concat(Walk(e.Options?.SelectMany(o => o.Effects))));
        var roots = new List<EffectData>();
        if (card.Trainer != null) roots.AddRange(card.Trainer.Effects);
        if (card.Pokemon != null)
        {
            foreach (var a in card.Pokemon.Attacks) roots.AddRange(a.Effects);
            foreach (var a in card.Pokemon.Abilities) roots.AddRange(a.Effects);
        }
        return Walk(roots);
    }

    /// <summary>
    /// Load-time targeting validation (targeting-schema §15): dangling or duplicate result ids, unknown target
    /// keywords, malformed selections. A bad card is rejected here, with its key and effect path in the message,
    /// instead of failing - or silently misbehaving - mid-game.
    /// </summary>
    private void ValidateTargeting(CardDefinition card)
    {
        ValidateEndTurn(card);
        ValidateChoose(card);
        ValidateReturnToHand(card);
        if (card.Trainer != null) { ValidateTrainer(card); ValidatePlayAsPokemon(card); } // a Fossil's Pokemon side is checked like any Pokemon (it was never reached before: the Pokemon-only return below came first)
        if (card.Pokemon == null) return;
        foreach (var attack in card.Pokemon.Attacks) { EffectListValidator.ValidateOrThrow(Registries, $"{card.Key}/{attack.Id}", attack.Effects, inAttack: true); ValidateAlternateCosts(card.Key, attack); }
        foreach (var ability in card.Pokemon.Abilities) ValidateAbility($"{card.Key}/{ability.Id}", ability);
        ValidatePokemonStrings(card.Key, card.Pokemon);
        ValidateTags(card.Key, card.Pokemon);
    }

    /// <summary>
    /// `EndTurn` ("Your turn ends") is honoured by the follow-up of a played Supporter or Item (Kiawe) and of a Pokemon's once-each-turn Ability that the player activates (Giratina ex), once the
    /// other effects are done, so it is accepted only as the LAST top-level effect of one of those. Anywhere else (in a coin flip branch, a Reaction, an attack, a passive or triggered Ability, a
    /// Tool or Stadium) it would silently do nothing, so the card is refused.
    /// </summary>
    private void ValidateEndTurn(CardDefinition card)
    {
        var ends = Registries.Effects;
        bool IsEnd(EffectData e) => ends.TryGet(e.Type, out var p) && p.EndsTurn;
        var allowed = (card.Pokemon?.Abilities ?? new()).Where(a => a.Usage == AbilityUsage.OnceEachTurn && a.Trigger == null && a.Effects.Count > 0).Select(a => a.Effects[^1]).ToList();
        if (card.Trainer is { Kind: TrainerKind.Supporter or TrainerKind.Item, Effects.Count: > 0, PlayAsPokemon: null } t) allowed.Add(t.Effects[^1]);
        foreach (var e in WalkEffects(CardEffectRoots(card)))
            if (IsEnd(e) && !allowed.Any(a => ReferenceEquals(a, e)))
                throw new InvalidDataException($"Card '{card.Key}': '{e.Type}' ends the turn once a Supporter or Item is played or a once-each-turn Ability is used, so it has to be the LAST top-level effect of its `effects` (not in a coin flip branch, a Reaction, an attack, a passive or triggered Ability, a Tool or a Stadium)");
    }

    private static IEnumerable<EffectData> CardEffectRoots(CardDefinition card)
    {
        var roots = new List<EffectData>();
        if (card.Trainer != null) { roots.AddRange(card.Trainer.Effects); if (card.Trainer.Ability != null) roots.AddRange(card.Trainer.Ability.Effects); if (card.Trainer.EndOfTurn != null) roots.AddRange(card.Trainer.EndOfTurn); }
        if (card.Pokemon != null) { foreach (var a in card.Pokemon.Attacks) roots.AddRange(a.Effects); foreach (var a in card.Pokemon.Abilities) roots.AddRange(a.Effects); }
        if (card.Trainer?.PlayAsPokemon is { } fossil)
        {
            foreach (var attack in fossil.Attacks) roots.AddRange(attack.Effects);
            foreach (var ability in fossil.Abilities) roots.AddRange(ability.Effects);
        }
        return roots;
    }

    private static IEnumerable<EffectData> WalkEffects(IEnumerable<EffectData>? effects) =>
        (effects ?? Enumerable.Empty<EffectData>()).SelectMany(effect => new[] { effect }
            .Concat(WalkEffects(effect.OnHeads)).Concat(WalkEffects(effect.OnTails))
            .Concat(WalkEffects(effect.PerHeads)).Concat(WalkEffects(effect.Then))
            .Concat(WalkEffects(effect.Options?.SelectMany(option => option.Effects))));

    private void ValidateChoose(CardDefinition card)
    {
        bool IsChoose(EffectData effect) => Registries.Effects.TryGet(effect.Type, out var primitive) && primitive.ChoosesOption;
        var allowed = card.Trainer is { Kind: TrainerKind.Supporter or TrainerKind.Item, Effects.Count: > 0, PlayAsPokemon: null } trainer
            && IsChoose(trainer.Effects[^1]) ? trainer.Effects[^1] : null;
        // An attack may end with one too (Dustox: "Choose either Poisoned or Confused"): the last top-level effect of the attack.
        var allowedInMoves = (card.Pokemon?.Attacks ?? new List<AttackDefinition>()).Where(a => a.Effects.Count > 0 && IsChoose(a.Effects[^1])).Select(a => a.Effects[^1]).ToList();
        // So may an Ability the player uses (Unown: "choose either player"). A passive one is read, never run, so nobody is there to choose.
        allowedInMoves.AddRange((card.Pokemon?.Abilities ?? new List<AbilityDefinition>()).Where(a => a.Usage != AbilityUsage.Passive && a.Effects.Count > 0 && IsChoose(a.Effects[^1])).Select(a => a.Effects[^1]));
        foreach (var effect in WalkEffects(CardEffectRoots(card)))
            if (IsChoose(effect) && !ReferenceEquals(effect, allowed) && !allowedInMoves.Any(a => ReferenceEquals(a, effect)))
                throw new InvalidDataException($"Card '{card.Key}': '{effect.Type}' has to be the LAST top-level effect of a Supporter's or an Item's `effects`, or of an attack's or an Ability's `effects` (not in a coin flip branch, a Reaction, a passive Ability, a Tool, a Stadium or another option): the option picked runs when the list is over");
        if (allowed?.Options != null)
            foreach (var inner in WalkEffects(allowed.Options.SelectMany(option => option.Effects)))
                if (inner.Type == "CopySupporter")
                    throw new InvalidDataException($"Card '{card.Key}': an option of Choose cannot hold '{inner.Type}'");
    }

    private static void ValidateReturnToHand(CardDefinition card)
    {
        const string effectType = "ReturnTrainerToHand";
        static IEnumerable<EffectData> ItemBranches(IEnumerable<EffectData>? effects) =>
            (effects ?? Enumerable.Empty<EffectData>()).SelectMany(effect => new[] { effect }
                .Concat(ItemBranches(effect.OnHeads)).Concat(ItemBranches(effect.OnTails)));
        var allowed = new HashSet<EffectData>(ReferenceEqualityComparer.Instance);
        if (card.Trainer is { Kind: TrainerKind.Item, PlayAsPokemon: null } item)
            allowed.UnionWith(ItemBranches(item.Effects).Where(effect => effect.Type == effectType));
        foreach (var effect in WalkEffects(CardEffectRoots(card)))
            if (effect.Type == effectType && !allowed.Contains(effect))
                throw new InvalidDataException($"Card '{card.Key}': 'ReturnTrainerToHand' belongs only in an Item's own `effects` or its coin flip's onHeads / onTails");
    }

    /// <summary>Validates played effects or, for Tools and Stadiums, effects that stand while the card is in play.</summary>
    private void ValidateTrainer(CardDefinition card)
    {
        bool tool = card.Trainer!.Kind == TrainerKind.Tool;
        // A Stadium is the same: playing it just puts it in play, and its `effects` are the STANDING effects it has while it is there (Training Area, Starting Plains, ...).
        bool stadium = card.Trainer.Kind == TrainerKind.Stadium;
        EffectListValidator.ValidateOrThrow(Registries, card.Key, card.Trainer.Effects, passive: tool || stadium);
        if (card.Trainer.PlayCondition is { } playCondition)
        {
            var problems = new List<string>();
            if (card.Trainer.Kind is not (TrainerKind.Supporter or TrainerKind.Item)) problems.Add("`playCondition` is for Supporters and Items");
            if (playCondition.Count == 0) problems.Add("`playCondition` is empty");
            else EffectListValidator.ValidateConditions(Registries, playCondition, "playCondition", problems, allowAttack: false, allowEvent: false);
            if (problems.Count > 0) throw new InvalidDataException($"Card '{card.Key}' has an invalid `playCondition`:\n  " + string.Join("\n  ", problems));
        }
        if (!stadium && (card.Trainer.Ability != null || card.Trainer.EndOfTurn != null)) throw new InvalidDataException($"Card '{card.Key}': `ability` and `endOfTurn` belong on a Stadium");
        if (card.Trainer.Ability is { } sa)
        {
            if (string.IsNullOrEmpty(sa.Id)) throw new InvalidDataException($"Card '{card.Key}': the Stadium's ability needs an `id`");
            if (sa.Usage != null || sa.Trigger != null) throw new InvalidDataException($"Card '{card.Key}': a Stadium's ability is always once each turn for each player; leave out `usage` and `trigger`");
            if (sa.Effects.Count == 0) throw new InvalidDataException($"Card '{card.Key}': the Stadium's ability has no effects");
            EffectListValidator.ValidateOrThrow(Registries, card.Key + "/" + sa.Id, sa.Effects);
        }
        if (card.Trainer.EndOfTurn is { } eot)
        {
            if (eot.Count == 0) throw new InvalidDataException($"Card '{card.Key}': `endOfTurn` is empty");
            EffectListValidator.ValidateOrThrow(Registries, card.Key + "/endOfTurn", eot, noPause: "a Stadium's `endOfTurn` list (it runs between turns)");
        }
        if (!tool && !stadium) return;
        var errors = EffectListValidator.ValidatePassiveEffects(Registries, card.Key, card.Trainer.Effects);
        if (stadium) errors.AddRange(EffectListValidator.ValidateStadiumEffects(Registries, card.Key, card.Trainer.Effects));
        if (errors.Count > 0) throw new InvalidDataException($"Card '{card.Key}' has an invalid {(stadium ? "Stadium" : "Tool")}:\n  " + string.Join("\n  ", errors));
    }

    /// <summary>
    /// "No weakness" is `null` (or the field omitted) - never an empty string - and a cost is a list of Energy types, so an empty cost is `[]`
    /// (a free attack), never `[null]` or `[""]`. A blank string would load and then quietly never match anything: a "free" attack that
    /// still cannot be paid, or a weakness no type triggers. Checked for every Pokemon, including a Trainer's `playAsPokemon`.
    /// </summary>
    /// <summary>A tag must be one of the vocabulary's names and listed once: a misspelt tag would load and then never match, so it is refused here with the allowed names.</summary>
    private void ValidateTags(string key, PokemonDefinition mon)
    {
        if (mon.Tags == null) return;
        var errors = new List<string>();
        var vocabulary = Registries.Tags;
        if (mon.Tags.Count == 0) errors.Add($"{key}: `tags` is empty; omit it for a card with no tags");
        foreach (var tag in mon.Tags)
            if (!vocabulary.IsKnown(tag)) errors.Add($"{key}: unknown tag '{tag}' (the tags in data/vocabulary/tags.json are: {string.Join(", ", vocabulary.Names)}; add it there to prototype a new one)");
        foreach (var dup in mon.Tags.GroupBy(t => t).Where(g => g.Count() > 1)) errors.Add($"{key}: tag '{dup.Key}' is listed twice");
        if (errors.Count > 0) throw new InvalidDataException("Card has invalid tags:\n  " + string.Join("\n  ", errors));
    }

    private static void ValidatePokemonStrings(string key, PokemonDefinition mon)
    {
        var errors = new List<string>();
        if (mon.Weakness != null && string.IsNullOrWhiteSpace(mon.Weakness))
            errors.Add($"{key}: `weakness` is an empty string; use null (or omit it) for a Pokemon with no weakness");
        if (mon.KnockoutPoints is < 1) errors.Add($"{key}: `knockoutPoints` is {mon.KnockoutPoints}; it must be at least 1 (or omitted, for the ruleset's win.pointsPerKnockout)");
        if (mon.Types.Any(string.IsNullOrWhiteSpace)) errors.Add($"{key}: `types` contains a null or empty entry");
        foreach (var attack in mon.Attacks)
            if (attack.Cost.Any(string.IsNullOrWhiteSpace))
                errors.Add($"{key}/{attack.Id}: `cost` contains a null or empty entry; a free attack is `\"cost\": []`");
        if (errors.Count > 0) throw new InvalidDataException("Card has invalid values:\n  " + string.Join("\n  ", errors));
    }

    /// <summary>An alternative cost is a real cost (known Energy types) under a real condition: without either it would never apply, or always.</summary>
    private void ValidateAlternateCosts(string key, AttackDefinition attack)
    {
        if (attack.AlternateCosts == null) return;
        var errors = new List<string>();
        int i = 0;
        foreach (var alt in attack.AlternateCosts)
        {
            var where = $"{key}/{attack.Id}.alternateCosts[{i++}]";
            if (alt.Cost.Any(t => !EnergyTypes.IsKnown(t))) errors.Add($"{where}: `cost` holds an unknown Energy type (known: {string.Join(", ", EnergyTypes.All)})");
            if (alt.Condition.Count == 0) errors.Add($"{where}: an alternative cost needs a `condition` (without one it would always apply: change `cost` instead)");
            else EffectListValidator.ValidateConditions(Registries, alt.Condition, where + ".condition", errors, allowAttack: false, allowEvent: false);
        }
        if (errors.Count > 0) throw new InvalidDataException($"Card '{key}' has an invalid alternate cost:\n  " + string.Join("\n  ", errors));
    }

    private void ValidateAbility(string where, AbilityDefinition ability)
    {
        EffectListValidator.ValidateOrThrow(Registries, where, ability.Effects, passive: ability.Usage == AbilityUsage.Passive);
        var errors = EffectListValidator.ValidateAbility(Registries, where, ability);
        if (errors.Count > 0) throw new InvalidDataException($"Card '{where}' has an invalid ability:\n  " + string.Join("\n  ", errors));
    }

    /// <summary>A Trainer's `playAsPokemon` block is a Pokemon in play: its effects and abilities are validated like any Pokemon's.</summary>
    private void ValidatePlayAsPokemon(CardDefinition card)
    {
        var mon = card.Trainer?.PlayAsPokemon;
        if (mon == null) return;
        if (card.Trainer!.Kind != TrainerKind.Item) throw new InvalidDataException($"Card '{card.Key}': only an item can be played as a Pokemon (kind is '{card.Trainer.Kind.Wire()}')");
        if (mon.Hp <= 0) throw new InvalidDataException($"Card '{card.Key}': playAsPokemon needs a positive `hp`");
        ValidatePokemonStrings(card.Key, mon);
        ValidateTags(card.Key, mon);
        foreach (var attack in mon.Attacks) { EffectListValidator.ValidateOrThrow(Registries, $"{card.Key}/{attack.Id}", attack.Effects, inAttack: true); ValidateAlternateCosts(card.Key, attack); }
        foreach (var ability in mon.Abilities) ValidateAbility($"{card.Key}/{ability.Id}", ability);
    }

    /// <summary>Folders under data/cards that hold cards which are NOT part of the game: cards waiting for review and unfinished ones.</summary>
    public const string ReviewNeededFolder = "review-needed", WorkInProgressFolder = "work-in-progress";

    /// <summary>Which of the not-yet-released folders <see cref="FromDirectory"/> also loads. The default is neither: a real game, the CLI and the decks see released cards only.</summary>
    [Flags] public enum Unreleased { None = 0, ReviewNeeded = 1, WorkInProgress = 2 }

    /// <summary>
    /// Loads every *.json file under a directory (e.g. data/cards/), INCLUDING its subfolders (one per set), as a card set. Ordinal order, so loading is deterministic.
    /// The review-needed and work-in-progress folders (at the top of the directory) are skipped unless asked for: a card under review or unfinished must never
    /// end up in a real game's database by accident. Tests and tools that exercise those cards pass what they need.
    /// </summary>
    public static CardDatabase FromDirectory(string directory, Unreleased include = Unreleased.None) =>
        FromFiles(Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories)
            .Where(p => IsIncluded(Path.GetRelativePath(directory, p), include))
            .OrderBy(p => p, StringComparer.Ordinal), SiblingTagVocabulary(directory));

    /// <summary>data/cards -> data/vocabulary/tags.json: the vocabulary that sits next to a directory of cards, so a new tag is a data change. Null when there is none (the embedded default is used).</summary>
    private static TagVocabulary? SiblingTagVocabulary(string cardsDirectory)
    {
        var parent = Directory.GetParent(Path.GetFullPath(cardsDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))?.FullName;
        var file = parent == null ? null : Path.Combine(parent, "vocabulary", "tags.json");
        return file != null && File.Exists(file) ? TagVocabulary.FromFile(file) : null;
    }

    private static bool IsIncluded(string relativePath, Unreleased include)
    {
        var top = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return top switch
        {
            ReviewNeededFolder => include.HasFlag(Unreleased.ReviewNeeded),
            WorkInProgressFolder => include.HasFlag(Unreleased.WorkInProgress),
            _ => true,
        };
    }

    private void CheckMembers(string raw, string path)
    {
        List<string> problems;
        try { problems = CardMemberCheck.Problems(raw); }
        catch (JsonException) { return; } // not valid JSON: the deserializer below reports it, with its own message
        if (problems.Count == 0) return;
        if (LenientMembers) { Warnings.AddRange(problems.Select(p => $"{path}: {p}")); return; }
        throw new InvalidDataException($"Card set file '{path}' has members the loader does not read, which would be dropped silently:\n  " + string.Join("\n  ", problems));
    }

    public CardDatabase LoadSetFile(string path)
    {
        var raw = File.ReadAllText(path);
        CheckMembers(raw, path);
        CardSetFile setFile;
        try
        {
            setFile = JsonSerializer.Deserialize<CardSetFile>(raw, JsonOptions)
                      ?? throw new InvalidDataException($"Could not parse card set file: {path}");
        }
        catch (JsonException ex)
        {
            throw new JsonException($"Card set file '{path}' is not valid: {ex.Message}", ex);
        }
        try { LoadSet(setFile); }
        catch (InvalidDataException ex) { throw new InvalidDataException($"{ex.Message} (in {path})", ex); }
        return this;
    }

    /// <summary>
    /// Adds every set `source` holds, WITHOUT parsing or validating anything again: the definitions themselves are shared, so this is a copy of the table, not of the cards. For
    /// tests, which build hundreds of worlds from the same real cards. The shared definitions must be treated as read-only; a caller that edits cards loads its own database.
    /// The registries stay this database's own.
    /// </summary>
    internal CardDatabase AddSharedFrom(CardDatabase source)
    {
        _identity = null;
        foreach (var (setId, version) in source._sets)
        {
            if (_sets.TryGetValue(setId, out var loaded) && loaded != version) throw new InvalidDataException($"Card set '{setId}' is loaded twice, as version {loaded} and as version {version}");
            _sets[setId] = version;
        }
        foreach (var (key, card) in source._definitions)
        {
            if (_definitions.TryGetValue(key, out var existing) && !ReferenceEquals(existing, card)) throw new InvalidDataException($"Duplicate card key '{key}'");
            _definitions[key] = card;
        }
        return this;
    }

    public CardDatabase LoadSet(CardSetFile setFile)
    {
        _identity = null; // the content is about to change
        if (_sets.TryGetValue(setFile.SetId, out var loaded) && loaded != setFile.SetVersion)
            throw new InvalidDataException($"Card set '{setFile.SetId}' is loaded twice, as version {loaded} and as version {setFile.SetVersion}");
        _sets[setFile.SetId] = setFile.SetVersion;
        bool prepared = _prepared.TryRemove(setFile, out _);
        foreach (var card in setFile.Cards)
        {
            if (!prepared) PrepareCard(setFile, card);
            // Two cards with one key would silently replace each other (a copy-pasted id): whichever loaded last would win and the other would vanish.
            if (_definitions.TryGetValue(card.Key, out var existing) && !ReferenceEquals(existing, card))
                throw new InvalidDataException($"Duplicate card key '{card.Key}': '{existing.Name}' and '{card.Name}' share the same set and id");
            _definitions[card.Key] = card;
            _standingChannels.Clear();
        }
        return this;
    }

    /// <summary>
    /// Does the per-card half of <see cref="LoadSet"/> ahead of it: stamps each card with its set, expands its effects and validates its targeting, throwing what
    /// <see cref="LoadSet"/> would. It touches only the set's own cards and reads the registries, so several sets can be prepared at once on worker threads (a
    /// loader parses and prepares its files in parallel); the set must then be handed to <see cref="LoadSet"/>, unchanged, which adds it without repeating the work.
    /// </summary>
    internal void PrepareSet(CardSetFile setFile)
    {
        foreach (var card in setFile.Cards) PrepareCard(setFile, card);
        _prepared[setFile] = 0;
    }

    private void PrepareCard(CardSetFile setFile, CardDefinition card)
    {
        card.SetId = setFile.SetId;
        card.SetVersion = setFile.SetVersion;
        ExpandMoveAllEnergy(card);
        ValidateTargeting(card);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<CardSetFile, byte> _prepared = new(ReferenceEqualityComparer.Instance);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ulong> _standingChannels = new();
    private int _standingVersion = -1;
    private readonly object _standingGate = new();

    /// <summary>
    /// Which passive modifier channels the card `key` can ever feed, one bit per <see cref="ModifierChannel"/>: the passive abilities of a Pokemon and the effects of a Tool. Read on every
    /// board scan (<c>Modifiers.PassiveSources</c> runs ~30 times per decision), so a card that feeds no channel at all - most of them - is skipped without being opened. A pure function
    /// of the card and the registered primitives, so it is cached and the cache is dropped when a card is (re)loaded or a primitive registered or replaced.
    /// </summary>
    internal ulong StandingChannels(string key)
    {
        int version = Registries.Effects.Version;
        if (Volatile.Read(ref _standingVersion) != version)
            lock (_standingGate) if (_standingVersion != version) { _standingChannels.Clear(); Volatile.Write(ref _standingVersion, version); }
        if (_standingChannels.TryGetValue(key, out var cached)) return cached;
        ulong mask = 0;
        var def = Get(key);
        void Add(IEnumerable<EffectData>? effects)
        {
            foreach (var e in effects ?? Enumerable.Empty<EffectData>())
                if (Registries.Effects.TryGet(e.Type, out var primitive) && primitive.PassiveChannel?.Invoke(e) is { } channel) mask |= 1UL << (int)channel;
        }
        foreach (var ability in def.InPlayPokemon?.Abilities ?? new()) if (ability.Usage == AbilityUsage.Passive) Add(ability.Effects);
        Add(def.Trainer?.Effects);
        return _standingChannels[key] = mask;
    }

    /// <summary>
    /// The names a card may be evolved from while it is in play: its own, and those of its EvolvesAs effects (Eevee ex: "Eevee"). What the CARD says, whatever the board does to the Ability:
    /// for picking candidates and judging decks. Whether a play is legal is <see cref="Effects.Modifiers.CanEvolveFrom"/>'s to say.
    /// </summary>
    public IEnumerable<string> NamesEvolvedFrom(string key)
    {
        var def = Get(key);
        yield return def.Name;
        if ((StandingChannels(key) & (1UL << (int)Effects.ModifierChannel.EvolvesAs)) == 0) yield break;
        foreach (var effect in def.InPlayPokemon!.Abilities.Where(a => a.Usage == AbilityUsage.Passive).SelectMany(a => a.Effects))
            if (effect is { Type: "EvolvesAs", Card: { } name }) yield return name;
    }

    /// <summary>How many Pokemon Tools the card's own ToolSlots Ability lets it hold (Revavroom: 2), 0 without one. What the CARD says: whether another Tool fits right now is <see cref="Effects.Modifiers.ToolCapacity"/>'s to say.</summary>
    internal int PrintedToolSlots(string key) => (StandingChannels(key) & (1UL << (int)Effects.ModifierChannel.ToolSlots)) == 0 ? 0
        : Get(key).InPlayPokemon!.Abilities.Where(a => a.Usage == AbilityUsage.Passive).SelectMany(a => a.Effects).Where(e => e.Type == "ToolSlots").Max(e => (int)(e.Amount?.Number ?? 0));

    public CardDefinition Get(string key)
    {
        if (!_definitions.TryGetValue(key, out var def))
            throw new KeyNotFoundException($"Unknown card definition: {key}");
        return def;
    }

    public bool Has(string key) => _definitions.ContainsKey(key);

    public IEnumerable<CardDefinition> FindByName(string name) =>
        _definitions.Values.Where(d => d.Name == name);

    public IReadOnlyCollection<CardDefinition> All() => _definitions.Values;

    /// <summary>
    /// What this database IS, for saves: an id naming its sets ("a1@3,a2@1": which sets, at which versions) and a SHA-256 of every definition's content in key
    /// order. A game saved against one database can only be continued against one with the same hash - a card whose HP, attack or effect changed would otherwise
    /// load "fine" and play differently from the game that was saved. Computed on demand, cached until the next set is loaded.
    /// </summary>
    public ContentIdentity Identity => Volatile.Read(ref _identity) ?? (_identity = ComputeIdentity());

    /// <summary>The identity worked out afresh, whatever is cached: for a check that the cards were not changed behind the cache's back.</summary>
    internal ContentIdentity ComputeIdentity() => new(
        string.Join(",", _sets.Select(kv => $"{kv.Key}@{kv.Value}")),
        ContentHash.OfJson(_definitions.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToList()));
}
