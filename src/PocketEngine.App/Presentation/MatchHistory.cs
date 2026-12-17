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
    private string? _attacker;
    public IReadOnlyList<string> Entries => _entries;
    public IReadOnlyList<HistoryRowPresentation> Rows => _rows;
    public string Recent { get; private set; } = "";

    internal MatchHistory Fork()
    {
        var copy = new MatchHistory(cards, _resolver.Culture)
        {
            _revision = _revision, _seat = _seat, _cue = _cue, Recent = Recent, RecentMessage = RecentMessage, _attacker = _attacker,
        };
        copy._moments.AddRange(_moments);
        foreach (var pair in _names) copy._names.Add(pair.Key, pair.Value);
        copy._presented.AddRange(_presented); copy._entries.AddRange(_entries); copy._rows.AddRange(_rows);
        copy._sequences.UnionWith(_sequences);
        return copy;
    }

    public EventCuePresentation Snapshot() => new(_entries.ToImmutableArray(), Recent) { Cue = _cue, Rows = _rows.ToImmutableArray(), PresentedEvents = _presented.ToImmutableArray(), RecentMessage = RecentMessage, Moments = [.. _moments] };

    /// <summary>
    /// The same events worded in <paramref name="resolver"/>'s language: every line, the cue and the recent summary are worded again from their messages
    /// (a line without one keeps its text). Sequences, kinds and moments are unchanged.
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
                _names.TryAdd(card.InstanceId, card.DefinitionKey);

        _revision = revision ?? _revision + 1;
        var recent = new List<MessageRef>();
        MatchCuePresentation? cue = null;
        _moments.Clear(); // the moments are this update's: a table shows each once
        foreach (var evt in update.Events)
        {
            if (!_sequences.Add(evt.Seq)) continue;
            int sequence = evt.Seq;
            AddMoment(evt);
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
            // A Confused attacker, or an attack a gate (Smokescreen) may stop, flips one coin for the attacker before the attack.
            case ConfusionCheck e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Coins, e.PlayerId, _attacker) { Coins = [e.Succeeded] });
                break;
            case AttackGateCheck e:
                _moments.Add(new CardMomentPresentation(evt.Seq, CardMomentKind.Coins, e.PlayerId, _attacker) { Coins = [e.Succeeded] });
                break;
        }
    }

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
        nameof(CoinsFlipped) => MatchCueKind.Coin,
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
    private static EnergyArgument E(string? value) => new("energy", EnergyTypes.TryParse(value, out var type) ? PresentationAdapter.ToView(type) : null); // a word that is not a type is left out, never thrown on: a throw here stops the table's next frame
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
        DamageApplied e => DescribeDamage(e),
        DamageHealed e => R("history.healed", Mon("card", e.InstanceId), N("amount", e.Amount)),
        StatusApplied e => R("history.status", Mon("card", e.InstanceId), S(e.Status)),
        StatusCleared e => R("history.recovered", Mon("card", e.InstanceId), S(e.Status)),
        StatusRemoved e => R("history.status.removed", Mon("card", e.InstanceId)),
        ChoicePending e => R("history.choice", T("player", e.PlayerId)),
        _ when evt.Data == null => DescribeRedacted(evt),
        _ => null,
    };
    private static MessageRef? DescribeRedacted(GameEvent evt)
    {
        if (!evt.Payload.TryGetValue("playerId", out var id) || id is not string player) return null;
        return evt.Type switch
        {
            nameof(CardDrawn) => R("history.draw", T("player", player)),
            nameof(SetupPlacement) => R("history.setup", T("player", player)),
            nameof(Mulligan) => R("history.mulligan", T("player", player)),
            nameof(ChoicePending) => R("history.choice", T("player", player)),
            _ => null,
        };
    }
}
