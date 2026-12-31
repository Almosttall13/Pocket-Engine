using System.Collections.Immutable;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.App.Presentation;

/// <summary>
/// Turns the events of one seat into what the table can show happening (<see cref="TableEventPresentation"/>). It reads only events already filtered for that seat;
/// one with something hidden comes without its data, and then only what its payload still says is used.
/// </summary>
internal static class TableEvents
{
    /// <summary>The event types that move or change nothing on a card, each with its reason. A type that is neither read here nor listed is <see cref="TableEventKind.Unknown"/>, and a test fails on it.</summary>
    public static ImmutableSortedDictionary<string, string> Still { get; } = new Dictionary<string, string>
    {
        [nameof(Mulligan)] = "Happens before the deal the table shows; only the last hand is dealt.",
        [nameof(PhaseChanged)] = "The steps of a turn; what happens in them has events of its own.",
        [nameof(DrawFailedEmptyDeck)] = "No card is drawn.",
        [nameof(DrawBlockedHandFull)] = "No card is drawn.",
        [nameof(HandRevealed)] = "The cards stay in the hand; the table shows them as a reveal.",
        [nameof(CardsRevealed)] = "The cards stay in the hand; the table shows them as a reveal.",
        [nameof(DeckRevealed)] = "The cards stay in the deck; the table shows them as a reveal.",
        [nameof(StadiumAbilityUsed)] = "What the Ability does has events of its own.",
        [nameof(StadiumTriggered)] = "What the Stadium does has events of its own.",
        [nameof(EffectsEnded)] = "Effects are not cards; the evolution or switch beside it moves.",
        [nameof(AttackCopied)] = "The attack was already declared.",
        [nameof(AttackFailedConfusion)] = "The coin before it says so.",
        [nameof(AttackFailedDenial)] = "The coin before it says so.",
        [nameof(DamageIntercepted)] = "The hit that follows has the final damage.",
        [nameof(KnockoutPointsChanged)] = "The point that follows has the final number.",
        [nameof(KnockedOutToHand)] = "The Knock Out before it says where the cards went.",
        [nameof(EnergyZoneRerolled)] = "Changes the Energy Zone, not a card.",
        [nameof(NextEnergyChanged)] = "Changes the Energy Zone, not a card.",
        [nameof(EnergyPreviewUpdated)] = "Changes the Energy Zone, not a card.",
        [nameof(NextCoinForced)] = "Nothing happens until the next flip.",
        [nameof(CoinsRerolled)] = "The coins that follow are the result.",
        [nameof(ModeChosen)] = "What the chosen effect does has events of its own.",
        [nameof(SupporterCopied)] = "The card stays where it is; its effect has events of its own.",
        [nameof(ActionDenied)] = "Something did not happen.",
        [nameof(DenialApplied)] = "A lasting effect, not a card.",
        [nameof(EffectPrevented)] = "Something did not happen.",
        [nameof(ReactionTriggered)] = "What the reaction does has events of its own.",
        [nameof(SpotMarked)] = "A lasting effect, not a card.",
        [nameof(SpotReactionTriggered)] = "What the reaction does has events of its own.",
        [nameof(ChoicePending)] = "A question, not a change.",
        [nameof(TargetsSelected)] = "What is then done to the target has its own event.",
    }.ToImmutableSortedDictionary(StringComparer.Ordinal);

