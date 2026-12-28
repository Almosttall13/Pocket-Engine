using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using CardMarkup = PocketEngine.Presentation.CardMarkup;

namespace PocketEngine.Cli;

/// <summary>The player asked to leave (`quit`, confirmed).</summary>
public sealed class QuitException : Exception { }

/// <summary>The input stream ended (Ctrl-D, or a script ran out of lines) while the game still needed an answer.</summary>
public sealed class InputClosedException : Exception { }

/// <summary>How a game ended, for the "play again?" prompt and for the caller's exit code.</summary>
public sealed record GameResult(string? WinnerId, bool HumanWon, bool IsDraw);

/// <summary>
/// One game of a human against the engine's AI agent, played in a terminal.
///
/// This is an APPLICATION in the sense of the README: it decides what to ask the person and when to submit, and it contains no rules. Every action it offers is
/// one of <c>engine.GenerateLegalActions</c>; every refusal (a payment for a retreat, a pick for a choice) is the engine's own message; a card that cannot be played
/// is explained by <c>engine.WouldAdmit</c>. The person sees <c>engine.ViewFor(them)</c> and a log projected for them, so the AI's hand and deck stay hidden.
/// </summary>
public sealed class HumanVsAiGame
{
    private readonly CardDatabase _cardDB;
    private readonly Ruleset _ruleset;
    private readonly DeckList _humanDeck, _aiDeck;
    private readonly string _me, _ai;
    private readonly long _seed;
    private readonly TextReader _in;
    private readonly TextWriter _out;
    private readonly Style _style;

    private RulesEngine _engine = null!;
    private BoardRenderer _render = null!;
    private int _boardShownForTurn = -1;
    private bool _warnedAboutAttack;

    public HumanVsAiGame(CardDatabase cardDB, Ruleset ruleset, DeckList humanDeck, DeckList aiDeck, string humanId, string aiId, long seed,
        TextReader input, TextWriter output, Style style)
    {
        _cardDB = cardDB;
        _ruleset = ruleset;
        _humanDeck = humanDeck;
        _aiDeck = aiDeck;
        _me = humanId;
        _ai = aiId;
        _seed = seed;
        _in = input;
        _out = output;
        _style = style;
    }

    private void Say(string line = "") => _out.WriteLine(line);

    // ------------------------------------------------------------------ input

    /// <summary>One line from the player, with the always-available commands (board, hand, info, discard, help, quit) handled here so every prompt gets them.</summary>
    private string Ask(string prompt)
    {
        while (true)
        {
            _out.Write(prompt);
            _out.Flush();
            var line = _in.ReadLine() ?? throw new InputClosedException();
            line = line.Trim();
            if (!TryCommand(line)) return line;
        }
    }

    private bool TryCommand(string line)
    {
        var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        var view = _engine.ViewFor(_me);
        switch (parts[0].ToLowerInvariant())
        {
            case "b" or "board":
                Say(_render.Board(view, _ruleset.Win.PointsToWin));
                return true;
            case "h" or "hand":
                Say(_render.Hand(view, c => WhyNotPlayable(view, c)));
                return true;
            case "i" or "info":
                ShowInfo(view, parts.Length > 1 ? parts[1].Trim() : "");
                return true;
            case "d" or "discard":
                foreach (var p in view.Players.Values)
                    Say($"  {p.PlayerId}'s discard ({p.Discard.Count}): " + (p.Discard.Count == 0 ? "-" : string.Join(", ", p.Discard.Select(c => _render.Name(c)))) +
                        (p.EnergyDiscard.Count > 0 ? $"   Energy discard: {_render.Energies(p.EnergyDiscard)}" : ""));
                return true;
            case "?" or "help":
                Say(HelpText);
                return true;
            case "q" or "quit" or "resign":
                if (Ask("Really quit and concede the game? [y/N] ").StartsWith('y'))
                {
                    // The engine ends the game (the other player wins, reason `concede`); the CLI then leaves. No rules here: only the action.
                    if (_engine.CanConcede(_me)) _engine.PerformAction(new ConcedeAction(_me));
                    throw new QuitException();
                }
                return true;
            default:
                return false;
        }
    }

