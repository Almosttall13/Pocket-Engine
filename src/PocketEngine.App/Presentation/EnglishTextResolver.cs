using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PocketEngine.App.Presentation;

public sealed record EnglishTemplate(string Pattern, FrozenDictionary<string, Type> Arguments);

/// <summary>
/// Words a <see cref="MessageRef"/> in the culture's language. The English templates below declare every key and its arguments; another language's catalog
/// (<see cref="MessageCatalog"/>: data/locales/messages.&lt;language&gt;.json) words the same keys with the same placeholders, and any key it lacks is said in English.
/// Energy types, Special Conditions, win reasons and entity kinds are named from the catalog's `names`; card, attack and Ability names come with the message
/// (<see cref="LocalizedNameArgument"/>). An English culture, or one with no catalog, reads exactly as before.
/// </summary>
public sealed partial class EnglishTextResolver
{
    public CultureInfo Culture { get; }
    private readonly MessageCatalog? _catalog;
    /// <summary>The two-letter language messages are worded in: the catalog's, else "en".</summary>
    public string Language => _catalog?.Language ?? "en";
    public EnglishTextResolver(CultureInfo culture)
    {
        Culture = CultureInfo.ReadOnly((CultureInfo)culture.Clone());
        _catalog = MessageCatalog.For(Culture.TwoLetterISOLanguageName);
    }
    public static IReadOnlyDictionary<string, EnglishTemplate> Templates { get; } = CreateTemplates();

    public string Resolve(MessageRef message)
    {
        if (!Templates.TryGetValue(message.Key, out var template)) throw new InvalidDataException($"Unknown message key: {message.Key}");
        if (message.Arguments.IsDefault || message.Arguments.Any(a => a == null)
            || message.Arguments.Select(a => a.Name).Distinct(StringComparer.Ordinal).Count() != message.Arguments.Length)
            throw new InvalidDataException($"Invalid message argument list: {message.Key}");
        var arguments = message.Arguments.ToDictionary(a => a.Name, StringComparer.Ordinal);
        if (arguments.Count != template.Arguments.Count || template.Arguments.Any(pair =>
                !arguments.TryGetValue(pair.Key, out var value) || !Fits(value, pair.Value)))
            throw new InvalidDataException($"Arguments do not match message template: {message.Key}");
        string pattern = _catalog?.Messages.GetValueOrDefault(message.Key) ?? template.Pattern;
        return Placeholder().Replace(pattern, match => arguments[match.Groups[1].Value] switch
        {
            TextArgument text => text.Value,
            LocalizedNameArgument name => LocalizedName(name.Locales, name.Text),
            NumberArgument number => number.Value.ToString(Culture),
            EnergyArgument energy => energy.Value is { } type ? EnergyName(type) : "",
            StatusArgument status => status.Value is { } condition ? Named("status." + condition, condition.ToString()) : "",
            ReasonArgument reason => Named("reason." + reason.Value, reason.Value.ToString()),
            NestedMessageArgument nested => Resolve(nested.Value),
            MessageListArgument list => string.Join(list.Style switch
                { MessageListStyle.Comma => ", ", MessageListStyle.Bullets => "  •  ", MessageListStyle.Paragraphs => "\r\n\r\n", _ => throw new InvalidDataException("Unknown message list style") },
                list.Values.Select(Resolve)),
            StandingEffectArgument effect => $"{effect.Label}{(effect.Amount is int amount ? " " + amount.ToString("+#;-#;0", Culture) : "")}" +
                (effect.Detail == null ? "" : Text("effect.detail", new TextArgument("detail", effect.Detail))) +
                (effect.Turn is int turn ? Text("effect.turn", new NumberArgument("turn", turn)) : "") +
                (effect.Conditional ? Text("effect.conditional") : ""),
            _ => throw new InvalidDataException("Unsupported message argument"),
        });
    }
    /// <summary>A card name may stand where a template declares text.</summary>
    private static bool Fits(MessageArgument value, Type declared) =>
        value.GetType() == declared || (declared == typeof(TextArgument) && value is LocalizedNameArgument);
    public string Text(string key, params MessageArgument[] arguments) => Resolve(new(key, [.. arguments]));

