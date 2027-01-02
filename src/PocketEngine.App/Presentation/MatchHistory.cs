using System.Collections.Immutable;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.App.Presentation;

/// <summary>Formats events already projected for one seat. Never reads the engine or another seat's history.</summary>
public sealed class MatchHistory(CardDatabase cards, System.Globalization.CultureInfo? culture = null)
{
    private readonly EnglishTextResolver _resolver = new(culture ?? System.Globalization.CultureInfo.InvariantCulture);
    private readonly List<PresentedEvent> _presented = [];
    private readonly HashSet<int> _sequences = [];
    private long _revision;
    public MessageRef RecentMessage { get; private set; } = MessageRef.Empty;
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly List<string> _entries = [];
    private readonly List<HistoryRowPresentation> _rows = [];
    private (SessionId Session, string Game, string Viewer)? _seat;
    private MatchCuePresentation? _cue;
    private readonly List<CardMomentPresentation> _moments = [];
    private readonly List<RevealPresentation> _reveals = [];
    private readonly List<TableEventPresentation> _table = [];
    private int _tableFrom;
    /// <summary>The Item or Supporter that was played and is in no pile yet.</summary>
    private ResolvingTrainerPresentation? _resolving;
    /// <summary>The cards of the viewer's last choice this turn: an effect that then shows exactly those cards shows nothing new. Replaced, never changed, because forks share it.</summary>
    private HashSet<string> _offered = [];
    private string? _attacker;
    /// <summary>Who owns each card seen in public or in the viewer's hand, to tell damage from a player's own cards from the opponent's.</summary>
    private readonly Dictionary<string, string> _owners = new(StringComparer.Ordinal);
    /// <summary>The last Stadium that did something: the engine names no source card for the damage a Stadium does.</summary>
    private string? _actingStadium;
    private readonly SortedDictionary<string, PlayerTally> _tallies = new(StringComparer.Ordinal);
    public IReadOnlyList<string> Entries => _entries;
    public IReadOnlyList<HistoryRowPresentation> Rows => _rows;
    public string Recent { get; private set; } = "";

    internal MatchHistory Fork()
    {
        var copy = new MatchHistory(cards, _resolver.Culture)
        {
            _revision = _revision, _seat = _seat, _cue = _cue, Recent = Recent, RecentMessage = RecentMessage, _attacker = _attacker, _actingStadium = _actingStadium, _offered = _offered, _tableFrom = _tableFrom, _resolving = _resolving,
        };
        copy._reveals.AddRange(_reveals);
        copy._moments.AddRange(_moments);
        copy._table.AddRange(_table);
        foreach (var pair in _names) copy._names.Add(pair.Key, pair.Value);
        foreach (var pair in _owners) copy._owners.Add(pair.Key, pair.Value);
        foreach (var pair in _tallies) copy._tallies.Add(pair.Key, pair.Value);
        copy._presented.AddRange(_presented); copy._entries.AddRange(_entries); copy._rows.AddRange(_rows);
        copy._sequences.UnionWith(_sequences);
        return copy;
    }

    public EventCuePresentation Snapshot() => new(_entries.ToImmutableArray(), Recent) { Cue = _cue, Rows = _rows.ToImmutableArray(), PresentedEvents = _presented.ToImmutableArray(), RecentMessage = RecentMessage, Moments = [.. _moments], Table = [.. _table], TableFrom = _tableFrom, Resolving = _resolving, Reveals = [.. _reveals], Tallies = [.. _tallies.Values] };

    /// <summary>
    /// The same events worded in <paramref name="resolver"/>'s language: every line, the cue and the recent summary are worded again from their messages
    /// (a line without one keeps its text), and so is what a reveal says. Sequences, kinds and moments are unchanged.
    /// </summary>
    public static EventCuePresentation Localize(EventCuePresentation events, EnglishTextResolver resolver)
    {
        string Word(MessageRef message, string text) => message.Key == MessageRef.Empty.Key ? text : resolver.Resolve(message);
        var rows = events.Rows.Select(row => row with { Text = Word(row.Message, row.Text) }).ToImmutableArray();
        return events with
        {
            History = rows.Length == events.History.Length ? [.. rows.Select(row => row.Text)] : events.History,
            Rows = rows,
            Recent = Word(events.RecentMessage, events.Recent),
            Reveals = [.. events.Reveals.Select(reveal => reveal with { Text = Word(reveal.Message, reveal.Text) })],
            Cue = events.Cue is { } cue ? cue with { Text = Word(cue.Message, cue.Text) } : null,
        };
    }

