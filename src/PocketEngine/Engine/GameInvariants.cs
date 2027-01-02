using System.Text.RegularExpressions;
using PocketEngine.Continuations;
using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>Thrown when the game state breaks a rule that no sequence of legal actions can break: a bug in the engine (or a corrupted save), never a player's mistake.</summary>
public sealed class InvariantViolation : Exception
{
    public IReadOnlyList<string> Problems { get; }

    public InvariantViolation(IReadOnlyList<string> problems, string? context = null)
        : base((context == null ? "" : context + ": ") + string.Join("; ", problems))
    {
        Problems = problems;
    }
}

/// <summary>
/// The things that must be true of a <see cref="GameState"/> at every moment the engine hands control back - after setup, after every action, after loading a save.
/// A pure function of the state (and the card database / ruleset): it changes nothing and says every problem it finds, so one broken state reports all its symptoms.
///
/// What is checked: the shape of the game (two players, ids, turn order, status/phase), that every card exists exactly once somewhere and in its owner's
/// hands, that each zone holds what it may (a Bench of at most BenchSize Pokemon, no Pokemon at 0 HP once things have settled, Energy types that exist, statuses that exist
/// and do not contradict each other), and that the pending-choice machinery is consistent (a question is outstanding exactly when something waits for its answer).
/// <see cref="InvariantMonitor"/> adds the one check that needs history: no player ever gains or silently loses cards.
/// </summary>
public static class GameInvariants
{
    private static readonly StatusCondition[] ExclusiveConditions = { StatusCondition.Asleep, StatusCondition.Paralyzed, StatusCondition.Confused };
    private static readonly Regex EngineId = new(@"^ci-(\d+)$", RegexOptions.Compiled);