    /// <summary>What <paramref name="evt"/> did on the table; null when it is on <see cref="Still"/>.</summary>
    public static TableEventPresentation? Of(GameEvent evt)
    {
        TableEventPresentation On(TableEventKind kind, string? player, string? card = null) => new(evt.Seq, kind, player) { CardId = card };
        return evt.Data switch
        {
            GameStarted => On(TableEventKind.Dealt, null),
            SetupPlacement e => On(TableEventKind.Placed, e.PlayerId, e.ActiveInstanceId) with { CardIds = [.. e.BenchInstanceIds], Count = 1 + e.BenchCount },
            BoardRevealed => On(TableEventKind.Revealed, null),
            TurnStarted e => On(TableEventKind.TurnStarted, e.PlayerId),
            TurnEnded e => On(TableEventKind.TurnEnded, e.PlayerId),
            GameEnded e => On(TableEventKind.MatchEnded, e.WinnerId),
            PointAwarded e => On(TableEventKind.Point, e.PlayerId) with { Count = e.Points },
            CardDrawn e => On(TableEventKind.Drawn, e.PlayerId, e.InstanceId) with { Count = 1 },
            DrawDiscardedHandFull e => On(TableEventKind.DrawnToDiscard, e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey, Count = 1 },
            DeckShuffled e => On(TableEventKind.Shuffled, e.PlayerId),
            CardCreated e => On(TableEventKind.Created, e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey, Count = 1 },
            CardTaken e => On(TableEventKind.Taken, e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey, OtherPlayerId = e.FromPlayerId, Count = 1 },
            SearchResolved e => On(TableEventKind.Found, e.PlayerId) with { CardIds = [.. e.Found as IEnumerable<string> ?? []], Count = e.Count },
            DeckLooked e => On(TableEventKind.Looked, e.PlayerId) with { CardIds = Listed(e.Cards), Count = e.ToHand },
            HandShuffledIntoDeck e => On(TableEventKind.HandIntoDeck, e.PlayerId) with { Count = e.Count },
            CardsShuffledIntoDeck e => On(TableEventKind.CardsIntoDeck, e.PlayerId) with { CardIds = Listed(e.Cards), DefinitionKeys = Listed(e.Cards, "definitionKey"), Count = e.Count },
            CardsDiscarded e => On(TableEventKind.CardsDiscarded, e.PlayerId) with { Count = e.Count },
            TrainerPlayed e => On(e.Kind switch { TrainerKind.Tool => TableEventKind.ToolPlayed, TrainerKind.Stadium => TableEventKind.StadiumPlayed, _ => TableEventKind.TrainerPlayed },
                e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey },
            TrainerReturnedToHand e => On(TableEventKind.TrainerReturned, e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey },
            StadiumDiscarded e => On(TableEventKind.StadiumReplaced, e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey },
            ToolAttached e => On(TableEventKind.ToolAttached, e.PlayerId, e.InstanceId) with { OtherDefinitionKey = e.DefinitionKey },
            ToolsReturnedToHand e => On(TableEventKind.ToolsReturned, e.PlayerId) with { CardIds = [.. e.CardIds], Count = e.CardIds.Count },
            PokemonPlayed e => On(TableEventKind.PokemonPlayed, e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey, ByEffect = e.FromEffect == true },
            PokemonEvolved e => On(TableEventKind.Evolved, e.PlayerId, e.InstanceId) with { DefinitionKey = e.NewDefinitionKey, ByEffect = e.FromEffect == true },
            PokemonDevolved e => On(TableEventKind.Devolved, e.PlayerId, e.InstanceId) with { DefinitionKey = e.NewDefinitionKey, OtherCardId = e.RemovedInstanceId, OtherDefinitionKey = e.RemovedDefinitionKey },
            RetreatDeclared e => On(TableEventKind.Retreated, e.PlayerId, e.NewActiveInstanceId),
            ActiveSwitched e => On(TableEventKind.Switched, e.PlayerId, e.InstanceId) with { OtherCardId = e.BenchedInstanceId },
            ActivePromoted e => On(TableEventKind.Promoted, e.PlayerId, e.InstanceId),
            PokemonKnockedOut e => On(TableEventKind.KnockedOut, e.PlayerId, e.InstanceId) with
                { DefinitionKey = e.DefinitionKey, CardIds = [.. e.CardIds ?? []], To = e.Destination == "hand" ? TablePile.Hand : TablePile.Discard },
            PokemonDiscarded e => On(TableEventKind.PokemonDiscarded, e.PlayerId, e.InstanceId) with { DefinitionKey = e.DefinitionKey, To = TablePile.Discard },
            PokemonReturned e => On(TableEventKind.PokemonReturned, e.PlayerId, e.InstanceId) with { CardIds = [.. e.CardIds], To = e.Destination == "deck" ? TablePile.Deck : TablePile.Hand },
            EnergyAttached e => On(TableEventKind.EnergyAttached, e.PlayerId, e.InstanceId) with { Energy = Type(e.EnergyType), Count = 1, From = e.Source == "discardPile" ? TablePile.EnergyDiscard : TablePile.EnergyZone },
            EnergyDiscarded e => On(TableEventKind.EnergyDiscarded, e.PlayerId, e.InstanceId) with { Energy = Type(e.EnergyType), Count = e.Count },
            EnergyMoved e => On(TableEventKind.EnergyMoved, e.PlayerId, e.DestinationInstanceId) with { Energy = Type(e.EnergyType), Count = e.Count },
            EnergyTypeChanged e => On(TableEventKind.EnergyChanged, e.PlayerId, e.InstanceId) with { Energy = Type(e.To), EnergyBefore = Type(e.From), Count = 1 },
            AttackDeclared e => On(TableEventKind.Attack, e.PlayerId, e.AttackerInstanceId) with { RowId = CardRowPresentation.AttackRowId(e.AttackId, e.FromCardKey) },
            AbilityUsed e => On(TableEventKind.Ability, e.PlayerId, e.InstanceId) with { RowId = CardRowPresentation.AbilityRowId(e.AbilityId) },
            DamageApplied e => On(TableEventKind.Hit, e.PlayerId, e.InstanceId) with { OtherCardId = e.SourceInstanceId, Amount = e.Amount },
            RemainingHpChanged e => On(TableEventKind.Hit, e.PlayerId, e.InstanceId) with { Amount = e.HpBefore - e.HpAfter },
            KnockoutAvoided e => On(TableEventKind.KnockoutAvoided, e.PlayerId, e.InstanceId) with { RemainingHp = e.RemainingHp },
            DamageHealed e => On(TableEventKind.Healed, e.PlayerId, e.InstanceId) with { Amount = e.Amount },
            DamageMoved e => On(TableEventKind.DamageMoved, e.PlayerId, e.ToInstanceId) with { OtherCardId = e.FromInstanceId, Amount = e.Amount },
            CoinsFlipped e => On(TableEventKind.Coins, e.PlayerId, e.SourceInstanceId) with { Count = e.Coins },
            RecoveryCoinsFlipped e => On(TableEventKind.Coins, e.PlayerId, e.InstanceId) with { Count = e.Results.Count, Statuses = Conditions(e.Status) },
            ConfusionCheck e => On(TableEventKind.Coins, e.PlayerId) with { Count = 1 },
            AttackGateCheck e => On(TableEventKind.Coins, e.PlayerId) with { Count = 1 },
            StatusApplied e => On(TableEventKind.StatusApplied, e.PlayerId, e.InstanceId) with { Statuses = Conditions(e.Status) },
            StatusCleared e => On(TableEventKind.StatusRemoved, e.PlayerId, e.InstanceId) with { Statuses = Conditions(e.Status) },
            StatusRemoved e => On(TableEventKind.StatusRemoved, e.PlayerId, e.InstanceId) with { Statuses = Conditions(e.Status) },
            null => Redacted(evt),
            _ => Still.ContainsKey(evt.Type) ? null : On(TableEventKind.Unknown, null),
        };
    }

