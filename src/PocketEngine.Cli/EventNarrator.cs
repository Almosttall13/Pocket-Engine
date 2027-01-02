using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Cli;

/// <summary>
/// Turns engine events into the one-line, human-readable log both CLI modes print. Events carry ids and keys; this resolves them to card names.
///
/// <paramref name="viewerId"/> is who is reading the log. Null is the host's own view (the demo games: everything is shown). A player id means the log must not
/// give away what that player may not know: the opponent's draws, searches and opening board are narrated as "a card" until they are public, the same projection
/// the engine describes in EventRedaction (an event with an `audience` is for that player alone).
/// </summary>
public sealed class EventNarrator
{
    private readonly CardDatabase _cardDB;
    private readonly Func<GameView> _table;
    private readonly string? _viewerId;

    /// <param name="table">The game as the host sees it at the moment of the event: used ONLY to turn instance ids of cards the viewer may see into names.</param>
    public EventNarrator(CardDatabase cardDB, Func<GameView> table, string? viewerId = null)
    {
        _cardDB = cardDB;
        _table = table;
        _viewerId = viewerId;
    }

    /// <summary>Whether the viewer may see what an event with this audience carries (no audience, no viewer restriction, or the viewer IS the audience).</summary>
    private bool MayKnow(string? audience) => audience == null || _viewerId == null || _viewerId == audience;

    /// <summary>The same for an event with several audiences (a selection from a hand: its chooser and the hand's owner).</summary>
    private bool MayKnow(IReadOnlyList<string>? audience) => audience == null || _viewerId == null || audience.Contains(_viewerId);

    private string DefName(object? definitionKey) =>
        definitionKey is string key && _cardDB.Has(key) ? _cardDB.Get(key).Name : definitionKey?.ToString() ?? "?";

    private string InstanceName(object? playerId, object? instanceId)
    {
        if (playerId is not string pid || instanceId is not string iid) return "?";
        var table = _table();
        var instance = table.Players.TryGetValue(pid, out var p) ? p.Find(iid) : null;
        return instance != null ? _cardDB.Get(instance.DefinitionKey).Name : "?";
    }

    private string AttackName(string playerId, string attackId, string? fromCardKey = null)
    {
        var active = _table().Player(playerId).Active;
        var key = fromCardKey ?? active?.DefinitionKey;
        if (key == null || !_cardDB.Has(key)) return attackId;
        var attack = _cardDB.Get(key).InPlayPokemon?.Attacks.FirstOrDefault(a => a.Id == attackId);
        return attack?.Name.English is { Length: > 0 } name ? name : attackId;
    }

    /// <summary>" (Weakness +20)", " from Poison", ...: where the damage came from. A plain attack hit has no note.</summary>
    private static string DamageNote(DamageApplied e) => e.WeaknessBonus is { } bonus ? $" (Weakness +{bonus})" : e.Reason switch
    {
        DamageReason.Recoil => " (recoil)", DamageReason.Poison => " from Poison", DamageReason.Burn => " from Burn",
        DamageReason.Ability => " from an Ability", DamageReason.Trainer => " from a Trainer card", DamageReason.Reaction => " from a reaction", _ => "",
    };

    /// <summary>DamageApplied doesn't carry the owning playerId under a consistent key across every call site - find whichever player currently (or formerly) owns the instance.</summary>
    private string? FindOwnerOf(object? instanceId)
    {
        if (instanceId is not string iid) return null;
        return _table().Players.Values.FirstOrDefault(p => p.Find(iid) != null)?.PlayerId;
    }

    /// <summary>"pokemon:ci-4" / "energy:ci-4:fire" (+ count) -> a readable name. Ids are canonical (targeting-schema §2).</summary>
    private string DescribeCandidate(object? candidate)
    {
        if (candidate is not IReadOnlyDictionary<string, object?> c || c.GetValueOrDefault("id") is not string id) return "?";
        int count = c.GetValueOrDefault("count") is int n ? n : 1;
        if (Targeting.CandidateIds.TryPokemon(id, out var pid) || Targeting.CandidateIds.TryCard(id, out pid))
            return InstanceName(FindOwnerOf(pid), pid);
        if (Targeting.CandidateIds.TryAttachedEnergy(id, out var host, out var type))
            return $"{count} {Text.Cap(type)} Energy on {InstanceName(FindOwnerOf(host), host)}";
        return id;
    }

    private string CardList(object? cards)
    {
        var names = (cards as IEnumerable<IReadOnlyDictionary<string, string>> ?? Array.Empty<IReadOnlyDictionary<string, string>>())
            .Select(c => DefName(c.GetValueOrDefault("definitionKey")));
        var list = string.Join(", ", names);
        return list.Length > 0 ? list : "nothing";
    }