    /// <summary>Every problem found, empty when the state is sound. `maxHp` supplies a Pokemon's current maximum HP (the engine passes one that includes Tools such as Giant Cape); without it the card's printed HP is used.</summary>
    public static List<string> Check(GameState s, CardDatabase db, Ruleset rules, Func<CardInstance, int>? maxHp = null)
    {
        var problems = new List<string>();
        void Bad(string message) => problems.Add(message);

        // ---------------------------------------------------------------- the shape of the game
        if (!Enum.IsDefined(s.Status)) Bad($"unknown game status '{s.Status.Wire()}'");
        if (s.Players.Count != SetupValidator.PlayersPerGame) Bad($"{s.Players.Count} players (a game has {SetupValidator.PlayersPerGame})");
        foreach (var (key, p) in s.Players) if (key != p.PlayerId) Bad($"player stored under '{key}' calls itself '{p.PlayerId}'");
        if (s.TurnOrder.Count != s.Players.Count || s.TurnOrder.Distinct().Count() != s.TurnOrder.Count || s.TurnOrder.Any(id => !s.Players.ContainsKey(id)))
            Bad($"turn order [{string.Join(",", s.TurnOrder)}] is not each player exactly once");
        if (s.TurnNumber < 0) Bad($"turn number {s.TurnNumber}");

        bool settled = s.Status == GameStatus.InProgress && s.PendingChoice == null; // nothing is mid-resolution
        if (s.Status == GameStatus.InProgress)
        {
            if (s.ActivePlayerId == null || !s.Players.ContainsKey(s.ActivePlayerId)) Bad($"in progress, but the active player is '{s.ActivePlayerId}'");
            if (s.Phase == null || !Enum.IsDefined(s.Phase.Value)) Bad($"in progress, but the phase is '{(s.Phase?.Wire() ?? "none")}'");
            if (s.TurnNumber < 1) Bad("in progress, but no turn has started");
        }
        if (s.Status == GameStatus.Finished)
        {
            if (s.WinnerId != null && !s.Players.ContainsKey(s.WinnerId)) Bad($"winner '{s.WinnerId}' is not a player");
            if (s.PendingChoice != null) Bad("the game is over but a choice is still pending");
            if (!s.Continuations.IsEmpty) Bad("the game is over but work is still waiting to run");
        }
        if (s.Status == GameStatus.Finished && s.WinnerId == null)
        {
            // A draw is every player having won at once (each reached the winning points or left the other with no Pokemon), or the turn limit being reached.
            if (s.WinReason is not (WinReason.Points or WinReason.NoPokemonToPromote or WinReason.TurnLimit)) Bad($"a draw by '{s.WinReason?.Wire() ?? "no reason"}': only points, an empty board or the turn limit can draw a game");
            if (s.WinReason == WinReason.TurnLimit && !(rules.Turn.MaxTurns is { } limit && s.TurnNumber >= limit)) Bad($"a draw by the turn limit at turn {s.TurnNumber}, but the ruleset's limit is {(rules.Turn.MaxTurns?.ToString() ?? "none")}");
            foreach (var p in s.Players.Values.Where(_ => s.WinReason != WinReason.TurnLimit))
            {
                var other = s.Players.Values.First(o => o.PlayerId != p.PlayerId);
                if (p.Points < rules.Win.PointsToWin && (other.Active != null || other.Bench.Count > 0)) Bad($"a draw, but {p.PlayerId} neither reached {rules.Win.PointsToWin} points nor left {other.PlayerId} with no Pokemon");
            }
        }
        if (s.Status != GameStatus.Finished && s.WinnerId != null) Bad($"a winner ('{s.WinnerId}') is recorded but the game is {s.Status.Wire()}");

        // ---------------------------------------------------------------- pending work
        var stack = s.Continuations;
        if ((s.PendingChoice != null) != (stack.Awaiting != null)) Bad(s.PendingChoice != null ? "a choice is pending but nothing is waiting for its answer" : "something waits for an answer but no choice is pending");
        if (stack.Deferred.Count != 0) Bad($"{stack.Deferred.Count} step-local frame(s) were not committed");
        if (s.PendingChoice == null && stack.Frames.Count != 0 && s.Status == GameStatus.InProgress) Bad($"{stack.Frames.Count} frame(s) are queued but no choice is pending, so nothing will ever run them");
        if (s.PendingChoice != null && !s.Players.ContainsKey(s.PendingChoice.PlayerId)) Bad($"the pending choice is for '{s.PendingChoice.PlayerId}', who is not a player");
        if (s.ChoiceSequence < 0 || s.InstanceSequence < 0) Bad("a counter is negative");
        CheckFrames(s, db, Bad);

        // ---------------------------------------------------------------- cards: each exists once, with its owner
        var seen = new Dictionary<string, string>(StringComparer.Ordinal); // instance id -> where
        void Place(CardInstance? c, string where, string ownerId)
        {
            if (c == null) return;
            if (string.IsNullOrEmpty(c.InstanceId)) { Bad($"a card in {where} has no id"); return; }
            if (seen.TryGetValue(c.InstanceId, out var other)) Bad($"card {c.InstanceId} is in two places: {other} and {where}");
            else seen[c.InstanceId] = where;
            if (!db.Has(c.DefinitionKey)) Bad($"card {c.InstanceId} in {where} is an unknown definition '{c.DefinitionKey}'");
            if (c.OwnerId != ownerId) Bad($"card {c.InstanceId} in {where} is owned by '{c.OwnerId}'");
            var m = EngineId.Match(c.InstanceId);
            if (m.Success && long.Parse(m.Groups[1].Value) > s.InstanceSequence)
                Bad($"card {c.InstanceId} is numbered beyond the game's counter ({s.InstanceSequence}): the next new card would reuse an id");
        }

        foreach (var p in s.Players.Values)
        {
            foreach (var c in p.Deck) Place(c, $"{p.PlayerId}'s deck", p.PlayerId);
            foreach (var c in p.Hand) Place(c, $"{p.PlayerId}'s hand", p.PlayerId);
            foreach (var c in p.Discard) Place(c, $"{p.PlayerId}'s discard pile", p.PlayerId);
            Place(p.Active, $"{p.PlayerId}'s Active spot", p.PlayerId);
            foreach (var c in p.Bench) Place(c, $"{p.PlayerId}'s Bench", p.PlayerId);
        }
        foreach (var (card, owner) in InFlightCards(s)) Place(card, $"{owner}'s card being played", owner);
        if (s.StadiumInPlay != null)
        {
            if (seen.TryGetValue(s.StadiumInPlay.InstanceId, out var where)) Bad($"the Stadium {s.StadiumInPlay.InstanceId} is also in {where}");
            if (!db.Has(s.StadiumInPlay.DefinitionKey)) Bad($"the Stadium is an unknown definition '{s.StadiumInPlay.DefinitionKey}'");
            if (s.StadiumInPlay.AbilityUsedOnTurn?.Keys.Any(k => !s.Players.ContainsKey(k)) == true) Bad("the Stadium records an ability use by someone who is not a player");
            if (!s.Players.ContainsKey(s.StadiumInPlay.OwnerId)) Bad($"the Stadium is owned by '{s.StadiumInPlay.OwnerId}', who is not a player");
        }

        // ---------------------------------------------------------------- every card is accounted for, card by card
        foreach (var m in s.Players.Values.SelectMany(p => p.Deck.Concat(p.Hand).Concat(p.Discard).Concat(p.AllBoardPokemon())))
        {
            if (m.Under.Count == 0 ? m.TopCardId != m.InstanceId : m.Under[0].InstanceId != m.InstanceId)
                Bad($"card {m.InstanceId}: the bottom of its stack must be itself (stack bottom '{(m.Under.Count == 0 ? m.TopCardId : m.Under[0].InstanceId)}')");
        }
        var physical = new Dictionary<string, string>(StringComparer.Ordinal); // card id -> player, over EVERY physical card in the game
        foreach (var p in s.Players.Values)
            foreach (var c in CardsOf(s, p.PlayerId))
                if (!physical.TryAdd(c.InstanceId, p.PlayerId)) Bad($"card {c.InstanceId} is on the table twice (once for {physical[c.InstanceId]}, once for {p.PlayerId})");
        foreach (var p in s.Players.Values) CheckCardRegister(s, db, rules, p, Bad);

        // ---------------------------------------------------------------- each player's zones
        foreach (var p in s.Players.Values)
        {
            string who = p.PlayerId;
            if (p.Points < 0) Bad($"{who} has {p.Points} points");
            // Points: exactly what the opponent's Pokemon conceded (a knockout is worth what its card says), and once nothing is left running, a player at the win
            // has ended the game. (While something is still running, a player may be at the win: the game end is settled when the attack, Checkup or effect is over.)
            int win = rules.Win.PointsToWin;
            bool nothingRunning = s.PendingChoice == null && s.Continuations.IsEmpty;
            if (s.Status == GameStatus.InProgress && nothingRunning && p.Points >= win) Bad($"{who} has {p.Points} points (the win is at {win}) but the game is still {s.Status.Wire()}");
            if (s.Status == GameStatus.Finished && s.WinReason == WinReason.Points && s.WinnerId != null && p.PlayerId != s.WinnerId && p.Points >= win) Bad($"{who} has {p.Points} points but lost a game won on points");
            if (s.Status == GameStatus.Finished && s.WinReason == WinReason.DeckEmpty && p.PlayerId != s.WinnerId && p.Deck.Count != 0) Bad($"{who} lost to an empty deck ({s.WinReason?.Wire()}) but still holds {p.Deck.Count} cards in it");
            if (s.Status == GameStatus.Finished && s.WinReason == WinReason.DeckEmpty && !rules.Win.MillingIsLoss && !rules.Win.DrawingFromEmptyDeckIsLoss) Bad("won on an empty deck, but the ruleset has no such loss (win.millingIsLoss)");
            if (p.RetreatsThisTurn < 0 || p.RetreatsThisTurn > rules.Turn.RetreatsPerTurn) Bad($"{who} has retreated {p.RetreatsThisTurn} times this turn (limit {rules.Turn.RetreatsPerTurn})");
            if (s.Status == GameStatus.Finished && s.WinReason == WinReason.Points && p.PlayerId == s.WinnerId && p.Points < win) Bad($"{who} won on points with only {p.Points} (the win is at {win})");
            int conceded = s.Players.Values.Where(o => o.PlayerId != p.PlayerId).Sum(o => o.PointsConceded);
            if (p.Points != conceded) Bad($"{who} has {p.Points} points but their opponent's Pokemon have conceded {conceded}: a point was given or taken away other than by a knockout");
            if (rules.HandLimit is { } handLimit && p.Hand.Count > handLimit) Bad($"{who}'s hand holds {p.Hand.Count} cards (limit {handLimit})");
            if (p.Bench.Count > rules.Board.BenchSize) Bad($"{who}'s Bench holds {p.Bench.Count} Pokemon (limit {rules.Board.BenchSize})");
            else if (p.Bench.Width > rules.Board.BenchSize) Bad($"{who} has a Pokemon in Bench slot {p.Bench.Width - 1}, past the Bench's last slot ({rules.Board.BenchSize - 1})");

            bool activeMayBeEmpty = s.Status == GameStatus.Finished || s.PendingChoice != null || !s.Continuations.IsEmpty || (s.Status == GameStatus.Setup && !p.SetupReady);
            if (p.Active == null && !activeMayBeEmpty) Bad($"{who} has no Active Pokemon");
            if (s.Status == GameStatus.Setup)
            {
                if (p.SetupReady && p.Active == null) Bad($"{who} is marked ready but has no Active Pokemon");
                if (!p.SetupReady && (p.Active != null || p.Bench.Count > 0)) Bad($"{who} has Pokemon in play but has not finished setup");
            }
            // (a player may concede before setup is done, so a game finished by a concede may have players who never placed)
            else if (!p.SetupReady && !(s.Status == GameStatus.Finished && s.WinReason == WinReason.Concede)) Bad($"the game is {s.Status.Wire()} but {who} never finished setup");

            foreach (var (mon, where) in p.AllBoardPokemon().Select(m => (m, ReferenceEquals(m, p.Active) ? "Active" : "Benched")))
            {
                string name = $"{who}'s {where} {mon.InstanceId}";
                if (!db.Has(mon.DefinitionKey)) continue; // reported above
                var def = db.Get(mon.DefinitionKey);
                if (def.InPlayPokemon == null) { Bad($"{name} ({def.Name}) is not a Pokemon"); continue; }
                if (mon.Damage < 0) Bad($"{name} has {mon.Damage} damage");
                int hp = maxHp?.Invoke(mon) ?? def.InPlayPokemon.Hp;
                if (settled && mon.Damage >= hp) Bad($"{name} ({def.Name}) has {mon.Damage} damage on {hp} HP and was not Knocked Out");
                foreach (var e in mon.AttachedEnergy) if (!EnergyTypes.IsKnown(e)) Bad($"{name} has '{e}' Energy, which is not an Energy type");
                foreach (var t in mon.AttachedTools) if (!db.Has(t.DefinitionKey)) Bad($"{name} has an unknown Tool '{t.DefinitionKey}'");
                int toolLimit = Math.Max(rules.Board.EffectiveToolsPerPokemon, db.PrintedToolSlots(mon.DefinitionKey));
                if (mon.AttachedTools.Count > toolLimit) Bad($"{name} holds {mon.AttachedTools.Count} Tools (limit {toolLimit})");
                if (mon.AsleepRecoveryCoins is < 0 or > 10) Bad($"{name} has {mon.AsleepRecoveryCoins} recovery coins for Asleep");
                if (mon.PoisonDamage is < 0 or > 200) Bad($"{name} has {mon.PoisonDamage} as its own Poison damage");
                if (mon.PoisonDamage != 0 && !mon.StatusConditions.Contains(StatusCondition.Poisoned)) Bad($"{name} keeps {mon.PoisonDamage} Poison damage but is not Poisoned");
                foreach (var c in mon.StatusConditions) if (!Enum.IsDefined(c)) Bad($"{name} has unknown condition '{(int)c}'");
                if (mon.StatusConditions.Count(c => ExclusiveConditions.Contains(c)) > 1) Bad($"{name} has conflicting conditions [{string.Join(",", mon.StatusConditions.Select(c => c.Camel()))}]");
                if (where == "Benched" && rules.StatusConditions.ClearOnBench && mon.StatusConditions.Count > 0)
                    Bad($"{name} is on the Bench with [{string.Join(",", mon.StatusConditions.Select(c => c.Camel()))}], which leaving the Active spot clears");
            }
            foreach (var e in p.EnergyDiscard) if (!EnergyTypes.IsKnown(e)) Bad($"{who}'s Energy discard pile holds '{e}', which is not an Energy type");
            if (p.NextEnergy != null && !EnergyTypes.IsKnown(p.NextEnergy)) Bad($"{who}'s next Energy is '{p.NextEnergy}', which is not an Energy type");
            if (p.NextEnergyOverride != null && !EnergyTypes.IsKnown(p.NextEnergyOverride)) Bad($"{who}'s changed next Energy is '{p.NextEnergyOverride}', which is not an Energy type");
            // The preview may be any known Energy type (Porygon-Z picks from its own list, which need not be the deck's). It exists only under the rule, and from the end of setup on a real game always has one.
            if (p.EnergyPreview != null && !EnergyTypes.IsKnown(p.EnergyPreview)) Bad($"{who}'s Energy Preview is '{p.EnergyPreview}', which is not an Energy type");
            if (p.EnergyPreview != null && !rules.Turn.EnergyPreview) Bad($"{who} has an Energy Preview ({p.EnergyPreview}) but the ruleset has none");
            if (rules.Turn.EnergyPreview && !s.Scenario && s.Status != GameStatus.Setup && p.EnergyPreview == null && p.EnergyTypes.Count > 0) Bad($"{who} has no Energy Preview, but setup is over and the ruleset shows one");
            foreach (var e in p.QueuedEnergy) if (!EnergyTypes.IsKnown(e)) Bad($"{who}'s queued Energy holds '{e}', which is not an Energy type");
            if (p.QueuedEnergy.Count > 0 && p.NextEnergy == null) Bad($"{who} has Energy queued in the Energy Zone but none ready to attach");
            if (p.EnergyAttachedThisTurn < 0 || p.EnergyAttachedThisTurn > rules.Turn.EnergyPerTurn) Bad($"{who} has attached {p.EnergyAttachedThisTurn} Energy this turn (limit {rules.Turn.EnergyPerTurn})");
            if (p.EnergyTypes.Count == 0) Bad($"{who} has no Energy types");
        }
        return problems;
    }