    /// <summary>An event with something hidden from this seat: that cards moved and how many, never which.</summary>
    private static TableEventPresentation? Redacted(GameEvent evt)
    {
        if (Still.ContainsKey(evt.Type)) return null;
        string? player = evt.Payload.GetValueOrDefault("playerId") as string;
        int Number(string name) => evt.Payload.GetValueOrDefault(name) is int n ? n : 0;
        var (kind, count) = evt.Type switch
        {
            nameof(CardDrawn) => (TableEventKind.Drawn, 1),
            nameof(CardCreated) => (TableEventKind.Created, 1),
            nameof(SetupPlacement) => (TableEventKind.Placed, 1 + Number("benchCount")),
            nameof(SearchResolved) => (TableEventKind.Found, Number("count")),
            nameof(DeckLooked) => (TableEventKind.Looked, Number("toHand")),
            nameof(CardsShuffledIntoDeck) => (TableEventKind.CardsIntoDeck, Number("count")),
            _ => (TableEventKind.Unknown, 0),
        };
        return new(evt.Seq, player == null ? TableEventKind.Unknown : kind, player) { Count = count };
    }

    private static ImmutableArray<string> Listed(object? cards, string what = "instanceId") => cards is IEnumerable<IReadOnlyDictionary<string, string>> list ? [.. list.Select(c => c.GetValueOrDefault(what)).OfType<string>()] : [];

    private static PocketEngine.Presentation.EnergyType? Type(string? name) => EnergyTypes.TryParse(name, out var type) ? PresentationAdapter.ToView(type) : null;

    private static ImmutableArray<PocketEngine.Presentation.StatusCondition> Conditions(object? names) =>
        [.. (names is string one ? [one] : names as IEnumerable<string> ?? []).Where(n => Enum.TryParse<StatusCondition>(n, true, out _)).Select(n => PresentationAdapter.ToView(Enum.Parse<StatusCondition>(n, true)))];
}