    /// <summary>The line for an event, or null when the event is not worth a line (it is implied by another, or it is internal).</summary>
    public string? Narrate(GameEvent evt)
    {
        string Mon(string playerId, string instanceId) => InstanceName(playerId, instanceId);
        string Names(string playerId, IEnumerable<string> ids) => string.Join(", ", ids.Select(id => Mon(playerId, id)));

        return evt.Data switch
        {
            GameStarted e => $"Game started. {e.FirstPlayer} goes first.",
            Mulligan e => $"{e.PlayerId} mulligans (no Basic Pokemon in opening hand) - attempt {e.Attempt}.",

            // An opening board is secret until both players have placed it: until then the opponent only learns THAT it was placed.
            SetupPlacement e when !MayKnow(e.Audience) =>
                $"{e.PlayerId} has placed their opening Pokemon face down ({e.BenchCount} on the Bench).",
            SetupPlacement e =>
                $"{e.PlayerId} places {Mon(e.PlayerId, e.ActiveInstanceId)} as Active" +
                (e.BenchInstanceIds.Any() ? $" and {Names(e.PlayerId, e.BenchInstanceIds)} on the Bench." : "."),
            BoardRevealed e => RevealedBoards(e),

            TurnStarted e => $"\n== Turn {e.TurnNumber}: {e.PlayerId}'s turn (Energy Zone: {(e.EnergyGenerated == null ? "none" : Text.Cap(e.EnergyGenerated))}) ==",
            CardDrawn e when !MayKnow(e.Audience) => $"{e.PlayerId} draws a card.",
            CardDrawn e => $"{e.PlayerId} draws {Mon(e.PlayerId, e.InstanceId)}.",
            CardCreated e when !MayKnow(e.Audience) => $"{e.PlayerId} gets a {e.Tag} card.",
            CardCreated e => $"{e.PlayerId} gets a {e.Tag} card: {Mon(e.PlayerId, e.InstanceId)}.",
            DrawBlockedHandFull e => $"{e.PlayerId}: hand full ({e.Limit}); unable to draw cards.",
            DrawDiscardedHandFull e => $"{e.PlayerId}: hand full ({e.Limit}); {Mon(e.PlayerId, e.InstanceId)} is discarded instead of drawn.",
            DrawFailedEmptyDeck e => $"{e.PlayerId}'s deck is empty - no card drawn.",
            DeckShuffled e => $"  -> {e.PlayerId} shuffles their deck.",
            HandShuffledIntoDeck e => $"  -> {e.PlayerId} shuffles their hand ({e.Count} card(s)) into their deck.",
            CardsDiscarded { PlayerId: { } who } e => $"  -> {who} discards {e.Count} card(s).",
            PokemonPlayed e => $"{e.PlayerId} plays {DefName(e.DefinitionKey)} {(e.FromTrainer is true ? "onto the Bench as a Pokemon" : "onto the Bench")}.",
            PokemonDiscarded e => $"  -> {e.PlayerId} discards {DefName(e.DefinitionKey)} from play.",
            PokemonReturned e => $"  -> {Mon(e.PlayerId, e.InstanceId)} returns to {e.PlayerId}'s {e.Destination}.",
            PokemonDevolved e => $"  -> {Mon(e.PlayerId, e.InstanceId)} devolves ({DefName(e.RemovedDefinitionKey)} returns to {e.PlayerId}'s hand).",
            RemainingHpChanged e => $"  -> {Mon(e.PlayerId, e.InstanceId)}'s remaining HP goes from {e.HpBefore} to {e.HpAfter}.",
            DamageMoved e => $"  -> {e.Amount} damage moves from {Mon(e.PlayerId, e.FromInstanceId)} to {Mon(e.PlayerId, e.ToInstanceId)}.",
            DenialApplied { InstanceId: { Length: > 0 } id } e => $"  -> {Mon(e.PlayerId, id)} is denied: {e.Kind}.",
            DenialApplied e => $"  -> {e.PlayerId} is denied: {e.Kind}.",
            ActionDenied e => $"  -> {e.PlayerId} is denied ({e.Kind}) - nothing happens.",
            AttackGateCheck e => $"  -> {e.PlayerId} flips a coin to attack: {(e.Succeeded ? "heads" : "tails")}.",
            AttackFailedDenial e => $"  -> {e.PlayerId}'s attack doesn't happen.",
            EffectPrevented e => $"  -> the effects of the attack on {Mon(e.PlayerId, e.InstanceId)} are prevented!",
            PokemonEvolved e => $"{e.PlayerId} evolves {DefName(e.PreviousDefinitionKey)} into {DefName(e.NewDefinitionKey)}!",
            EffectsEnded e => $"  -> the effects on {Mon(e.PlayerId, e.InstanceId)} end.",
            EnergyAttached e => $"{e.PlayerId} attaches {Text.Cap(e.EnergyType ?? "?")} Energy to {Mon(e.PlayerId, e.InstanceId)} (from {Text.Source(e.Source)}).",
            EnergyDiscarded e => $"  -> {Mon(e.PlayerId, e.InstanceId)} discards {e.Count} {(e.EnergyType == "all" ? "Energy (all types)" : $"{Text.Cap(e.EnergyType ?? "?")} Energy")}.",
            EnergyMoved e => $"  -> {e.Count} {Text.Cap(e.EnergyType ?? "?")} Energy moved onto {Mon(e.PlayerId, e.DestinationInstanceId)}.",
            TrainerPlayed e => $"{e.PlayerId} plays {DefName(e.DefinitionKey)} ({e.Kind.Wire()}).",
            ToolAttached e => $"  -> {DefName(e.DefinitionKey)} is attached to {Mon(e.PlayerId, e.InstanceId)}.",
            StadiumDiscarded e => $"  -> {DefName(e.DefinitionKey)} is discarded (replaced by another Stadium).",
            AbilityUsed e => $"{e.PlayerId}'s {Mon(e.PlayerId, e.InstanceId)} uses its ability.",

            CardTaken e => $"  -> {e.PlayerId} takes {DefName(e.DefinitionKey)} from {e.FromPlayerId}'s discard pile.",
            SearchResolved e when !MayKnow(e.Audience) => $"  -> {e.PlayerId} finds {e.Count} card(s) in their deck.",
            SearchResolved { Found: IEnumerable<string> found } e when found.Any() => $"  -> {e.PlayerId} finds {Names(e.PlayerId, found)}.",
            SearchResolved e => $"  -> {e.PlayerId} finds nothing.",
            HandRevealed { Partial: true } e => MayKnow(e.Audience) ? $"  -> {e.ViewerId} looks at {e.Count} card(s) of {e.PlayerId}'s hand: {CardList(e.Cards)}." : $"  -> {e.ViewerId} looks at {e.Count} card(s) of {e.PlayerId}'s hand.",
            HandRevealed e when MayKnow(e.Audience) => $"  -> {e.PlayerId}'s hand is shown to {e.ViewerId}: {CardList(e.Cards)}.",
            HandRevealed e => $"  -> {e.PlayerId}'s hand ({e.Count} card(s)) is shown to {e.ViewerId}.",
            DeckRevealed e => $"  -> {e.PlayerId} reveals {e.Count} card(s) in their deck: {CardList(e.Cards)}.",
            CardsRevealed e => $"  -> {e.PlayerId} reveals {e.Count} card(s) from their hand: {CardList(e.Cards)}.",
            DeckLooked e when MayKnow(e.Audience) => $"  -> {e.ViewerId} looks at the top of {e.PlayerId}'s deck: {CardList(e.Cards)}.",
            DeckLooked e => $"  -> {e.ViewerId} looks at the top {e.Count} card(s) of {e.PlayerId}'s deck.",

            RetreatDeclared e => $"{e.PlayerId} retreats to {Mon(e.PlayerId, e.NewActiveInstanceId)}.",
            AttackDeclared e => $"{e.PlayerId}'s {Mon(e.PlayerId, e.AttackerInstanceId)} attacks with {AttackName(e.PlayerId, e.AttackId, e.FromCardKey)}!",
            AttackCopied e => $"  -> it copies {AttackName(e.PlayerId, e.AttackId, e.FromCardKey)}!",
            ConfusionCheck e => e.Succeeded ? "  -> confusion check: succeeds." : "  -> confusion check: fails!",
            RecoveryCoinsFlipped e => $"  -> {Mon(e.PlayerId, e.InstanceId)} flips {e.Results.Count} coin(s) to recover from {e.Status}: {e.Results.Count(heads => heads)} heads.",
            AttackFailedConfusion e => $"  -> {e.PlayerId}'s attack fails due to confusion!",
            CoinsFlipped e => $"  -> flips {e.Coins} coin(s): {e.Heads} heads.",
            DamageApplied e => $"  -> {InstanceName(FindOwnerOf(e.InstanceId), e.InstanceId)} takes {e.Amount} damage{DamageNote(e)}.",
            DamageHealed e => $"  -> {Mon(e.PlayerId, e.InstanceId)} heals {e.Amount} damage.",
            StatusApplied e => $"  -> {Mon(e.PlayerId, e.InstanceId)} is now {e.Status}.",
            StatusCleared e => $"  -> {Mon(e.PlayerId, e.InstanceId)} recovers from {e.Status}.",
            ReactionTriggered e => $"  -> {Mon(e.PlayerId, e.InstanceId)}'s reaction triggers ({e.Event}).",
            SpotMarked e => $"  -> {e.SourcePlayerId} marks {e.PlayerId}'s {e.Spot} spot (now {Mon(e.PlayerId, e.InstanceId)}){(e.Turn is { } t ? $" for turn {t}" : "")}.",
            SpotReactionTriggered e => e.InstanceId == null ? $"  -> {e.PlayerId}'s marked {e.Spot} spot is empty: nothing happens." : $"  -> the reaction on {e.PlayerId}'s {e.Spot} spot triggers on {Mon(e.PlayerId, e.InstanceId)} ({e.Event}).",

            // The interactive host asks the question itself; the demo logs that a choice was needed.
            ChoicePending e => _viewerId == null ? $"{e.PlayerId} must make a choice: {e.Prompt}" : null,
            TargetsSelected e when !MayKnow(e.Audience) => $"  -> {e.Chooser ?? "a player"} makes a selection from hidden cards.",
            TargetsSelected { Selected: IEnumerable<Dictionary<string, object?>> picked } e =>
                $"  -> {e.Resolution switch { "random" => "randomly selected", "auto" => "only one valid target, selected automatically", _ => $"{e.Chooser} selects" }}: " +
                $"{string.Join(", ", picked.Select(DescribeCandidate))}.",
            PokemonKnockedOut e => $"*** {DefName(e.DefinitionKey)} ({e.PlayerId}) was knocked out! ***",
            PointAwarded e => $"{e.PlayerId} now has {e.Points} point(s).",
            ActiveSwitched e => $"{e.PlayerId}'s {Mon(e.PlayerId, e.BenchedInstanceId)} switches with {Mon(e.PlayerId, e.InstanceId)}.",
            ActivePromoted e => $"{e.PlayerId} promotes {Mon(e.PlayerId, e.InstanceId)} to Active.",
            EnergyPreviewUpdated e => $"  {e.PlayerId}'s Energy Zone will generate {Text.Cap(e.EnergyType)} next.",
            NextEnergyChanged e => $"  {e.PlayerId}'s next Energy is changed to {Text.Cap(e.EnergyType)}.",
            TurnEnded => null, // implied by the next TurnStarted
            GameEnded { WinnerId: null } e => $"\n*** GAME OVER: a draw ({e.Reason.Wire()}) ***",
            GameEnded e => $"\n*** GAME OVER: {e.WinnerId} wins ({e.Reason.Wire()}) ***",
            _ => null,
        };
    }