    /// <summary>
    /// Every waiting frame must refer to things that exist: its players, its cards, and (for an effect list) a list that resolves from the card database. A frame
    /// that does not would fail when it RUNS - possibly many turns after the save that carried it. Checking here means a bad save is refused at load.
    /// </summary>
    private static void CheckFrames(GameState s, CardDatabase db, Action<string> bad)
    {
        var stack = s.Continuations;
        var all = new List<(Continuation Frame, string Where)>();
        if (stack.Awaiting != null) all.Add((stack.Awaiting, "the frame awaiting an answer"));
        for (int i = 0; i < stack.Frames.Count; i++) all.Add((stack.Frames[i], $"queued frame {i}"));
        for (int i = 0; i < stack.Deferred.Count; i++) all.Add((stack.Deferred[i], $"step-local frame {i}"));

        void Player(string id, string what) { if (!s.Players.ContainsKey(id)) bad($"{what} is for '{id}', who is not a player"); }
        foreach (var (frame, where) in all)
        {
            string name = $"{where} ({frame.GetType().Name})";
            switch (frame)
            {
                case PromotionFrame p:
                    Player(p.PlayerId, name);
                    if (string.IsNullOrEmpty(p.ContextId)) bad($"{name} has no choice id");
                    if (ReferenceEquals(frame, stack.Awaiting) && s.PendingChoice != null && (s.PendingChoice.ContextId != p.ContextId || s.PendingChoice.PlayerId != p.PlayerId))
                        bad($"{name} is for choice '{p.ContextId}' of '{p.PlayerId}', but the pending choice is '{s.PendingChoice.ContextId}' of '{s.PendingChoice.PlayerId}'");
                    break;
                case PromotionRequestFrame r: Player(r.PlayerId, name); break;
                case TriggerOfferFrame o:
                    Player(o.PlayerId, name);
                    if (string.IsNullOrEmpty(o.AbilityId)) bad($"{name} names no ability");
                    break;
                case AttackOverFrame a: Player(a.PlayerId, name); if (a.Then != null) Player(a.Then.PlayerId, name); break;
                case SecondAttackFrame a: Player(a.PlayerId, name); break;
                case TurnEndFrame t: Player(t.PlayerId, name); break;
                case StartTurnFrame t: Player(t.PlayerId, name); break;
                case KnockoutFrame k:
                    Player(k.PlayerId, name);
                    if (s.Players.TryGetValue(k.PlayerId, out var owner) && owner.AllBoardPokemon().All(m => m.InstanceId != k.InstanceId))
                        bad($"{name} is for {k.InstanceId}, which is not on {k.PlayerId}'s board");
                    break;
                case EffectsFrame e:
                    Player(e.Context.ActingPlayerId, name);
                    if (e.StartIndex < 0) bad($"{name} starts at effect {e.StartIndex}");
                    try
                    {
                        var effects = e.List.Resolve(db);
                        if (e.StartIndex > effects.Count) bad($"{name} starts at effect {e.StartIndex} (the `{e.List.Kind}` list of {e.List.DefinitionKey} has only {effects.Count}); its start is past the end");
                    }
                    catch (Exception ex) when (ex is KeyNotFoundException or NullReferenceException or InvalidOperationException)
                    {
                        bad($"{name} runs the `{e.List.Kind}` effects of {e.List.DefinitionKey}{(e.List.Id != null ? "/" + e.List.Id : "")}, which do not exist ({ex.GetType().Name})");
                    }
                    var fu = e.FollowUp;
                    if (fu.Kind == FollowUpKind.DiscardTrainerCard && (fu.CardInstanceId == null || fu.DefinitionKey == null || !db.Has(fu.DefinitionKey)))
                        bad($"{name} will discard a Trainer card it cannot identify ({fu.CardInstanceId}, {fu.DefinitionKey})");
                    if (fu.Kind == FollowUpKind.MarkStadiumUsed && fu.CardInstanceId == null) bad($"{name} will mark a Stadium used without saying which");
                    if (fu.Kind == FollowUpKind.MarkAbilityUsed && (fu.CardInstanceId == null || fu.AbilityId == null))
                        bad($"{name} will mark an ability used without saying which");
                    break;
            }
        }
    }