    /// <summary>An Energy type in this language ("Planta"); English is the type's own name.</summary>
    public string EnergyName(PocketEngine.Presentation.EnergyType type) => Named("energy." + type, type.ToString());
    /// <summary>A word from the catalog's `names` (energy.Grass, status.Asleep, reason.Points, kind.pokemon, list.or), else <paramref name="english"/>.</summary>
    public string Named(string key, string english) => _catalog?.Names.GetValueOrDefault(key) ?? english;
    /// <summary>A locale map's entry for this language, else the catalog's wording of its English, else its English, else <paramref name="fallback"/>.</summary>
    public string LocalizedName(IReadOnlyDictionary<string, string>? locales, string fallback)
    {
        if (locales != null)
        {
            if (locales.TryGetValue(Language, out var localized) && !string.IsNullOrWhiteSpace(localized)) return localized;
            if (locales.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english)) return _catalog?.Texts.GetValueOrDefault(english) ?? english;
        }
        return fallback;
    }
    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]*)\}", RegexOptions.CultureInvariant)]
    internal static partial Regex Placeholder();

    private static FrozenDictionary<string, EnglishTemplate> CreateTemplates()
    {
        var templates = new Dictionary<string, EnglishTemplate>(StringComparer.Ordinal);
        void Add(string key, string pattern, params (string Name, Type Type)[] args)
        {
            var declared = args.ToFrozenDictionary(a => a.Name, a => a.Type, StringComparer.Ordinal);
            if (!Placeholder().Matches(pattern).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal).SetEquals(declared.Keys))
                throw new InvalidDataException($"Invalid English template declaration: {key}");
            templates.Add(key, new(pattern, declared));
        }
        var T = typeof(TextArgument); var N = typeof(NumberArgument); var E = typeof(EnergyArgument); var S = typeof(StatusArgument);
        Add("empty", "");
        Add("content.text", "{text}", ("text", T));
        Add("controller.initial", "Choose a play mode and two decks.");
        Add("controller.busy", "Another command is in progress. Wait for it to finish, then try again.");
        Add("controller.unavailable", "The match is closing; this command is unavailable.");
        Add("controller.preparing", "Preparing new match…"); Add("controller.saving", "Saving match…");
        Add("controller.saved", "Match saved."); Add("controller.checking", "Checking match file…");
        Add("controller.resumed", "Match resumed."); Add("controller.verifying", "Verifying recording…");
        Add("controller.cleanup.pending", "The previous match is still closing. Try again when cleanup finishes.");
        Add("controller.replay", "Preparing replay…"); Add("controller.closing", "Closing match…");
        Add("controller.advancing", "Advancing match…");
        Add("controller.stale.current", "This decision is no longer available. Use the current decision.");
        Add("controller.stale", "This decision is no longer available.");
        Add("session.stale", "This decision is no longer available for this seat.");
        Add("session.foreign", "The response belongs to a different seat.");
        Add("session.refused", "The engine refused the response.");
        Add("session.concede.seat", "Only a player's own seat can concede, and an AI seat never does.");
        Add("session.concede.refused", "The match is over; there is nothing to concede.");
        Add("session.concede.unavailable", "This match cannot be conceded from here.");
        Add("session.offer.unknown", "This action is not among the offers for the current decision.");
        Add("session.incomplete", "Complete the response before submitting it.");
        Add("response.required", "Complete the answer before submitting it.");
        Add("response.validation.unavailable", "This session cannot validate this response. You can still inspect the match.");
        Add("interaction.stale", "This decision is no longer current.");
        Add("interaction.busy", "A command is in progress. Wait for it to finish.");
        Add("interaction.validate", "Wait for response validation or complete your answer.");
        Add("interaction.refused", "The response was refused. Your draft has been kept.");
        Add("interaction.no-offer", "There is no offered action for that target.");
        Add("interaction.ambiguous", "Several actions match. Choose the action you want.");
        Add("response.active.required", "Choose an Active Pokémon.");
        Add("response.field.incomplete", "Incomplete answer: {reason}", ("reason", typeof(NestedMessageArgument)));
        Add("response.field.illegal", "Invalid answer: {reason}", ("reason", typeof(NestedMessageArgument)));
        Add("response.bench.required", "Choose your Bench, or leave it empty.");
        Add("response.energy.required", "Choose an Energy type.");
        Add("response.bounds", "Choose between {minimum} and {maximum}; {actual} selected.", ("minimum", N), ("maximum", N), ("actual", N));
        Add("response.allocation.remaining", "Allocate {expected} units; {actual} allocated.", ("expected", N), ("actual", N));
        Add("response.allocation.invalid", "The allocation is invalid. Check each target and Energy type.");
        Add("response.bench.limit", "The Bench holds at most {maximum}; {actual} selected.", ("maximum", N), ("actual", N));
        Add("response.context", "This answer belongs to a different choice.");
        Add("response.viewer", "This answer is not available for this seat.");
        Add("response.selection", "The selection is not valid for this request.");
        Add("response.option", "Choose one of the offered options.");
        Add("response.duplicate", "Each card or option can only be selected once.");
        Add("response.card", "Choose a card from your hand.");
        Add("response.basic.required", "Choose a Basic Pokémon.");
        Add("response.illegal.general", "The engine refused this response. Review your selection.");
        Add("failure.closed", "This match is closed. Start a new match or open a saved match.");
        Add("failure.request", "This request is unavailable. Refresh the current view and try again.");
        Add("deck.invalid", "Could not use '{deck}'. {reason}", ("deck", T), ("reason", T));
        Add("failure.engine", "The match stopped after a game error. You can inspect this view, start a new match, or open a saved match.");
        Add("failure.agent", "The AI decision did not finish. Retry the decision or save the match.");
        Add("failure.cancelled", "The AI decision was cancelled before submission. Retry the decision or save the match.");
        Add("failure.timeout", "The AI decision timed out before submission. Retry the decision or save the match.");
        Add("failure.infrastructure", "The operation could not finish safely. Start a new match or open a saved match.");
        Add("failure.persistence", "The match could not be captured. Live play is unchanged. Try saving again or choose another location.");
        Add("failure.projection", "The display could not be refreshed. Gameplay input is paused. Retry the view or save the match.");
        Add("failure.resources", "The display could not be refreshed because resources are unavailable. Gameplay input is paused. You can try saving the match or opening another one.");
        Add("failure.read", "The current view could not be read. Gameplay input is paused. Retry the view or save the match.");
        Add("failure.prepare", "Could not prepare the next decision for another match. Your current match is unchanged. Choose another deck or file.");
        Add("recovery.continue", "The view is refreshed. Continue to the next decision.");
        Add("failure.operation", "{operation}: {reason}", ("operation", typeof(NestedMessageArgument)), ("reason", typeof(NestedMessageArgument)));
        Add("file.version.missing", "The local match file has no valid format version.");
        Add("file.json", "The local match file contains invalid JSON or fields. {error}", ("error", T));
        Add("file.seats", "A local match needs two valid seat controllers.");
        Add("file.recording.missing", "The match file is missing its recording.");
        Add("file.search", "The local match has an invalid search setting ({setting}).", ("setting", T));
        Add("file.opening", "A local match must be recorded from the opening of a standard two-player game.");
        Add("file.version.unsupported", "Unsupported local match format version {version}. This client reads version {current}.", ("version", N), ("current", N));
        Add("controller.stopped", "The match stopped while {operation}. Start a new match or resume a saved match.", ("operation", typeof(NestedMessageArgument)));
        Add("operation.reveal", "revealing the next seat"); Add("operation.apply", "applying a response"); Add("operation.concede", "conceding the match");
        Add("operation.advance", "advancing the match or running an AI decision");
        Add("controller.start.failed", "Could not start a match with '{first}' and '{second}'. {error}", ("first", T), ("second", T), ("error", T));
        Add("controller.save.failed", "Could not save '{file}'. Choose a writable location and try again.", ("file", T));
        Add("file.open.failed", "Could not open '{file}'. {reason}", ("file", T), ("reason", typeof(NestedMessageArgument)));
        Add("file.prepare.failed", "Could not prepare the next decision. Try another save or start a new match.");
        Add("file.incompatible", "Use the engine, rules, and card data that recorded this match. {differences}", ("differences", T));
        Add("file.diverged", "The recording diverged after {count} verified actions. Try another copy of the match file.", ("count", N));
        Add("file.invalid", "The match file or recording has invalid JSON or fields. Try another copy of the file.");
        Add("file.unreadable", "Check that the file exists and can be read, then try again.");
        Add("file.reconstruction", "The match could not be reconstructed. Try another copy of the file.");
        Add("decision.opening", "Choose your Active and up to {limit} on the Bench.", ("limit", N));
        Add("decision.answer", "Choose an answer."); Add("decision.action", "Select an action to play.");
        Add("turn-limit.FIRST_TURN_NO_ENERGY", "No Energy this turn.");
        Add("turn-limit.FIRST_TURN_NO_DRAW", "No draw this turn.");
        Add("turn-limit.FIRST_TURN_NO_ATTACK", "No attacking this turn.");
        Add("turn-limit.FIRST_TURN_NO_EVOLVE", "No evolving this turn.");
        Add("unavailable.NOT_ENOUGH_ENERGY", "Not enough Energy attached.");
        Add("unavailable.FIRST_TURN_NO_ATTACK", "The player going first can't attack on the first turn.");
        Add("unavailable.ASLEEP_OR_PARALYZED", "Your Active Pokémon is Asleep or Paralyzed.");
        Add("unavailable.ALREADY_RETREATED", "You already retreated this turn.");
        Add("unavailable.RETREAT_COST", "Not enough Energy attached to pay the Retreat Cost.");
        Add("unavailable.RETREAT_NO_BENCH", "You have no Benched Pokémon to switch in.");
        Add("unavailable.CANNOT_RETREAT", "This Pokémon can't retreat.");
        Add("unavailable.ABILITY_USED", "Already used this turn.");
        Add("unavailable.CONDITION_NOT_MET", "Its condition isn't met right now.");
        Add("unavailable.DENIED", "An effect prevents this right now.");
        Add("unavailable.NO_VALID_TARGET", "There is nothing it can target right now.");
        Add("unavailable.other", "{reason}", ("reason", T));
        Add("choice.yes", "Yes"); Add("choice.no", "No"); Add("cost.free", "Free");
        Add("choice.source", "{card} · {move}", ("card", T), ("move", T));
        Add("choice.attack.source", "{attack} · {card}", ("attack", T), ("card", T));
        Add("action.target", "{action} → {target}", ("action", typeof(NestedMessageArgument)), ("target", T));
        Add("action.bench", "Bench {card}", ("card", T));
        Add("action.bench.slot", "Bench {card} in slot {slot}", ("card", T), ("slot", N));
        Add("action.evolve", "Evolve {target} into {card}", ("target", T), ("card", T));
        Add("action.attach", "Attach {energy} Energy to {target}", ("energy", T), ("target", T));
        Add("action.play", "Play {card}", ("card", T));
        Add("action.retreat", "Retreat to {target} · discard {cost}", ("target", T), ("cost", T));
        Add("action.attack", "Attack with {attack}", ("attack", T));
        Add("action.ability", "Use {ability} · {card}", ("ability", T), ("card", T)); Add("action.end", "End turn");
        Add("candidate.assign", "{energy} Energy to {target}", ("energy", T), ("target", T));
        Add("candidate.discard", "{energy} Energy from {player}'s discard", ("energy", T), ("player", T));
        Add("candidate.attached", "{energy} Energy on {target}", ("energy", T), ("target", T));
        Add("candidate.tool", "{tool} on {target}", ("tool", T), ("target", T));
        Add("card.active", "{card} ({player} Active)", ("card", T), ("player", T));
        Add("card.bench", "{card} ({player} Bench {slot})", ("card", T), ("player", T), ("slot", N));
        Add("card.printed", "{stage}  •  {types}  •  Printed HP {hp}  •  Retreat {cost}", ("stage", T), ("types", T), ("hp", N), ("cost", N));
        Add("card.evolves", "Evolves from {card}", ("card", T));
        Add("card.hp", "HP {remaining}/{max}  •  {damage} damage", ("remaining", N), ("max", N), ("damage", N));
        Add("card.energy.status", "Energy: {energy}  •  Status: {status}", ("energy", T), ("status", T));
        Add("card.tools.under", "Tools: {tools}  •  Under: {under}", ("tools", T), ("under", T));
        Add("card.tool", "Tool — {card}: {text}", ("card", T), ("text", T));
        Add("card.ability", "Ability — {ability}\r\n{text}", ("ability", T), ("text", T));
        Add("card.attack", "{attack}  •  Energy: {energy}  •  {damage} damage\r\n{text}", ("attack", T), ("energy", T), ("damage", T), ("text", T));
        Add("effect", "{effect}", ("effect", typeof(StandingEffectArgument)));
        Add("card.description", "{paragraphs}", ("paragraphs", typeof(MessageListArgument)));
        Add("history.recent", "{events}", ("events", typeof(MessageListArgument)));
        Add("card.unknown", "a Pokémon"); Add("card.tool.unknown", "Tool");
        Add("effect.detail", " · {detail}", ("detail", T)); Add("effect.turn", " · turn {turn}", ("turn", N)); Add("effect.conditional", " · conditional");
        Add("history.started", "Match started. {player} goes first.", ("player", T));
        Add("history.mulligan", "{player} had no Basic Pokémon and drew a new opening hand.", ("player", T));
        Add("history.setup", "{player} placed an opening board.", ("player", T)); Add("history.revealed", "Opening boards revealed.");
        Add("history.turn", "Turn {turn} — {player}", ("turn", N), ("player", T)); Add("history.end", "{player} ended their turn.", ("player", T));
        Add("history.draw.result", "Draw ({reason}).", ("reason", typeof(ReasonArgument))); Add("history.win", "{player} wins ({reason}).", ("player", T), ("reason", typeof(ReasonArgument)));
        Add("history.point", "{player} now has {points} point(s).", ("player", T), ("points", N));
        Add("history.draw.card", "{player} drew {card}.", ("player", T), ("card", T)); Add("history.draw", "{player} drew a card.", ("player", T));
        Add("history.trainer", "{player} played {card}.", ("player", T), ("card", T));
        Add("history.played", "{player} put {card} into play.", ("player", T), ("card", T));
        Add("history.evolved", "{player} evolved {from} into {card}.", ("player", T), ("from", T), ("card", T));
        Add("history.devolved", "{from} devolved into {card}.", ("from", T), ("card", T));
        Add("history.retreated", "{player} retreated to {card}.", ("player", T), ("card", T));
        Add("history.switched", "{from} switched with {card}.", ("from", T), ("card", T));
        Add("history.promoted", "{player} promoted {card}.", ("player", T), ("card", T)); Add("history.knockout", "{card} was Knocked Out.", ("card", T));
        Add("history.tool", "{player} attached {tool} to {card}.", ("player", T), ("tool", T), ("card", T));
        Add("history.energy", "{player} attached {energy} Energy to {card}.", ("player", T), ("energy", E), ("card", T));
        Add("history.energy.moved", "{player} moved {count} {energy} Energy to {card}.", ("player", T), ("count", N), ("energy", E), ("card", T));
        Add("history.energy.discarded", "{card} lost {count} {energy} Energy.", ("card", T), ("count", N), ("energy", E));
        // The same lines when the Energy were of several types (a random or "all" pick): no type to name.
        Add("history.energy.moved.mixed", "{player} moved {count} Energy to {card}.", ("player", T), ("count", N), ("card", T));
        Add("history.energy.discarded.mixed", "{card} lost {count} Energy.", ("card", T), ("count", N));
        Add("history.ability", "{player} used an Ability on {card}.", ("player", T), ("card", T)); Add("history.stadium", "{player} used the Stadium Ability.", ("player", T));
        Add("history.attack", "{player} used {attack}.", ("player", T), ("attack", T));
        Add("history.coin", "{player} flipped {heads} heads and {tails} tails.", ("player", T), ("heads", N), ("tails", N));
        Add("history.damage", "{card} took {amount} damage.", ("card", T), ("amount", N));
        Add("history.damage.weakness", "{card} took {amount} damage (including {bonus} from Weakness).", ("card", T), ("amount", N), ("bonus", N));
        Add("history.damage.recoil", "{card} took {amount} recoil damage.", ("card", T), ("amount", N));
        Add("history.damage.poison", "{card} took {amount} damage from Poison.", ("card", T), ("amount", N));
        Add("history.damage.burn", "{card} took {amount} damage from Burn.", ("card", T), ("amount", N));
        Add("history.damage.ability", "{card} took {amount} damage from an Ability.", ("card", T), ("amount", N));
        Add("history.damage.trainer", "{card} took {amount} damage from a Trainer card.", ("card", T), ("amount", N));
        Add("history.damage.reaction", "{card} took {amount} damage from a reaction.", ("card", T), ("amount", N)); Add("history.healed", "{card} healed {amount} damage.", ("card", T), ("amount", N));
        Add("history.status", "{card} became {status}.", ("card", T), ("status", S)); Add("history.recovered", "{card} recovered from {status}.", ("card", T), ("status", S));
        Add("history.status.removed", "{card} recovered from a Special Condition.", ("card", T)); Add("history.choice", "{player} was asked to choose.", ("player", T));
        // What the match log says of the rest (Milestone 6 G2).
        Add("history.created.card", "{player} added {card} to their hand.", ("player", T), ("card", T));
        Add("history.created", "{player} added a new card to their hand.", ("player", T));
        Add("history.draw.empty", "{player} couldn't draw: their deck is empty.", ("player", T));
        Add("history.draw.full", "{player} couldn't draw: their hand is full.", ("player", T));
        Add("history.draw.full.discarded", "{player}'s hand is full, so {card} was discarded.", ("player", T), ("card", T));
        Add("history.shuffled", "{player} shuffled their deck.", ("player", T));
        Add("history.shuffled.hand", "{player} shuffled their hand of {count} card(s) into their deck.", ("player", T), ("count", N));
        Add("history.shuffled.in", "{player} put {count} card(s) back into their deck.", ("player", T), ("count", N));
        Add("history.shuffled.in.cards", "{player} put {cards} back into their deck.", ("player", T), ("cards", typeof(MessageListArgument)));
        Add("history.taken", "{player} took {card} from {owner}'s discard pile.", ("player", T), ("owner", T), ("card", T));
        Add("history.found", "{player} found {count} card(s).", ("player", T), ("count", N));
        Add("history.found.cards", "{player} found {cards}.", ("player", T), ("cards", typeof(MessageListArgument)));
        Add("history.found.none", "{player} found no cards.", ("player", T));
        Add("history.looked.hand", "{player} looked at {owner}'s hand of {count} card(s).", ("player", T), ("owner", T), ("count", N));
        Add("history.looked.hand.some", "{player} looked at {count} card(s) from {owner}'s hand.", ("player", T), ("owner", T), ("count", N));
        Add("history.looked.hand.some.cards", "{player} looked at cards from {owner}'s hand: {cards}.", ("player", T), ("owner", T), ("cards", typeof(MessageListArgument)));
        Add("history.looked.hand.cards", "{player} looked at {owner}'s hand: {cards}.", ("player", T), ("owner", T), ("cards", typeof(MessageListArgument)));
        Add("history.looked.deck", "{player} looked at the top {count} card(s) of {owner}'s deck.", ("player", T), ("owner", T), ("count", N));
        Add("history.looked.deck.cards", "{player} looked at the top of {owner}'s deck: {cards}.", ("player", T), ("owner", T), ("cards", typeof(MessageListArgument)));
        Add("history.looked.deck.own", "{player} looked at the top {count} card(s) of their deck.", ("player", T), ("count", N));
        Add("history.looked.deck.own.cards", "{player} looked at the top of their deck: {cards}.", ("player", T), ("cards", typeof(MessageListArgument)));
        Add("history.showed.hand", "{player} revealed {count} card(s) from their hand.", ("player", T), ("count", N));
        Add("history.showed.hand.cards", "{player} revealed cards from their hand: {cards}.", ("player", T), ("cards", typeof(MessageListArgument)));
        Add("history.showed.deck", "{player} revealed {count} card(s) from their deck.", ("player", T), ("count", N));
        Add("history.showed.deck.cards", "{player} revealed cards from their deck: {cards}.", ("player", T), ("cards", typeof(MessageListArgument)));
        Add("history.discarded", "{player} discarded {count} card(s).", ("player", T), ("count", N));
        Add("history.discarded.both", "{count} card(s) were discarded.", ("count", N));
        Add("history.discarded.pokemon", "{player} discarded {card} from play.", ("player", T), ("card", T));
        Add("history.returned.hand", "{card} went back to {player}'s hand.", ("player", T), ("card", T));
        Add("history.returned.deck", "{card} went back into {player}'s deck.", ("player", T), ("card", T));
        Add("history.returned.tools", "{player} took {count} Pokémon Tool(s) back into their hand.", ("player", T), ("count", N));
        Add("history.stadium.replaced", "{card} was discarded: another Stadium replaced it.", ("card", T));
        Add("history.stadium.effect.card", "{card}'s effect took place.", ("card", T));
        Add("history.stadium.effect", "The Stadium's effect took place.");
        Add("history.copied.supporter", "{player} used the effect of {card}, from {owner}'s cards.", ("player", T), ("owner", T), ("card", T));
        Add("history.copied.attack", "{player} used {card}'s {attack} as this attack.", ("player", T), ("attack", T), ("card", T));
        Add("history.mode", "{player} chose: {option}", ("player", T), ("option", T));
        Add("history.mode.other", "{player} chose one of the effects.", ("player", T));
        Add("history.confusion.heads", "{player} flipped heads for Confusion, so the attack goes ahead.", ("player", T));
        Add("history.confusion.tails", "{player} flipped tails for Confusion.", ("player", T));
        Add("history.recovery.heads", "{player} flipped heads for {card}, which was {status}.", ("player", T), ("card", T), ("status", S));
        Add("history.recovery.tails", "{player} flipped tails for {card}, which is still {status}.", ("player", T), ("card", T), ("status", S));
        Add("history.recovery", "{player} flipped {heads} heads and {tails} tails for {card}, which was {status}.", ("player", T), ("card", T), ("status", S), ("heads", N), ("tails", N));
        Add("history.failed.confusion", "{player}'s attack failed because of Confusion.", ("player", T));
        Add("history.gate.heads", "{player} flipped heads, so the attack goes ahead.", ("player", T));
        Add("history.gate.tails", "{player} flipped tails for the attack.", ("player", T));
        Add("history.failed", "{player}'s attack didn't happen.", ("player", T));
        Add("history.coin.next", "{player}'s next coin flip will be heads.", ("player", T));
        Add("history.coin.again", "{player} used {card}'s effect to flip the coins again.", ("player", T), ("card", T));
        Add("history.damage.changed", "An effect changed the damage to {card} from {before} to {after}.", ("card", T), ("before", N), ("after", N));
        Add("history.damage.moved", "{amount} damage moved from {from} to {card}.", ("amount", N), ("from", T), ("card", T));
        Add("history.hp.set", "{card}'s remaining HP went from {before} to {after}.", ("card", T), ("before", N), ("after", N));
        Add("history.knockout.avoided", "{card} wasn't Knocked Out and has {hp} HP left.", ("card", T), ("hp", N));
        Add("history.knockout.points", "{card} is worth {after} point(s) instead of {before}.", ("card", T), ("before", N), ("after", N));
        Add("history.energy.changed", "A {from} Energy on {card} became {to} Energy.", ("card", T), ("from", E), ("to", E));
        Add("history.energy.rerolled", "{player}'s Energy Zone changed its {from} Energy to {to} Energy.", ("player", T), ("from", E), ("to", E));
        Add("history.energy.rerolled.none", "{player}'s Energy Zone discarded its {energy} Energy.", ("player", T), ("energy", E));
        Add("history.energy.next", "{player}'s next Energy will be {energy} Energy.", ("player", T), ("energy", E));
        Add("history.effects.ended", "The effects on {card} ended.", ("card", T));
        Add("history.effects.prevented", "An effect on {card} was prevented.", ("card", T));
        Add("history.denial", "New effect on {who}: {denial}.", ("who", T), ("denial", typeof(NestedMessageArgument)));
        Add("history.denied", "{card} didn't get the Energy: an effect prevents it.", ("card", T));
        Add("history.reaction", "An effect on {card} was triggered.", ("card", T));
        Add("history.spot", "{player} put an effect on {owner}'s {spot}.", ("player", T), ("owner", T), ("spot", typeof(NestedMessageArgument)));
        Add("history.spot.effect", "The effect on {owner}'s {spot} was triggered on {card}.", ("owner", T), ("spot", typeof(NestedMessageArgument)), ("card", T));
        Add("history.spot.effect.empty", "The effect on {owner}'s {spot} did nothing: the spot is empty.", ("owner", T), ("spot", typeof(NestedMessageArgument)));
        Add("spot.active", "Active Spot");
        Add("spot.bench", "Bench spot {number}", ("number", N));
        Add("denial.attack", "attacks may be blocked");
        Add("denial.retreat", "no retreating");
        Add("denial.abilities", "no Abilities");
        Add("denial.evolve", "no evolving");
        Add("denial.attachEnergyFromZone", "no Energy from the Energy Zone");
        Add("denial.supporter", "no Supporter cards");
        Add("denial.item", "no Item cards");
        Add("denial.tool", "no Pokémon Tool cards");
        Add("denial.stadium", "no Stadium cards");
        Add("denial.specialCondition", "no new Special Conditions");
        Add("denial.healing", "no healing");
        Add("denial.weakness", "no Weakness");
        Add("denial.other", "some actions are blocked");
        Add("reveal.hand", "{player}'s hand", ("player", T));
        Add("reveal.hand.own", "Your hand was shown");
        Add("reveal.hand.cards", "Cards revealed from {player}'s hand", ("player", T));
        Add("reveal.deck", "Cards revealed from {player}'s deck", ("player", T));
        Add("reveal.deck.top", "Top of {player}'s deck", ("player", T));
        Add("reveal.deck.top.own", "Top of your deck");
        var E2 = typeof(EnergyArgument);
        // Choice prompts the engine raises (PendingChoice.PromptMessage), worded as the engine's own English prompt.
        Add("prompt.pokemon.own", "Choose one of your own Pokemon"); Add("prompt.pokemon.opponent", "Choose one of your opponent's Pokemon");
        Add("prompt.pokemon.own.typed", "Choose one of your own Pokemon ({type}-type)", ("type", E2));
        Add("prompt.pokemon.opponent.typed", "Choose one of your opponent's Pokemon ({type}-type)", ("type", E2));
        Add("prompt.bench", "Choose a Bench Pokemon"); Add("prompt.hand", "Choose {count} card(s) from hand", ("count", N));
        Add("prompt.new-active", "Choose a new Active Pokemon"); Add("prompt.switch-active", "Choose your new Active Pokemon");
        Add("prompt.choose.exactly", "Choose {count} {kinds}", ("count", N), ("kinds", T));
        Add("prompt.choose.any", "Choose any number of {kinds}", ("kinds", T));
        Add("prompt.choose.range", "Choose {min}-{max} {kinds}", ("min", N), ("max", N), ("kinds", T));
        Add("prompt.distribute", "Distribute {total} among {kinds}", ("total", N), ("kinds", T));
        Add("prompt.choose", "Choose {kinds}", ("kinds", T));
        Add("prompt.energy.discard-pile", "Choose Energy from your Energy Discard Pile");
        Add("prompt.energy.types", "Choose {count} different types of Energy from your Energy Discard Pile and the Pokemon each goes to", ("count", N));
        Add("prompt.energy.divide", "Divide {count} {energy} Energy among your Pokemon", ("count", N), ("energy", E2));
        Add("prompt.energy.discard", "Choose Energy to discard"); Add("prompt.energy.move-from", "Choose which Pokemon to move Energy from");
        Add("prompt.tool", "Choose a Pokemon to attach the Tool to");
        Add("prompt.search", "Choose up to {count} card(s)", ("count", N));
        Add("prompt.evolve-card", "Choose the card to evolve it into");
        Add("prompt.top-cards", "Choose {count} of the top {seen} cards to put into your hand", ("count", N), ("seen", N));
        Add("prompt.arrange.own", "Arrange the top {count} cards of your deck", ("count", N));
        Add("prompt.arrange.opponent", "Arrange the top {count} cards of your opponent's deck", ("count", N));
        Add("prompt.reroll", "Ignore these results and flip again?"); Add("prompt.mode", "Choose 1");
        Add("prompt.ability", "Use this Ability?"); Add("prompt.ability.named", "Use {ability}?", ("ability", T));
        Add("prompt.attack.bench", "Choose one of your Benched Pokemon's attacks to use as this attack");
        Add("prompt.attack.opponent", "Choose one of your opponent's Pokemon's attacks to use as this attack");
        Add("prompt.attack.of", "Choose one of {card}'s attacks to use as this attack", ("card", T));
        return templates.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