    /// <summary>
    /// When the boards are revealed. The host's own log already showed each placement as it was made; a player's log showed only their own, so the opponent's
    /// opening Pokemon are announced here, at the moment they become public.
    /// </summary>
    private string RevealedBoards(BoardRevealed e)
    {
        const string header = "-- Both players reveal their boards --";
        if (_viewerId == null || e.Placements == null) return header;
        var lines = e.Placements
            .Where(p => p.GetValueOrDefault("playerId") is string who && who != _viewerId)
            .Select(p =>
            {
                var who = (string)p["playerId"]!;
                var bench = (p.GetValueOrDefault("benchInstanceIds") as IEnumerable<string> ?? Array.Empty<string>()).ToList();
                return $"{who} starts with {Mon(who, p.GetValueOrDefault("activeInstanceId") as string ?? "")} as Active" +
                       (bench.Count > 0 ? $" and {string.Join(", ", bench.Select(id => Mon(who, id)))} on the Bench." : ".");

                string Mon(string pid, string iid) => InstanceName(pid, iid);
            });
        return string.Join("\n", new[] { header }.Concat(lines));
    }
}

/// <summary>Small text helpers shared by the narrator and the interactive screens.</summary>
public static class Text
{
    /// <summary>"fire" -> "Fire".</summary>
    public static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>The wire name of where an Energy came from, as words ("energyZone" -> "the Energy Zone").</summary>
    public static string Source(string? source) => source switch
    {
        "energyZone" => "the Energy Zone",
        "discardPile" => "the discard pile",
        null => "an effect",
        _ => source,
    };
}