    public void Add(SeatUpdate update, long? revision = null)
    {
        var seat = (update.SessionId, update.View.GameId, BattlefieldProjector.RequireViewer(update.View));
        if (_seat is { } prior && prior != seat)
            throw new ArgumentException("History belongs to one match and viewer.", nameof(update));
        _seat = seat;
        foreach (var player in update.View.Players.Values)
            foreach (var card in player.AllBoardPokemon().Concat(player.Hand).Concat(player.Discard))
            {
                _names.TryAdd(card.InstanceId, card.DefinitionKey);
                _owners.TryAdd(card.InstanceId, player.PlayerId);
            }
        if (update.View.Stadium is { } stadium)
        {
            _names.TryAdd(stadium.InstanceId, stadium.DefinitionKey);
            _owners.TryAdd(stadium.InstanceId, stadium.OwnerId);
        }

        _revision = revision ?? _revision + 1;
        var recent = new List<MessageRef>();
        MatchCuePresentation? cue = null;
        _moments.Clear(); // the moments are this update's: a table shows each once
        _table.Clear(); _tableFrom = update.Events.Count > 0 ? update.Events[0].Seq : update.NextEventSequence;
        foreach (var evt in update.Events)
        {
            if (!_sequences.Add(evt.Seq)) continue;
            int sequence = evt.Seq;
            AddMoment(evt);
            if (TableEvents.Of(evt) is { } onTable) _table.Add(onTable);
            if (evt.Data is TrainerPlayed { InstanceId: { } copy, Kind: not (TrainerKind.Tool or TrainerKind.Stadium) } trainer) _resolving = new(trainer.PlayerId, copy, trainer.DefinitionKey);
            else if (evt.Data is TrainerReturnedToHand) _resolving = null;
            AddTally(evt, update.View.TurnOrder);
            AddReveal(evt, seat.Item3);
            if (Describe(evt) is not { } message) continue;
            string line = _resolver.Resolve(message);
            _entries.Add(line);
            _rows.Add(new HistoryRowPresentation(line, evt.Type is nameof(PokemonPlayed) or nameof(PokemonEvolved) or nameof(TrainerPlayed)
                ? MatchCueKind.Played : CueKind(evt.Type)) { Message = message });
            var category = CueKind(evt.Type) is { } categoryKind ? Enum.Parse<EventCategory>(categoryKind.ToString())
                : evt.Type is nameof(PokemonPlayed) or nameof(PokemonEvolved) or nameof(TrainerPlayed) ? EventCategory.Played
                : evt.Type is nameof(TurnStarted) or nameof(TurnEnded) ? EventCategory.Turn
                : evt.Type is nameof(ChoicePending) ? EventCategory.Choice : EventCategory.General;
            _presented.Add(new PresentedEvent(sequence, message, category, category == EventCategory.Knockout || evt.Type == nameof(GameEnded) ? EventSeverity.Important : EventSeverity.Information, _revision));
            if (evt.Type is not (nameof(TurnStarted) or nameof(TurnEnded) or nameof(ChoicePending))) recent.Add(message);
            if (CueKind(evt.Type) is { } kind && (cue == null || Priority(kind) >= Priority(cue.Kind)))
                cue = new MatchCuePresentation(sequence, kind, line, evt.Data is StatusApplied applied && Enum.TryParse<PocketEngine.Presentation.StatusCondition>(applied.Status, true, out var status) ? status : null)
                {
                    Message = message,
                    DamageReason = evt.Data is DamageApplied damage ? PresentationAdapter.ToView(damage.Reason) : null,
                    WeaknessBonus = (evt.Data as DamageApplied)?.WeaknessBonus,
                };
        }
        // Its effect is over once the card is in the discard pile. No event says so.
        if (_resolving is { } waiting && update.View.Players.Values.Any(p => p.Discard.Any(c => c.InstanceId == waiting.InstanceId))) _resolving = null;
        if (recent.Count > 0)
        {
            RecentMessage = MessageRef.Create("history.recent", new MessageListArgument("events", [.. recent.TakeLast(2)], MessageListStyle.Bullets));
            Recent = _resolver.Resolve(RecentMessage);
        }
        if (cue != null) _cue = cue;
    }