    /// <summary>Cards that have left their zone but are not yet anywhere else: a Trainer card being played sits in a waiting frame until its effects finish and it is discarded.</summary>
    internal static IEnumerable<(CardInstance Card, string Owner)> InFlightCards(GameState s)
    {
        var frames = s.Continuations.Frames.Concat(s.Continuations.Deferred);
        if (s.Continuations.Awaiting != null) frames = frames.Append(s.Continuations.Awaiting);
        foreach (var f in frames)
            if (f is EffectsFrame { FollowUp: { Kind: FollowUpKind.DiscardTrainerCard } fu } ef && fu.CardInstanceId != null && fu.DefinitionKey != null)
                yield return (CardInstance.Restore(fu.CardInstanceId, fu.DefinitionKey, ef.Context.ActingPlayerId), ef.Context.ActingPlayerId);
    }


    /// <summary>
    /// One player's card register against the cards they hold: nothing lost, nothing from nowhere, nothing turned into another card, no id twice, and a legal deck to begin with.
    /// Rentals (`RentalRegister`) are the cards the player made in the game; they are accounted for there and never in the deck register.
    /// </summary>
    private static void CheckCardRegister(GameState s, CardDatabase db, Ruleset rules, PlayerState p, Action<string> bad)
    {
        string who = p.PlayerId;
        foreach (var under in p.Deck.Concat(p.Hand).Concat(p.Discard).Concat(p.AllBoardPokemon()).SelectMany(m => m.Under))
            if (!db.Has(under.DefinitionKey)) bad($"{who} has an unknown card '{under.DefinitionKey}' under a Pokemon");
        if (p.CardRegister.Count == 0)
        {
            bad($"{who} has no card register: the cards they brought are not recorded");
            return;
        }

        var registered = new Dictionary<string, CardRef>(StringComparer.Ordinal);
        foreach (var c in p.CardRegister)
            if (!registered.TryAdd(c.InstanceId, c)) bad($"{who}'s card register lists {c.InstanceId} twice");

        // A real game's decks were legal when it started, and the register is what they were: still legal, or the save was tampered with.
        if (!s.Scenario)
        {
            if (p.CardRegister.Count != rules.Deck.Size) bad($"{who}'s card register has {p.CardRegister.Count} cards; a deck has exactly {rules.Deck.Size}");
            var tooMany = p.CardRegister.Where(c => db.Has(c.DefinitionKey)).GroupBy(c => db.Get(c.DefinitionKey).Name, StringComparer.Ordinal).Where(g => g.Count() > rules.Deck.MaxCopiesPerCard);
            foreach (var g in tooMany) bad($"{who}'s card register has {g.Count()} cards named '{g.Key}'; the limit is {rules.Deck.MaxCopiesPerCard}");
        }

        var held = CardsOf(s, who).GroupBy(c => c.InstanceId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var rentals = p.RentalRegister ?? new List<CardRef>();
        foreach (var r in rentals)
        {
            if (registered.ContainsKey(r.InstanceId)) bad($"{who}'s rental {r.InstanceId} is also in the card register");
            if (!db.Has(r.DefinitionKey)) bad($"{who} made a rental of unknown card '{r.DefinitionKey}'");
        }
        if (rentals.Select(r => r.InstanceId).Distinct(StringComparer.Ordinal).Count() != rentals.Count) bad($"{who}'s rental register lists a card twice");
        var rentalIds = rentals.Select(r => r.InstanceId).ToHashSet(StringComparer.Ordinal);

        static List<CardRef> InIdOrder(IEnumerable<CardRef> cards) => cards.OrderBy(c => c.InstanceId, StringComparer.Ordinal).ToList();
        // Cards that changed player (Thieving Machine): the first owner's register still lists them, and says they are given away; the taker lists them as taken. Both sides must agree.
        var opponent = s.Players.Values.FirstOrDefault(o => o.PlayerId != who);
        var givenAway = (p.GivenAwayCardIds ?? new List<string>()).ToHashSet(StringComparer.Ordinal);
        var taken = (p.TakenCards ?? new List<CardRef>()).ToList();
        if (givenAway.Count != (p.GivenAwayCardIds?.Count ?? 0)) bad($"{who}'s list of given-away cards names a card twice");
        foreach (var id in givenAway)
        {
            if (!registered.ContainsKey(id)) bad($"{who} gave away {id}, which is not one of the cards they brought");
            if (held.ContainsKey(id)) bad($"{who} gave away {id}, but still holds it");
            if (opponent?.TakenCards?.Any(t => t.InstanceId == id) != true) bad($"{who} gave away {id}, but the opponent does not list it as taken");
        }
        foreach (var t in taken)
        {
            if (registered.ContainsKey(t.InstanceId)) bad($"{who}'s taken card {t.InstanceId} is also in their own card register");
            if (!held.ContainsKey(t.InstanceId)) bad($"{who} took {t.InstanceId}, but no longer holds it: a taken card stays with its taker");
            if (opponent?.GivenAwayCardIds?.Contains(t.InstanceId) != true) bad($"{who} took {t.InstanceId}, but the opponent does not list it as given away");
            if (!db.Has(t.DefinitionKey)) bad($"{who} took a card of unknown definition '{t.DefinitionKey}'");
        }
        var takenIds = taken.Select(t => t.InstanceId).ToHashSet(StringComparer.Ordinal);
        var lost = InIdOrder(registered.Values.Where(c => !held.ContainsKey(c.InstanceId) && !givenAway.Contains(c.InstanceId)));
        var extra = InIdOrder(held.Values.Where(c => !registered.ContainsKey(c.InstanceId) && !rentalIds.Contains(c.InstanceId) && !takenIds.Contains(c.InstanceId)));
        var changed = InIdOrder(held.Values.Where(c => registered.TryGetValue(c.InstanceId, out var r) && r.DefinitionKey != c.DefinitionKey));

        if (lost.Count > 0) bad($"{who}'s card register says they brought {Describe(lost)}, which {(lost.Count == 1 ? "is" : "are")} not there: a card is lost");
        if (extra.Count > 0) bad($"{who} has {Describe(extra)}, which their card register does not list: a card appeared from nowhere");
        if (changed.Count > 0)
        {
            var what = changed.Take(5).Select(c => $"{c.InstanceId} was registered as {registered[c.InstanceId].DefinitionKey} and is now {c.DefinitionKey}");
            bad($"{who}'s {string.Join(", ", what)}: a card turned into a different card");
        }
    }

    /// <summary>
    /// Every physical card `playerId` has, each with its id: deck, hand, discard pile, each Pokemon in play (the card on top, the cards under it, the Tools on it),
    /// the Stadium if theirs, and a Trainer card being played. This is what the card register must equal.
    /// </summary>
    public static List<CardRef> CardsOf(GameState s, string playerId)
    {
        var p = s.Players[playerId];
        var cards = new List<CardRef>();
        // A card's stack goes wherever the card goes: an evolved Pokemon Knocked Out takes the forms it evolved from into the discard pile with it.
        foreach (var c in p.Deck.Concat(p.Hand).Concat(p.Discard).Concat(p.AllBoardPokemon())) cards.AddRange(c.PhysicalCards());
        if (s.StadiumInPlay?.OwnerId == playerId) cards.Add(new CardRef(s.StadiumInPlay.InstanceId, s.StadiumInPlay.DefinitionKey));
        foreach (var (card, owner) in InFlightCards(s)) if (owner == playerId) cards.Add(new CardRef(card.InstanceId, card.DefinitionKey));
        cards.Sort((a, b) => StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId));
        return cards;
    }