    private const string HelpText = @"
  Type the number of what you want to do. Anywhere in the game you can also type:
    b | board        show the board
    h | hand         show your hand (with the text of each card)
    i | info <ref>   show a card: A, B1..B3 (your Active / Bench), OA, OB1..OB3 (the opponent's), H1.. (your hand)
    d | discard      show both discard piles
    ?  | help        this text
    q  | quit        concede and leave
  Energy: G Grass, R Fire, W Water, L Lightning, P Psychic, F Fighting, D Darkness, M Metal, N Dragon, C Colorless.
  Winning: be the first to score the points needed by Knocking Out the opponent's Pokemon, or leave them with none in play.
  A game nobody has won when the turn limit is reached (shown in the turn header) is a draw.";

    private void ShowInfo(GameView view, string reference)
    {
        if (reference.Length == 0) { Say("  Which card? e.g. 'info A' (your Active), 'info OA' (theirs), 'info B1', 'info H2'."); return; }
        var found = BoardRenderer.References(view, _me).FirstOrDefault(r => string.Equals(r.Ref, reference, StringComparison.OrdinalIgnoreCase));
        if (found.Card == null) { Say($"  No card called '{reference}' - use A, B1, OA, OB1 or H1 (see the board and your hand)."); return; }
        Say(_render.CardInfo(found.Card));
    }

    /// <summary>Why the engine would refuse to let the player play this hand card now, or null when it would allow it (or it is not their turn to ask).</summary>
    private string? WhyNotPlayable(GameView view, CardView card)
    {
        if (view.Status != GameStatus.InProgress || view.ActivePlayerId != _me || view.PendingChoice != null) return null;
        var def = _cardDB.Get(card.DefinitionKey);
        string? reason;
        if (def.Trainer != null)
            return _engine.WouldAdmit(new PlayTrainerAction(_me, card.InstanceId), out reason) ? null : Plain(reason);
        if (def.Pokemon?.Stage == PokemonStage.Basic)
            return _engine.WouldAdmit(new PlayBasicPokemonAction(_me, card.InstanceId), out reason) ? null : Plain(reason);

        // An evolution: playable if it could go onto any Pokemon in play; otherwise explain using the Pokemon it is meant to evolve.
        var mine = view.Player(_me);
        string? first = null;
        foreach (var target in mine.AllBoardPokemon())
        {
            if (_engine.WouldAdmit(new EvolvePokemonAction(_me, target.InstanceId, card.InstanceId), out reason)) return null;
            if (first == null && _render.Name(target) == def.Pokemon?.EvolvesFrom) first = reason;
        }
        return Plain(first) ?? $"you have no {def.Pokemon?.EvolvesFrom} in play";
    }

    /// <summary>A refusal reads "CODE: message" (Refusal.ToString); a person wants the message.</summary>
    private static string? Plain(string? refusal) => refusal == null ? null : System.Text.RegularExpressions.Regex.Replace(refusal, "^[A-Z][A-Z_]+: ", "");

    // ------------------------------------------------------------------ the game

    public GameResult Play()
    {
        var events = new EventBus();
        var rng = new Rng(_seed);
        _engine = new RulesEngine(_ruleset, _cardDB, events, rng) { VerifyInvariants = true };
        _render = new BoardRenderer(_cardDB, _engine, _style, _me);
        // The log the person reads is projected for them: the opponent's draws, searches and opening board stay hidden until they are public.
        var narrator = new EventNarrator(_cardDB, () => _engine.ViewFor(_me), _me);
        bool started = false;
        events.OnAny(evt =>
        {
            if (!started) return;
            if (narrator.Narrate(evt) is { } line) Say(line);
        });

        _engine.StartGame("cli-" + _seed,
            new List<PlayerSetup>
            {
                new(_me, _humanDeck.EnergyTypes, _humanDeck.Resolve(_cardDB)),
                new(_ai, _aiDeck.EnergyTypes, _aiDeck.Resolve(_cardDB)),
            },
            _seed);
        // The coin flip and any mulligans happened inside StartGame, before the log could be read as a game: tell them now.
        foreach (var evt in events.GetLog()) if (narrator.Narrate(evt) is { } line) Say(line);
        started = true;

        // The AI has its own random numbers, derived from the seed: how it chooses never shifts the dice the game rolls.
        var agent = new HeuristicAgent(_ai, _cardDB, GameDriver.AgentRng(_seed), _engine);

        Say();
        Say("Your opening hand:");
        HumanSetup();
        _engine.PerformAction(agent.DecideSetup(_engine.ViewFor(_ai)));

        int aiActions = 0, aiTurn = -1;
        while (_engine.ViewFor(_me).Status == GameStatus.InProgress)
        {
            var view = _engine.ViewFor(_me);
            if (view.PendingChoice is { } pending)
            {
                if (pending.PlayerId == _me) AnswerChoice(pending);
                else _engine.PerformAction(agent.DecidePendingChoice(_engine.ViewFor(_ai)));
            }
            else if (view.ActivePlayerId == _me) HumanAction(view);
            else
            {
                if (aiTurn != view.TurnNumber) { aiTurn = view.TurnNumber; aiActions = 0; }
                // The agent only picks actions the engine listed as legal, and ends its turn when nothing appeals; the cap is a backstop against a loop, never a rule.
                var action = aiActions++ < 200 ? agent.DecideAction(_engine.ViewFor(_ai)) ?? new EndTurnAction(_ai) : new EndTurnAction(_ai);
                _engine.PerformAction(action);
            }
        }

        var end = _engine.ViewFor(_me);
        Say();
        Say(_render.Board(end, _ruleset.Win.PointsToWin));
        Say(end.IsDraw
            ? end.WinReason == WinReason.TurnLimit ? $"The game is a draw: the turn limit ({_ruleset.Turn.MaxTurns}) was reached with nobody having won." : "The game is a draw."
            : end.WinnerId == _me ? _style.Green("You win!") : _style.Red("You lose."));
        Say("Final score: " + string.Join(", ", end.Players.Values.Select(p => $"{p.PlayerId} {p.Points}")));
        return new GameResult(end.WinnerId, end.WinnerId == _me, end.IsDraw);
    }

    // ------------------------------------------------------------------ setup

    private void HumanSetup()
    {
        var hand = _engine.ViewFor(_me).Player(_me).Hand;
        Say(_render.Hand(_engine.ViewFor(_me), _ => null));
        var basics = hand.Select((c, i) => (Card: c, Number: i + 1))
            .Where(x => _cardDB.Get(x.Card.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic).ToList();
        int benchMax = _ruleset.Board.BenchSize;

        while (true)
        {
            Say();
            Say("Place your opening Pokemon face down. Basic Pokemon in your hand: " + string.Join(", ", basics.Select(b => $"H{b.Number} {_render.Name(b.Card)}")));
            var activeCard = PickBasic("Choose your Active Pokemon (H-number): ", basics);
            var rest = basics.Where(b => b.Card.InstanceId != activeCard.InstanceId).ToList();
            var bench = new List<CardView>();
            if (rest.Count > 0 && benchMax > 0)
            {
                while (true)
                {
                    var line = Ask($"Bench up to {benchMax} more Basic Pokemon (H-numbers separated by spaces, Enter for none): ");
                    bench.Clear();
                    var tokens = line.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                    bool ok = true;
                    foreach (var token in tokens)
                    {
                        var match = rest.Where(r => string.Equals($"H{r.Number}", token, StringComparison.OrdinalIgnoreCase) || r.Number.ToString() == token).ToList();
                        if (match.Count == 0 || bench.Any(b => b.InstanceId == match[0].Card.InstanceId)) { Say($"  '{token}' is not one of the remaining Basic Pokemon."); ok = false; break; }
                        bench.Add(match[0].Card);
                    }
                    if (ok && bench.Count > benchMax) { Say($"  The Bench holds at most {benchMax}."); ok = false; }
                    if (ok) break;
                }
            }
            try
            {
                _engine.PerformAction(new SetupPlacementAction(_me, activeCard.InstanceId, bench.Select(b => b.InstanceId).ToList()));
                return;
            }
            catch (RuleViolation ex)
            {
                Say($"  That placement was refused: {ex.Message}");
            }
        }
    }

    private CardView PickBasic(string prompt, List<(CardView Card, int Number)> basics)
    {
        while (true)
        {
            var line = Ask(prompt);
            var match = basics.Where(b => string.Equals($"H{b.Number}", line, StringComparison.OrdinalIgnoreCase) || b.Number.ToString() == line).ToList();
            if (match.Count == 1) return match[0].Card;
            Say("  Pick one of the Basic Pokemon listed, by its H-number.");
        }
    }

    // ------------------------------------------------------------------ the action phase

    private sealed record MenuItem(string Group, string Label, PlayerAction Action);

    private static readonly string[] GroupOrder = { "Play to the Bench", "Evolve", "Energy", "Trainer cards", "Abilities", "Retreat", "Attack", "End" };

    private string Where(GameView view, string instanceId)
    {
        var mine = view.Player(_me);
        if (mine.Active?.InstanceId == instanceId) return "Active";
        int i = mine.Bench.ToList().FindIndex(c => c.InstanceId == instanceId);
        return i >= 0 ? $"Bench {mine.BenchSlots[i] + 1}" : "?";
    }

    private string HandName(GameView view, string instanceId) =>
        view.Player(_me).Hand.FirstOrDefault(c => c.InstanceId == instanceId) is { } c ? _render.Name(c) : "?";

    private string BoardName(GameView view, string instanceId) =>
        view.Player(_me).AllBoardPokemon().FirstOrDefault(c => c.InstanceId == instanceId) is { } c ? _render.Name(c) : "?";

    /// <summary>Where a Pokemon played from the hand lands: "Bench 2" for a named slot (counted from 1 on screen, as the board shows it), "the Bench" otherwise.</summary>
    private static string BenchPlace(int? slot) => slot is int s ? $"Bench {s + 1}" : "the Bench";

    private MenuItem? ToMenuItem(GameView view, PlayerAction action)
    {
        var mine = view.Player(_me);
        switch (action)
        {
            case PlayBasicPokemonAction a:
                return new("Play to the Bench", $"Play {HandName(view, a.InstanceId)} to {BenchPlace(a.BenchSlot)}", action);
            case EvolvePokemonAction a:
                return new("Evolve", $"Evolve {BoardName(view, a.TargetInstanceId)} ({Where(view, a.TargetInstanceId)}) into {HandName(view, a.HandCardInstanceId)}", action);
            case AttachEnergyAction a:
                return new("Energy", $"Attach {_style.Energy(mine.NextEnergy ?? EnergyType.Colorless)} Energy to {BoardName(view, a.TargetInstanceId)} ({Where(view, a.TargetInstanceId)})", action);
            case PlayTrainerAction a:
            {
                var card = mine.Hand.First(c => c.InstanceId == a.HandCardInstanceId);
                var def = _cardDB.Get(card.DefinitionKey);
                string label = def.Trainer?.PlayAsPokemon != null
                    ? $"Play {def.Name} to {BenchPlace(a.BenchSlot)} (as a Pokemon)"
                    : $"Play {Text.Cap((def.Trainer?.Kind ?? TrainerKind.Item).Wire())}: {def.Name}";
                return new("Trainer cards", label, action);
            }
            case UseAbilityAction a:
            {
                if (view.Stadium is { } st && st.InstanceId == a.SourceInstanceId)
                    return new("Abilities", $"Use {_cardDB.Get(st.DefinitionKey).Name} (Stadium)", action);
                var holder = mine.AllBoardPokemon().First(c => c.InstanceId == a.SourceInstanceId);
                var ability = _cardDB.Get(holder.DefinitionKey).InPlayPokemon!.Abilities.First(x => x.Id == a.AbilityId);
                return new("Abilities", $"Use {ability.Name.English} ({_render.Name(holder)}, {Where(view, holder.InstanceId)})", action);
            }
            case RetreatAction a:
            {
                int cost = a.EnergyToDiscard?.Count ?? 0;
                return new("Retreat", $"Retreat {_render.Name(mine.Active!)}, promoting {BoardName(view, a.BenchInstanceId)} ({Where(view, a.BenchInstanceId)})" +
                                      (cost > 0 ? $" - discard {cost} Energy" : " - free"), action);
            }
            case AttackAction a:
            {
                var def = _cardDB.Get(a.FromCardKey ?? mine.Active!.DefinitionKey).InPlayPokemon!;
                var attack = def.Attacks.First(x => x.Id == a.AttackId);
                return new("Attack", $"Attack: {attack.Name.English}  [{_render.AttackCost(attack)}]  {(attack.Damage is { } d ? d + " damage" : "effect only")}" +
                                     (a.FromCardKey != null ? $"  (borrowed from {_cardDB.Get(a.FromCardKey).Name})" : ""), action);
            }
            case EndTurnAction:
                return new("End", "End turn", action);
            default:
                return null;
        }
    }

    private void HumanAction(GameView view)
    {
        if (_boardShownForTurn != view.TurnNumber)
        {
            _boardShownForTurn = view.TurnNumber;
            _warnedAboutAttack = false;
            Say();
            Say(_render.Board(view, _ruleset.Win.PointsToWin));
            Say(_style.Dim("  (b board, h hand, i <ref> card info, d discard, ? help, q quit)"));
        }

        var legal = _engine.GenerateLegalActions(_me);
        var items = legal.Select(a => ToMenuItem(view, a)).OfType<MenuItem>()
            .GroupBy(m => (m.Group, m.Label)).Select(g => g.First()) // two identical cards in hand are one choice
            .OrderBy(m => Array.IndexOf(GroupOrder, m.Group)).ToList();
        if (items.Count == 0) { _engine.PerformAction(new EndTurnAction(_me)); return; }

        Say();
        string turnText = _ruleset.Turn.MaxTurns is { } limit
            ? $"turn {view.TurnNumber} of {limit}{(view.TurnNumber >= limit ? " - the last turn of the game" : "")}"
            : $"turn {view.TurnNumber}";
        Say(_style.Bold($"Your turn ({turnText}) - what now?"));
        string? group = null;
        bool attackSectionShown = false;
        for (int i = 0; i < items.Count; i++)
        {
            // The Active's attacks that can't be used yet are listed too (with the engine's reason) - in the Attack section, which exists even when nothing is usable.
            if (items[i].Group == "End" && !attackSectionShown) { attackSectionShown = true; ShowUnusableAttacks(view, legal, header: true); }
            if (items[i].Group != group)
            {
                group = items[i].Group;
                if (group != "End") Say(_style.Dim($" {group}"));
            }
            Say($"  {(i + 1).ToString().PadLeft(2)}) {items[i].Label}");
            if (items[i].Group == "Attack")
            {
                attackSectionShown = true;
                if (i + 1 < items.Count && items[i + 1].Group != "Attack") ShowUnusableAttacks(view, legal, header: false);
            }
        }

        var choice = Ask("> ");
        MenuItem? picked = null;
        if (int.TryParse(choice, out var n) && n >= 1 && n <= items.Count) picked = items[n - 1];
        else if (choice.Equals("end", StringComparison.OrdinalIgnoreCase) || choice.Equals("e", StringComparison.OrdinalIgnoreCase)) picked = items.FirstOrDefault(m => m.Group == "End");
        if (picked == null) { Say($"  Type a number from 1 to {items.Count}, or ? for help."); return; }

        var action = picked.Action;
        if (action is EndTurnAction && !_warnedAboutAttack && legal.OfType<AttackAction>().Any())
        {
            // A one-time nudge: ending the turn forfeits the attack, and the attack is the usual way to score.
            if (!Ask("You can still attack this turn. End your turn anyway? [y/N] ").StartsWith('y')) { _warnedAboutAttack = true; return; }
        }
        if (action is RetreatAction retreat) action = ChooseRetreatPayment(view, retreat);

        try
        {
            _engine.PerformAction(action);
        }
        catch (RuleViolation ex)
        {
            Say($"  Not allowed: {ex.Message}");
        }
    }

    /// <summary>Under the attacks that can be used: the Active's other attacks, each with the engine's own reason it cannot be used yet.</summary>
    private void ShowUnusableAttacks(GameView view, IReadOnlyList<PlayerAction> legal, bool header)
    {
        var active = view.Player(_me).Active;
        if (active == null) return;
        bool headerShown = !header;
        foreach (var attack in _cardDB.Get(active.DefinitionKey).InPlayPokemon!.Attacks)
        {
            if (legal.OfType<AttackAction>().Any(a => a.AttackId == attack.Id && a.FromCardKey == null)) continue;
            if (!headerShown) { Say(_style.Dim(" Attack")); headerShown = true; }
            _engine.WouldAdmit(new AttackAction(_me, attack.Id), out var why);
            why = Plain(why);
            Say(_style.Dim($"      - {attack.Name.English} [{_render.AttackCost(attack)}] {(attack.Damage is { } d ? d : 0)}: can't use yet ({why})"));
        }
    }

    /// <summary>
    /// The engine offers one canonical payment for a retreat; when the Active holds several kinds of Energy the player may prefer to keep a particular one, so they
    /// may choose. Whatever they choose is checked by the engine (<c>WouldAdmit</c>), which also knows effects that change what an Energy is worth.
    /// </summary>
    private PlayerAction ChooseRetreatPayment(GameView view, RetreatAction offered)
    {
        var active = view.Player(_me).Active!;
        var canonical = offered.EnergyToDiscard ?? Array.Empty<string>();
        if (canonical.Count == 0 || active.AttachedEnergy.Distinct().Count() <= 1) return offered;

        var attached = active.AttachedEnergy.ToList();
        Say($"  Retreating costs {canonical.Count} Energy. Attached to {_render.Name(active)}: " +
            string.Join("  ", attached.Select((t, i) => $"{i + 1}={_style.Energy(t)}")));
        while (true)
        {
            var line = Ask($"  Which to discard? (numbers separated by spaces, Enter = {_render.Energies(canonical)}) ");
            if (line.Length == 0) return offered;
            var picks = new List<string>();
            var used = new HashSet<int>();
            bool ok = true;
            foreach (var token in line.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(token, out var k) || k < 1 || k > attached.Count || !used.Add(k)) { Say($"  '{token}' is not a distinct Energy number."); ok = false; break; }
                picks.Add(attached[k - 1].Camel());
            }
            if (!ok) continue;
            var candidate = offered with { EnergyToDiscard = picks };
            if (_engine.WouldAdmit(candidate, out var why)) return candidate;
            Say($"  {Plain(why)}");
        }
    }

    // ------------------------------------------------------------------ pending choices

    private void AnswerChoice(PendingChoiceView pending)
    {
        while (true)
        {
            Say();
            Say(_style.Bold($"{(string.IsNullOrWhiteSpace(pending.Prompt) ? "You must choose:" : pending.Prompt)}"));
            ChoiceResponse response = pending.Kind switch
            {
                ChoiceKind.Select => AskSelect(pending),
                ChoiceKind.Distribute => AskDistribute(pending),
                ChoiceKind.EnergyType => AskEnergyType(pending),
                ChoiceKind.Order => AskOrder(pending),
                ChoiceKind.Attack => AskAttack(pending),
                ChoiceKind.Confirm => AskConfirm(pending),
                _ => AskInstances(pending),
            };
            try
            {
                _engine.PerformAction(new SubmitChoiceAction(_me, response));
                return;
            }
            catch (RuleViolation ex)
            {
                // The engine checked the answer and nothing changed; the question is still open.
                Say($"  That is not a valid answer: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// A readable name for something named by id in a choice. A choice's candidates may be cards the chooser alone may see (a search of their own deck), which a
    /// player's view does not carry, so names are resolved against the whole table - and only for the candidates of a choice put to THIS player.
    /// </summary>
    private string DescribeCard(GameView table, string instanceId, IReadOnlyDictionary<string, string>? offered = null)
    {
        foreach (var p in table.Players.Values)
        {
            string whose = p.PlayerId == _me ? "yours" : $"{p.PlayerId}'s";
            if (p.Active?.InstanceId == instanceId) return $"{PokemonDesc(p.Active)} ({whose}, Active)";
            int b = p.Bench.ToList().FindIndex(c => c.InstanceId == instanceId);
            if (b >= 0) return $"{PokemonDesc(p.Bench[b])} ({whose}, Bench {p.BenchSlots[b] + 1})";
            foreach (var (zone, cards) in new[] { ("hand", p.Hand), ("discard pile", p.Discard), ("deck", p.Deck) })
                if (cards.FirstOrDefault(c => c.InstanceId == instanceId) is { } card) return $"{_render.Name(card)} (in {whose} {zone})";
        }
        // A card the asker may choose but cannot see in their own view (one in their deck, say): the choice names it.
        return offered != null && offered.TryGetValue(instanceId, out var key) && _cardDB.Has(key) ? _cardDB.Get(key).Name : instanceId;
    }

    private string PokemonDesc(CardView c)
    {
        int max = _engine.MaxHpInPlay(c.InstanceId) ?? _cardDB.Get(c.DefinitionKey).InPlayPokemon!.Hp;
        return $"{_render.Name(c)} {max - c.Damage}/{max} HP {_render.Energies(c.AttachedEnergy)}";
    }

    private string DescribeCandidate(GameView table, Candidate c, IReadOnlyDictionary<string, string>? offered = null)
    {
        if (CandidateIds.TryPokemon(c.Id, out var pid) || CandidateIds.TryCard(c.Id, out pid)) return DescribeCard(table, pid, offered);
        if (CandidateIds.TryTool(c.Id, out var toolHost)) return $"the Tool on {DescribeCard(table, toolHost)}";
        if (CandidateIds.TryAttachedEnergy(c.Id, out var host, out var type)) return $"{c.Count}x {Text.Cap(type)} Energy on {DescribeCard(table, host)}";
        if (CandidateIds.TryDiscardEnergy(c.Id, out var owner, out var dtype)) return $"{c.Count}x {Text.Cap(dtype)} Energy in {owner}'s Energy discard";
        return c.Id;
    }

    private static string Range(int min, int max) =>
        max >= int.MaxValue / 2 ? (min == 0 ? "any number" : $"at least {min}") : min == max ? $"exactly {min}" : $"{min} to {max}";

    private static List<int>? ParseNumbers(string line, int count, out string? problem)
    {
        problem = null;
        var result = new List<int>();
        foreach (var token in line.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(token, out var k) || k < 1 || k > count) { problem = $"'{token}' is not a number from 1 to {count}."; return null; }
            result.Add(k);
        }
        return result;
    }

    private ChoiceResponse AskSelect(PendingChoiceView pc)
    {
        var table = _engine.ViewFor(_me);
        var candidates = pc.Candidates ?? pc.Options!.Select(o => new Candidate(o)).ToList();
        int total = candidates.Sum(c => c.Count);
        int min = Math.Min(pc.MinCount, total), max = Math.Min(pc.MaxCount, total);
        for (int i = 0; i < candidates.Count; i++) Say($"  {(i + 1).ToString().PadLeft(2)}) {DescribeCandidate(table, candidates[i], pc.CardKeys)}");
        bool stacked = candidates.Any(c => c.Count > 1);
        while (true)
        {
            var line = Ask($"Choose {Range(min, max)} (numbers separated by spaces{(stacked ? "; repeat a number to take more than one" : "")}{(min == 0 ? ", Enter for none" : "")}): ");
            var numbers = ParseNumbers(line, candidates.Count, out var problem);
            if (numbers == null) { Say("  " + problem); continue; }
            var picks = numbers.GroupBy(k => k).Select(g => new Candidate(candidates[g.Key - 1].Id, g.Count())).ToList();
            if (picks.Any(p => p.Count > candidates.First(c => c.Id == p.Id).Count)) { Say("  You picked one of those more times than there are."); continue; }
            if (numbers.Count < min || numbers.Count > max) { Say($"  Pick {Range(min, max)}."); continue; }
            return ChoiceResponse.ForSelected(pc.ContextId, picks);
        }
    }

    private ChoiceResponse AskDistribute(PendingChoiceView pc)
    {
        var table = _engine.ViewFor(_me);
        var candidates = pc.Candidates ?? Array.Empty<Candidate>();
        var card = pc.Cardinality as DistributeCardinality ?? new DistributeCardinality(pc.MaxCount);
        Say($"  Divide {card.Total} among:");
        while (true)
        {
            int left = card.Total;
            var allocation = new List<Candidate>();
            foreach (var c in candidates)
            {
                int cap = Math.Min(left, Multisets.Capacity(c, card));
                if (cap <= 0) continue;
                while (true)
                {
                    var line = Ask($"  {DescribeCandidate(table, c, pc.CardKeys)} - how many? (0-{cap}, {left} left to give, Enter = 0): ");
                    if (line.Length == 0) break;
                    if (int.TryParse(line, out var k) && k >= 0 && k <= cap) { if (k > 0) allocation.Add(new Candidate(c.Id, k)); left -= k; break; }
                    Say($"  Enter a number from 0 to {cap}.");
                }
            }
            if (card.Exact && left > 0 && candidates.Sum(c => Math.Min(card.Total, Multisets.Capacity(c, card))) >= card.Total)
            {
                Say($"  All {card.Total} must be given out - {left} left over. Let's go again.");
                continue;
            }
            return ChoiceResponse.ForAllocations(pc.ContextId, allocation);
        }
    }

    private ChoiceResponse AskEnergyType(PendingChoiceView pc)
    {
        var options = pc.Options!;
        for (int i = 0; i < options.Count; i++) Say($"  {(i + 1).ToString().PadLeft(2)}) {_style.Energy(options[i])} {Text.Cap(options[i])}");
        while (true)
        {
            var numbers = ParseNumbers(Ask("Choose a type (number): "), options.Count, out var problem);
            if (numbers is { Count: 1 }) return ChoiceResponse.ForEnergyType(pc.ContextId, options[numbers[0] - 1]);
            Say("  " + (problem ?? "Pick exactly one."));
        }
    }

    /// <summary>The legacy pick-from-instances kind (a manual deck search): Options are card ids, MinCount..MaxCount of them may be chosen.</summary>
    private ChoiceResponse AskInstances(PendingChoiceView pc)
    {
        var table = _engine.ViewFor(_me);
        var options = pc.Options ?? Array.Empty<string>();
        int min = Math.Min(pc.MinCount, options.Count), max = Math.Min(pc.MaxCount, options.Count);
        for (int i = 0; i < options.Count; i++) Say($"  {(i + 1).ToString().PadLeft(2)}) {DescribeCard(table, options[i], pc.CardKeys)}");
        while (true)
        {
            var numbers = ParseNumbers(Ask($"Choose {Range(min, max)} (numbers separated by spaces{(min == 0 ? ", Enter for none" : "")}): "), options.Count, out var problem);
            if (numbers == null) { Say("  " + problem); continue; }
            if (numbers.Distinct().Count() != numbers.Count) { Say("  Each can be picked only once."); continue; }
            if (numbers.Count < min || numbers.Count > max) { Say($"  Pick {Range(min, max)}."); continue; }
            return ChoiceResponse.ForInstances(pc.ContextId, numbers.Select(k => options[k - 1]).ToList());
        }
    }

    /// <summary>An ordering of ALL the offered cards (put back on top of the deck: the first you list becomes the top card).</summary>
    private ChoiceResponse AskOrder(PendingChoiceView pc)
    {
        var table = _engine.ViewFor(_me);
        var options = pc.Options ?? Array.Empty<string>();
        for (int i = 0; i < options.Count; i++) Say($"  {(i + 1).ToString().PadLeft(2)}) {DescribeCard(table, options[i], pc.CardKeys)}");
        while (true)
        {
            var line = Ask($"Put them in order, top card first (all {options.Count} numbers, Enter = as listed): ");
            if (line.Length == 0) return ChoiceResponse.ForInstances(pc.ContextId, options);
            var numbers = ParseNumbers(line, options.Count, out var problem);
            if (numbers == null) { Say("  " + problem); continue; }
            if (numbers.Count != options.Count || numbers.Distinct().Count() != numbers.Count) { Say($"  Use each of the {options.Count} numbers exactly once."); continue; }
            return ChoiceResponse.ForInstances(pc.ContextId, numbers.Select(k => options[k - 1]).ToList());
        }
    }

    /// <summary>A yes/no question: use a triggered ability now? ("you may ...")</summary>
    private ChoiceResponse AskConfirm(PendingChoiceView pc)
    {
        while (true)
        {
            var answer = Ask("  Yes or no? (y/n): ").Trim().ToLowerInvariant();
            if (answer is "y" or "yes") return ChoiceResponse.ForInstance(pc.ContextId, RulesEngine.ConfirmYes);
            if (answer is "n" or "no") return ChoiceResponse.ForInstance(pc.ContextId, RulesEngine.ConfirmNo);
            Say("  Please answer y or n.");
        }
    }

    /// <summary>"Choose an attack to copy" (Mew ex, Ditto): option ids are attack ids, or "cardKey|attackId" when two cards could print the same one.</summary>
    private ChoiceResponse AskAttack(PendingChoiceView pc)
    {
        var options = pc.Options ?? Array.Empty<string>();
        for (int i = 0; i < options.Count; i++)
        {
            var (cardKey, attackId) = options[i].Contains('|') ? (options[i].Split('|')[0], options[i].Split('|')[1]) : (null, options[i]);
            var defs = cardKey != null && _cardDB.Has(cardKey)
                ? new[] { _cardDB.Get(cardKey) }
                : _engine.ViewFor(_me).Players.Values.SelectMany(p => p.AllBoardPokemon()).Select(c => _cardDB.Get(c.DefinitionKey)).ToArray();
            var found = defs.SelectMany(d => (d.InPlayPokemon?.Attacks ?? new()).Select(a => (Card: d, Attack: a))).FirstOrDefault(x => x.Attack.Id == attackId);
            Say(found.Attack == null
                ? $"  {(i + 1).ToString().PadLeft(2)}) {attackId}"
                : $"  {(i + 1).ToString().PadLeft(2)}) {found.Attack.Name.English} (from {found.Card.Name})  [{_render.AttackCost(found.Attack)}]  {(found.Attack.Damage is { } d ? d + " damage" : "effect only")}"
                  + (found.Attack.Text?.English is { Length: > 0 } t ? $"\n        {CardMarkup.Plain(t)}" : ""));
        }
        while (true)
        {
            var numbers = ParseNumbers(Ask("Choose an attack (number): "), options.Count, out var problem);
            if (numbers is { Count: 1 }) return ChoiceResponse.ForInstances(pc.ContextId, new[] { options[numbers[0] - 1] });
            Say("  " + (problem ?? "Pick exactly one."));
        }
    }
}