    /// <summary>What an event did to a card, as a <see cref="CardMomentPresentation"/> the table can show on it.</summary>
    private void AddMoment(GameEvent evt)
    {
        switch (evt.Data)
        {
            case AttackDeclared e:
                _attacker = e.AttackerInstanceId;
                break;
            case DamageApplied e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Hit, e.PlayerId, e.InstanceId)
                {
                    Amount = e.Amount, HpBefore = e.HpBefore, HpAfter = e.HpAfter, DamageReason = PresentationAdapter.ToView(e.Reason), WeaknessBonus = e.WeaknessBonus,
                });
                break;
            case RemainingHpChanged e: // the HP drops as it does for a hit, though it is not damage
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Hit, e.PlayerId, e.InstanceId)
                {
                    Amount = e.HpBefore - e.HpAfter, HpBefore = e.HpBefore, HpAfter = e.HpAfter, DamageReason = PocketEngine.Presentation.DamageReason.Other,
                });
                break;
            case KnockoutAvoided e:
                int hit = _moments.FindLastIndex(m => m.Kind == CardMomentKind.Hit && m.InstanceId == e.InstanceId);
                if (hit >= 0) _moments[hit] = _moments[hit] with { HpAfter = e.RemainingHp };
                break;
            case DamageHealed e when e.Amount > 0:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Heal, e.PlayerId, e.InstanceId) { Amount = e.Amount });
                break;
            case PokemonKnockedOut e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Knockout, e.PlayerId, e.InstanceId)
                {
                    DefinitionKey = e.DefinitionKey,
                    BenchNumber = e.Spot is { } spot && spot.StartsWith("bench ", StringComparison.Ordinal)
                        && int.TryParse(spot.AsSpan(6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int bench) ? bench : null,
                    Destination = e.Destination == "hand" ? KnockoutDestination.Hand : KnockoutDestination.Discard,
                });
                break;
            case CoinsFlipped e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Coins, e.PlayerId, e.SourceInstanceId)
                {
                    Coins = e.Results is IEnumerable<bool> results ? [.. results] : [.. Enumerable.Range(0, e.Coins).Select(i => i < e.Heads)],
                    UntilTails = e.UntilTails == true,
                });
                break;
            case RecoveryCoinsFlipped e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Coins, e.PlayerId, e.InstanceId)
                {
                    Coins = [.. e.Results], RecoveryFrom = PresentationAdapter.ToView(Enum.Parse<StatusCondition>(e.Status, true)), Recovered = e.Recovered,
                });
                break;
            // A Confused attacker, or an attack a gate (Smokescreen) may stop, flips one coin for the attacker before the attack.
            case ConfusionCheck e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Coins, e.PlayerId, _attacker) { Coins = [e.Succeeded] });
                break;
            case AttackGateCheck e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Coins, e.PlayerId, _attacker) { Coins = [e.Succeeded] });
                break;
        }
    }

    /// <summary>Counts a Knock Out, or damage to the opponent's Pokemon, for the other player than the Pokemon's owner.</summary>
    private void AddTally(GameEvent evt, IReadOnlyList<string> players)
    {
        _actingStadium = evt.Data switch { StadiumAbilityUsed e => e.InstanceId, StadiumTriggered e => e.InstanceId, _ => _actingStadium };
        var (owner, knockOuts, damage) = evt.Data switch
        {
            PokemonKnockedOut e => (e.PlayerId, 1, 0),
            DamageApplied e when e.Reason != PocketEngine.Model.DamageReason.Recoil && !(SourceOf(e) is { } source && _owners.GetValueOrDefault(source) == e.PlayerId)
                => (e.PlayerId, 0, e.Amount),
            _ => (null, 0, 0),
        };
        if (owner == null || players.FirstOrDefault(id => id != owner) is not { } scorer) return;
        var tally = _tallies.GetValueOrDefault(scorer) ?? new PlayerTally(scorer, 0, 0);
        _tallies[scorer] = tally with { KnockOuts = tally.KnockOuts + knockOuts, DamageDealt = tally.DamageDealt + damage };
    }

    /// <summary>The card a hit came from; null for Poison and Burn. Every other hit without a source card is a Stadium's.</summary>
    private string? SourceOf(DamageApplied hit) => hit.SourceInstanceId
        ?? (hit.Reason is PocketEngine.Model.DamageReason.Poison or PocketEngine.Model.DamageReason.Burn ? null : _actingStadium);

    /// <summary>
    /// Cards an effect showed the viewer. An event that hides its cards from this seat comes without its data, so there is nothing to show, and the audience
    /// is checked again here. Cards the viewer has just picked from or put in order are not shown a second time.
    /// </summary>
    private void AddReveal(GameEvent evt, string viewer)
    {
        if (evt.Data is ChoicePending choice)
        {
            if (choice.PlayerId == viewer)
                _offered = [.. (choice.Options as IEnumerable<string> ?? []).Select(id => PocketEngine.Targeting.CandidateIds.TryCard(id, out var card) ? card : id)];
            return;
        }
        if (evt.Data is TurnStarted) _offered = [];
        var (payload, audience, message) = evt.Data switch
        {
            HandRevealed e => (e.Cards, e.Audience, e.PlayerId == viewer ? R("reveal.hand.own") : R("reveal.hand", T("player", e.PlayerId))),
            CardsRevealed e => (e.Cards, null, R("reveal.hand.cards", T("player", e.PlayerId))),
            DeckRevealed e => (e.Cards, null, R("reveal.deck", T("player", e.PlayerId))),
            DeckLooked e => (e.Cards, e.Audience, e.PlayerId == viewer ? R("reveal.deck.top.own") : R("reveal.deck.top", T("player", e.PlayerId))),
            _ => (null, null, MessageRef.Empty),
        };
        if ((audience ?? viewer) != viewer || Shown(payload) is not { Length: > 0 } shown) return;
        foreach (var card in shown) _names[card.InstanceId] = card.DefinitionKey;
        var offered = _offered; _offered = [];
        if (evt.Data is DeckLooked && offered.SetEquals(shown.Select(card => card.InstanceId))) return;
        _reveals.Add(new RevealPresentation(evt.Seq, _resolver.Resolve(message), shown) { Message = message });
    }

    /// <summary>The cards an event's open-ended payload lists.</summary>
    private ImmutableArray<RevealedCard> Shown(object? payload) => payload is not IEnumerable<IReadOnlyDictionary<string, string>> list ? []
        : [.. list.Where(c => c.ContainsKey("instanceId") && c.TryGetValue("definitionKey", out var key) && cards.Has(key)).Select(c => new RevealedCard(c["instanceId"], c["definitionKey"]))];

    private static int Priority(MatchCueKind kind) => kind switch
    {
        MatchCueKind.Knockout => 4,
        MatchCueKind.Damage or MatchCueKind.Status => 3,
        MatchCueKind.Attack or MatchCueKind.Coin or MatchCueKind.Energy or MatchCueKind.Point => 2,
        _ => 1,
    };

    private static MatchCueKind? CueKind(string type) => type switch
    {
        nameof(AttackDeclared) => MatchCueKind.Attack,
        nameof(DamageApplied) or nameof(DamageHealed) => MatchCueKind.Damage,
        nameof(PokemonKnockedOut) => MatchCueKind.Knockout,
        nameof(EnergyAttached) or nameof(EnergyMoved) => MatchCueKind.Energy,
        nameof(StatusApplied) or nameof(StatusCleared) or nameof(StatusRemoved) => MatchCueKind.Status,
        nameof(CoinsFlipped) or nameof(RecoveryCoinsFlipped) => MatchCueKind.Coin,
        nameof(CardDrawn) => MatchCueKind.Draw,
        nameof(PointAwarded) => MatchCueKind.Point,
        _ => null,
    };

    // Names go into the log with every locale the card data has, so the same entries can be worded again in another language (MatchController.ProjectLocale).
    private LocalizedNameArgument Name(string arg, string key) => PromptMessages.Name(arg, cards.Get(key).LocalizedName, cards.Get(key).Name);
    private LocalizedNameArgument Mon(string arg, string id) => _names.TryGetValue(id, out var key) ? Name(arg, key) : Unknown(arg);
    private LocalizedNameArgument Remember(string arg, string id, string key)
    {
        _names[id] = key;
        return Name(arg, key);
    }
    /// <summary>"a Pokémon", in every language with a catalog.</summary>
    private static LocalizedNameArgument Unknown(string arg) => new(arg, EnglishTextResolver.Templates["card.unknown"].Pattern,
        MessageCatalog.Languages.Select(MessageCatalog.For).Where(c => c!.Messages.ContainsKey("card.unknown"))
            .ToImmutableDictionary(c => c!.Language, c => c!.Messages["card.unknown"], StringComparer.Ordinal)
            .SetItem("en", EnglishTextResolver.Templates["card.unknown"].Pattern));

    private MessageArgument Attack(string id, string instanceId, string? from)
    {
        string? key = from ?? _names.GetValueOrDefault(instanceId);
        var printed = (key == null ? null : cards.Get(key).InPlayPokemon?.Attacks.FirstOrDefault(a => a.Id == id))
            ?? cards.All().SelectMany(card => card.InPlayPokemon?.Attacks ?? []).FirstOrDefault(a => a.Id == id);
        return printed != null && printed.Name.English.Length > 0 ? PromptMessages.Name("attack", printed.Name, id) : T("attack", id);
    }

    private static MessageRef R(string key, params MessageArgument[] args) => MessageRef.Create(key, args);
    private static TextArgument T(string name, string value) => new(name, value);
    private static NumberArgument N(string name, long value) => new(name, value);
    private static EnergyArgument E(string? value, string name = "energy") => new(name, EnergyTypes.TryParse(value, out var type) ? PresentationAdapter.ToView(type) : null); // a word that is not a type is left out, never thrown on: a throw here stops the table's next frame
    private static StatusArgument S(string? value) => new("status", value == null ? null : PresentationAdapter.ToView(Enum.Parse<StatusCondition>(value, true)));
    /// <summary>A hit says where it came from; a hit that Weakness added to says so. A plain attack hit keeps the original wording.</summary>
    private MessageRef DescribeDamage(DamageApplied e)
    {
        var card = Mon("card", e.InstanceId); var amount = N("amount", e.Amount);
        if (e.WeaknessBonus is { } bonus) return R("history.damage.weakness", card, amount, N("bonus", bonus));
        return e.Reason switch
        {
            PocketEngine.Model.DamageReason.Recoil => R("history.damage.recoil", card, amount),
            PocketEngine.Model.DamageReason.Poison => R("history.damage.poison", card, amount),
            PocketEngine.Model.DamageReason.Burn => R("history.damage.burn", card, amount),
            PocketEngine.Model.DamageReason.Ability => R("history.damage.ability", card, amount),
            PocketEngine.Model.DamageReason.Trainer => R("history.damage.trainer", card, amount),
            PocketEngine.Model.DamageReason.Reaction => R("history.damage.reaction", card, amount),
            _ => R("history.damage", card, amount),
        };
    }

    /// <summary>The names of cards, as one argument ("Potion, Poké Ball").</summary>
    private MessageListArgument Names(IEnumerable<string> keys) => new("cards", [.. keys.Select(key => R("content.text", Name("text", key)))], MessageListStyle.Comma);

    /// <summary>A line that lists the cards when the viewer may see them, and says how many when not (or when there were none).</summary>
    private MessageRef Listed(string key, object? payload, int count, params MessageArgument[] args) => Shown(payload) is { Length: > 0 } shown
        ? R(key + ".cards", [.. args, Names(shown.Select(c => c.DefinitionKey))]) : R(key, [.. args, N("count", count)]);

    private MessageRef DescribeSearch(SearchResolved e)
    {
        var found = e.Found as IEnumerable<string> ?? [];
        var keys = found.Select(id => _names.GetValueOrDefault(id)).OfType<string>().ToList();
        return keys.Count > 0 && keys.Count == e.Count ? R("history.found.cards", T("player", e.PlayerId), Names(keys)) : Found(e.PlayerId, e.Count);
    }
    private static MessageRef Found(string player, int count) => count == 0 ? R("history.found.none", T("player", player)) : R("history.found", T("player", player), N("count", count));

    private MessageRef DescribeLook(DeckLooked e) => e.PlayerId == e.ViewerId ? Listed("history.looked.deck.own", e.Cards, e.Count, T("player", e.ViewerId))
        : Listed("history.looked.deck", e.Cards, e.Count, T("player", e.ViewerId), T("owner", e.PlayerId));

    private static MessageRef DescribeDenial(DenialApplied e, MessageArgument who)
    {
        string key = "denial." + e.Kind;
        return R("history.denial", who, new NestedMessageArgument("denial", R(EnglishTextResolver.Templates.ContainsKey(key) ? key : "denial.other")));
    }

    /// <summary>"active" or "bench 2", as the engine names a spot.</summary>
    private static NestedMessageArgument Spot(string spot) => new("spot", spot.StartsWith("bench ", StringComparison.Ordinal)
        && int.TryParse(spot.AsSpan(6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int bench) ? R("spot.bench", N("number", bench)) : R("spot.active"));

    /// <summary>What a "Choose 1" was answered with: the option's label on the card that asked.</summary>
    private MessageRef DescribeMode(ModeChosen e)
    {
        var label = e.SourceInstanceId != null && _names.TryGetValue(e.SourceInstanceId, out var key)
            ? CardDatabase.EffectsOf(cards.Get(key)).SelectMany(effect => effect.Options ?? []).FirstOrDefault(option => option.Id == e.OptionId)?.Label : null;
        return label is { English.Length: > 0 } ? R("history.mode", T("player", e.PlayerId), PromptMessages.Name("option", label, e.OptionId)) : R("history.mode.other", T("player", e.PlayerId));
    }

    /// <summary>
    /// The events that leave no line on purpose, each with its reason. gameplay-gaps.md lists the same ones, and the coverage check fails on a type that has
    /// neither a line nor a reason here.
    /// </summary>
    public static ImmutableSortedDictionary<string, string> Silent { get; } = new Dictionary<string, string>
    {
        [nameof(PhaseChanged)] = "The steps of a turn. What happens in them has lines of its own.",
        [nameof(EnergyPreviewUpdated)] = "Comes with every turn. The Energy Zone always shows the next Energy.",
        [nameof(TargetsSelected)] = "What the effect then does to the target has its own line. A line here would come before every one of those.",
    }.ToImmutableSortedDictionary(StringComparer.Ordinal);

    private MessageRef? Describe(GameEvent evt) => evt.Data switch
    {
        GameStarted e => R("history.started", T("player", e.FirstPlayer)),
        Mulligan e => R("history.mulligan", T("player", e.PlayerId)),
        SetupPlacement e => R("history.setup", T("player", e.PlayerId)),
        BoardRevealed => R("history.revealed"),
        TurnStarted e => R("history.turn", N("turn", e.TurnNumber), T("player", e.PlayerId)),
        TurnEnded e => R("history.end", T("player", e.PlayerId)),
        GameEnded { WinnerId: null } e => R("history.draw.result", new ReasonArgument("reason", PresentationAdapter.ToView(e.Reason))),
        GameEnded e => R("history.win", T("player", e.WinnerId!), new ReasonArgument("reason", PresentationAdapter.ToView(e.Reason))),
        PointAwarded e => R("history.point", T("player", e.PlayerId), N("points", e.Points)),
        CardDrawn e when _names.TryGetValue(e.InstanceId, out var key) => R("history.draw.card", T("player", e.PlayerId), Name("card", key)),
        CardDrawn e => R("history.draw", T("player", e.PlayerId)),
        TrainerPlayed e => R("history.trainer", T("player", e.PlayerId), Name("card", e.DefinitionKey)),
        PokemonPlayed e => R("history.played", T("player", e.PlayerId), Remember("card", e.InstanceId, e.DefinitionKey)),
        PokemonEvolved e => R("history.evolved", T("player", e.PlayerId), Name("from", e.PreviousDefinitionKey), Remember("card", e.InstanceId, e.NewDefinitionKey)),
        PokemonDevolved e => R("history.devolved", Mon("from", e.InstanceId), Remember("card", e.InstanceId, e.NewDefinitionKey)),
        RetreatDeclared e => R("history.retreated", T("player", e.PlayerId), Mon("card", e.NewActiveInstanceId)),
        ActiveSwitched e => R("history.switched", Mon("from", e.BenchedInstanceId), Mon("card", e.InstanceId)),
        ActivePromoted e => R("history.promoted", T("player", e.PlayerId), Mon("card", e.InstanceId)),
        PokemonKnockedOut e => R("history.knockout", Remember("card", e.InstanceId, e.DefinitionKey)),
        ToolAttached e => R("history.tool", T("player", e.PlayerId), Name("tool", e.DefinitionKey), Mon("card", e.InstanceId)),
        EnergyAttached e => R("history.energy", T("player", e.PlayerId), E(e.EnergyType), Mon("card", e.InstanceId)),
        EnergyMoved e when !EnergyTypes.IsKnown(e.EnergyType) => R("history.energy.moved.mixed", T("player", e.PlayerId), N("count", e.Count), Mon("card", e.DestinationInstanceId)),
        EnergyDiscarded e when !EnergyTypes.IsKnown(e.EnergyType) => R("history.energy.discarded.mixed", Mon("card", e.InstanceId), N("count", e.Count)),
        EnergyMoved e => R("history.energy.moved", T("player", e.PlayerId), N("count", e.Count), E(e.EnergyType), Mon("card", e.DestinationInstanceId)),
        EnergyDiscarded e => R("history.energy.discarded", Mon("card", e.InstanceId), N("count", e.Count), E(e.EnergyType)),
        AbilityUsed e => R("history.ability", T("player", e.PlayerId), Mon("card", e.InstanceId)),
        StadiumAbilityUsed e => R("history.stadium", T("player", e.PlayerId)),
        AttackDeclared e => R("history.attack", T("player", e.PlayerId), Attack(e.AttackId, e.AttackerInstanceId, e.FromCardKey)),
        CoinsFlipped e => R("history.coin", T("player", e.PlayerId), N("heads", e.Heads), N("tails", e.Coins - e.Heads)),
        RecoveryCoinsFlipped { Results.Count: 1 } e => R(e.Recovered ? "history.recovery.heads" : "history.recovery.tails", T("player", e.PlayerId), Mon("card", e.InstanceId), S(e.Status)),
        RecoveryCoinsFlipped e => R("history.recovery", T("player", e.PlayerId), Mon("card", e.InstanceId), S(e.Status), N("heads", e.Results.Count(c => c)), N("tails", e.Results.Count(c => !c))),
        DamageApplied e => DescribeDamage(e),
        DamageHealed e => R("history.healed", Mon("card", e.InstanceId), N("amount", e.Amount)),
        StatusApplied e => R("history.status", Mon("card", e.InstanceId), S(e.Status)),
        StatusCleared e => R("history.recovered", Mon("card", e.InstanceId), S(e.Status)),
        StatusRemoved e => R("history.status.removed", Mon("card", e.InstanceId)),
        ChoicePending e => R("history.choice", T("player", e.PlayerId)),
        // Cards moving.
        CardCreated e => R("history.created.card", T("player", e.PlayerId), Remember("card", e.InstanceId, e.DefinitionKey)),
        DrawFailedEmptyDeck e => R("history.draw.empty", T("player", e.PlayerId)),
        DrawBlockedHandFull e => R("history.draw.full", T("player", e.PlayerId)),
        DrawDiscardedHandFull e => R("history.draw.full.discarded", T("player", e.PlayerId), Remember("card", e.InstanceId, e.DefinitionKey)),
        DeckShuffled e => R("history.shuffled", T("player", e.PlayerId)),
        CardTaken e => R("history.taken", T("player", e.PlayerId), T("owner", e.FromPlayerId), Remember("card", e.InstanceId, e.DefinitionKey)),
        SearchResolved e => DescribeSearch(e),
        HandRevealed e => Listed(e.Partial == true ? "history.looked.hand.some" : "history.looked.hand", e.Cards, e.Count, T("player", e.ViewerId), T("owner", e.PlayerId)),
        CardsRevealed e => Listed("history.showed.hand", e.Cards, e.Count, T("player", e.PlayerId)),
        DeckRevealed e => Listed("history.showed.deck", e.Cards, e.Count, T("player", e.PlayerId)),
        DeckLooked e => DescribeLook(e),
        HandShuffledIntoDeck e => R("history.shuffled.hand", T("player", e.PlayerId), N("count", e.Count)),
        CardsShuffledIntoDeck e => Listed("history.shuffled.in", e.Cards, e.Count, T("player", e.PlayerId)),
        CardsDiscarded { PlayerId: { } player } e => R("history.discarded", T("player", player), N("count", e.Count)),
        CardsDiscarded e => R("history.discarded.both", N("count", e.Count)),
        PokemonReturned { Destination: "deck" } e => R("history.returned.deck", T("player", e.PlayerId), Mon("card", e.InstanceId)),
        PokemonReturned e => R("history.returned.hand", T("player", e.PlayerId), Mon("card", e.InstanceId)),
        KnockedOutToHand e => R("history.returned.hand", T("player", e.PlayerId), Mon("card", e.InstanceId)),
        TrainerReturnedToHand e => R("history.returned.hand", T("player", e.PlayerId), Remember("card", e.InstanceId, e.DefinitionKey)),
        ToolsReturnedToHand e => R("history.returned.tools", T("player", e.PlayerId), N("count", e.CardIds.Count)),
        PokemonDiscarded e => R("history.discarded.pokemon", T("player", e.PlayerId), Name("card", e.DefinitionKey)),
        StadiumDiscarded e => R("history.stadium.replaced", Name("card", e.DefinitionKey)),
        StadiumTriggered e when _names.TryGetValue(e.InstanceId, out var key) => R("history.stadium.effect.card", Name("card", key)),
        StadiumTriggered => R("history.stadium.effect"),
        SupporterCopied e => R("history.copied.supporter", T("player", e.PlayerId), T("owner", e.FromPlayerId), Name("card", e.DefinitionKey)),
        ModeChosen e => DescribeMode(e),
        // Attacks and damage.
        AttackCopied e => R("history.copied.attack", T("player", e.PlayerId), Attack(e.AttackId, e.AttackerInstanceId, e.FromCardKey), Name("card", e.FromCardKey)),
        ConfusionCheck e => R(e.Succeeded ? "history.confusion.heads" : "history.confusion.tails", T("player", e.PlayerId)),
        AttackFailedConfusion e => R("history.failed.confusion", T("player", e.PlayerId)),
        AttackGateCheck e => R(e.Succeeded ? "history.gate.heads" : "history.gate.tails", T("player", e.PlayerId)),
        AttackFailedDenial e => R("history.failed", T("player", e.PlayerId)),
        NextCoinForced e => R("history.coin.next", T("player", e.PlayerId)),
        CoinsRerolled e => R("history.coin.again", T("player", e.PlayerId), Mon("card", e.HolderInstanceId)),
        DamageIntercepted e => R("history.damage.changed", Mon("card", e.InstanceId), N("before", e.Before), N("after", e.After)),
        DamageMoved e => R("history.damage.moved", Mon("from", e.FromInstanceId), Mon("card", e.ToInstanceId), N("amount", e.Amount)),
        RemainingHpChanged e => R("history.hp.set", Mon("card", e.InstanceId), N("before", e.HpBefore), N("after", e.HpAfter)),
        KnockoutAvoided e => R("history.knockout.avoided", Mon("card", e.InstanceId), N("hp", e.RemainingHp)),
        KnockoutPointsChanged e => R("history.knockout.points", Mon("card", e.InstanceId), N("before", e.Before), N("after", e.After)),
        // Energy.
        EnergyTypeChanged e => R("history.energy.changed", Mon("card", e.InstanceId), E(e.From, "from"), E(e.To, "to")),
        EnergyZoneRerolled { EnergyType: { } made } e => R("history.energy.rerolled", T("player", e.PlayerId), E(e.Discarded, "from"), E(made, "to")),
        EnergyZoneRerolled e => R("history.energy.rerolled.none", T("player", e.PlayerId), E(e.Discarded)),
        NextEnergyChanged e => R("history.energy.next", T("player", e.PlayerId), E(e.EnergyType)),
        // Effects that last, stop something or answer something.
        EffectsEnded e => R("history.effects.ended", Mon("card", e.InstanceId)),
        EffectPrevented e => R("history.effects.prevented", Mon("card", e.InstanceId)),
        DenialApplied { InstanceId: { Length: > 0 } id } e => DescribeDenial(e, Mon("who", id)),
        DenialApplied e => DescribeDenial(e, T("who", e.PlayerId)),
        ActionDenied e => R("history.denied", Mon("card", e.InstanceId)),
        ReactionTriggered e => R("history.reaction", Mon("card", e.InstanceId)),
        SpotMarked e => R("history.spot", T("player", e.SourcePlayerId), T("owner", e.PlayerId), Spot(e.Spot)),
        SpotReactionTriggered { InstanceId: { } id } e => R("history.spot.effect", T("owner", e.PlayerId), Spot(e.Spot), Mon("card", id)),
        SpotReactionTriggered e => R("history.spot.effect.empty", T("owner", e.PlayerId), Spot(e.Spot)),
        _ when evt.Data == null => DescribeRedacted(evt),
        _ => null,
    };
    /// <summary>An event with something hidden from this seat: what happened, and only what is left in its payload.</summary>
    private static MessageRef? DescribeRedacted(GameEvent evt)
    {
        if (!evt.Payload.TryGetValue("playerId", out var id) || id is not string player) return null;
        int count = evt.Payload.GetValueOrDefault("count") is int n ? n : 0;
        string looker = evt.Payload.GetValueOrDefault("viewerId") as string ?? player;
        return evt.Type switch
        {
            nameof(CardDrawn) => R("history.draw", T("player", player)),
            nameof(SetupPlacement) => R("history.setup", T("player", player)),
            nameof(Mulligan) => R("history.mulligan", T("player", player)),
            nameof(ChoicePending) => R("history.choice", T("player", player)),
            nameof(CardCreated) => R("history.created", T("player", player)),
            nameof(SearchResolved) => Found(player, count),
            nameof(CardsShuffledIntoDeck) => R("history.shuffled.in", T("player", player), N("count", count)),
            nameof(HandRevealed) => R(evt.Payload.GetValueOrDefault("partial") is true ? "history.looked.hand.some" : "history.looked.hand", T("player", looker), T("owner", player), N("count", count)),
            nameof(DeckLooked) when looker == player => R("history.looked.deck.own", T("player", looker), N("count", count)),
            nameof(DeckLooked) => R("history.looked.deck", T("player", looker), T("owner", player), N("count", count)),
            _ => null,
        };
    }
}