    private static string Describe(List<CardRef> cards) =>
        string.Join(", ", cards.Take(5).Select(c => c.ToString())) + (cards.Count > 5 ? $" and {cards.Count - 5} more" : "");

    /// <summary>The cards a player has in total, however they are being held: in zones, attached as Tools, in play as the Stadium, or mid-play. Includes the cards under each Pokemon, so an evolution (the old form goes underneath) changes nothing: the total never moves.</summary>
    public static Dictionary<string, int> CardTotals(GameState s)
    {
        var totals = new Dictionary<string, int>();
        foreach (var p in s.Players.Values)
            totals[p.PlayerId] = p.Deck.Count + p.Hand.Count + p.Discard.Count + p.AllBoardPokemon().Count + p.AllBoardPokemon().Sum(m => m.AttachedTools.Count)
                                 + p.Deck.Concat(p.Hand).Concat(p.Discard).Concat(p.AllBoardPokemon()).Sum(c => c.Under.Count)
                                 + (s.StadiumInPlay?.OwnerId == p.PlayerId ? 1 : 0)
                                 - (p.RentalRegister?.Count ?? 0) // a rental card made from outside the game is a new card on the books, not one from nowhere
                                 - (p.TakenCards?.Count ?? 0) + (p.GivenAwayCardIds?.Count ?? 0); // a card that changed player is counted for the player whose deck it was in
        foreach (var (_, owner) in InFlightCards(s)) if (totals.ContainsKey(owner)) totals[owner]++;
        return totals;
    }
}

/// <summary>
/// The history half of the invariants: a player's total number of cards, counting the ones under their Pokemon, never changes. Feed it the state after each action. (The absolute
/// half - that they hold exactly the cards of their register - is checked by <see cref="GameInvariants.Check"/> on its own, and so also at Load.)
/// </summary>
public sealed class InvariantMonitor
{
    private Dictionary<string, int>? _previous;
    private Dictionary<string, int>? _previousPoints;

    /// <summary>A monitor with the same history, so a forked game is held to the same "no card gained or lost" as the original from the same point.</summary>
    public InvariantMonitor Clone() => new() { _previous = _previous == null ? null : new(_previous), _previousPoints = _previousPoints == null ? null : new(_previousPoints) };

    /// <summary>Forget the history (after loading a save, for instance); the next observation becomes the baseline.</summary>
    public void Reset() { _previous = null; _previousPoints = null; }

    /// <summary>Takes the baseline now if there is none yet (the state the first observed action starts from).</summary>
    public void EnsureBaseline(GameState state) { _previous ??= GameInvariants.CardTotals(state); _previousPoints ??= PointsOf(state); }

    private static Dictionary<string, int> PointsOf(GameState s) => s.Players.Values.ToDictionary(p => p.PlayerId, p => p.Points);

    public List<string> Observe(GameState state)
    {
        var problems = new List<string>();
        var now = GameInvariants.CardTotals(state);
        if (_previous != null)
            foreach (var (player, total) in now)
            {
                if (!_previous.TryGetValue(player, out var before)) continue;
                if (total > before) problems.Add($"{player} gained {total - before} card(s) from nowhere ({before} -> {total})");
                else if (total < before) problems.Add($"{player} lost {before - total} card(s) ({before} -> {total})");
            }
        _previous = now;
        var points = PointsOf(state);
        if (_previousPoints != null)
            foreach (var (player, total) in points)
                if (_previousPoints.TryGetValue(player, out var was) && total < was) problems.Add($"{player}'s points went down ({was} -> {total}): points are never taken away");
        _previousPoints = points;
        return problems;
    }
}
