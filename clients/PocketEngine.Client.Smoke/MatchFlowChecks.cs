using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// A whole match from decks (plan step 6): your first turn names the ruleset's limits (pocket-v4: no Energy, no evolving; pocket-v1: no
/// attacking either, and no attack is offered), a seeded match is played through the table to a finished game, and the result offers
/// Play again (the same decks) and Change decks (the New match sheet).
/// </summary>
public static class MatchFlowChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        string prefs = Path.Combine(Path.GetTempPath(), "pocket-match-flow-" + Guid.NewGuid().ToString("N"));
        string? previousPrefs = NewMatchPreferences.Folder;
        NewMatchPreferences.Folder = prefs;
        int turns;
        try
        {
            StartScreen();
            FirstTurn(scenes, "pocket-v4", spanish: false, "match-flow-first-turn-v4");
            FirstTurn(scenes, "pocket-v1", spanish: true, "match-flow-first-turn-v1-es");
            LaterHit(scenes);
            RecoveryCoins(scenes, spanish: false, 1); RecoveryCoins(scenes, spanish: true, 1.5);
            turns = FullMatch(scenes);
            History(scenes, turns);
            SpanishPromptsAndLog(scenes);
        }
        finally { NewMatchPreferences.Folder = previousPrefs; try { Directory.Delete(prefs, true); } catch (IOException) { } }
        File.WriteAllText("artifacts/match-flow-evidence.json", JsonSerializer.Serialize(new { StartScreenEmptyTable = true, StartOpensNewMatch = true, FirstTurnLimitsV4 = true, FirstTurnLimitsV1 = true, NoAttackOfferedV1 = true,
            NoEnergyTurnOne = true, FullMatchFinished = true, Turns = turns, PlayAgainSameDecks = true, ChangeDecksOpensNewMatch = true, HistorySurvivesRestart = true, HistoryCleared = true, DamagedHistoryIsEmpty = true, SpanishPrompt = true, SpanishBattleLog = true }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Match flow: the start screen is an empty pocket-v4 table and Start opens New match, your first turn lists the ruleset's limits (v4, and v1 with no attack offered), a seeded match plays through the table to its result in {turns} turns, the result offers Play again with the same decks and Change decks, the match history lists both matches after a restart, clears after a confirmation and opens empty from a damaged file, and in Spanish the engine's prompt and the Battle Log read in Spanish.");
    }

    /// <summary>
    /// The start screen: the default ruleset's table with nothing dealt (no prepared match replayed), and Start opens New match, whose Start
    /// deals the match at your opening placement.
    /// </summary>
    private static void StartScreen()
    {
        var scenes = SceneResources.LoadFreshAsync(null).GetAwaiter().GetResult();
        var empty = scenes.English;
        Require(empty is { IsReadOnly: true, Decision: null, Table: { RulesetId: "pocket-v4", BenchCapacity: 3, PointsToWin: 3 } } && empty.Hand.Cards.IsEmpty
            && empty.Player.Active.Pokemon == null && empty.Player.Bench.All(s => s.Pokemon == null) && empty.Opponent.Active.Pokemon == null
            && empty.Player.DeckCount == 0 && scenes.Spanish.Table == empty.Table, "The start screen is not an empty pocket-v4 table.");
        Require(!scenes.StartupStages.ContainsKey("preview.restore") && scenes.StartupStages.ContainsKey("preview.empty-table"), "The start screen still replays a prepared match.");
        using var table = new Table(scenes, spanish: false, 40);
        var view = table.View;
        table.Until(() => view.Stage?.EndTurnButton is { IsEnabled: true } && view.Presentation?.Table != null);
        Require(view.GetVisualDescendants().OfType<CardTile>().All(t => t.Name == "parked_card" || !t.IsEffectivelyVisible), "The empty table draws cards.");
        table.Save("match-flow-start-screen");
        table.Tap(view.Stage!.EndTurnButton);
        table.Until(() => view.NewMatchShown && table.Named<Button>("newmatch_start") is { IsEnabled: true });
        Require(!table.Session.Started, "Start started a match before decks were picked.");
        table.Save("match-flow-start-new-match");
        table.Tap(table.Named<Button>("newmatch_start")!);
        table.Until(() => table.Session.Started && view.Presentation is { Turn.Status: MatchStatusView.Setup, Decision.Opening: not null } && table.Admitted() && view.OpeningShown);
    }

    /// <summary>Deals until you go first, places, and checks the first-turn banner and what the engine offers on turn 1.</summary>
    private static void FirstTurn(PreparedScenes scenes, string ruleset, bool spanish, string capture)
    {
        using var table = new Table(scenes, spanish, 300);
        table.Deal("pikachu-ex", "honey-gather", ruleset, youFirst: true);
        table.PlaceActiveOnly();
        var view = table.View;
        table.Until(() => view.FirstTurnBannerShown && table.Admitted());
        var model = view.Presentation!;
        Require(model.Turn is { Number: 1, Status: MatchStatusView.InProgress } && model.Turn.ActivePlayerId == model.ViewerId, "Turn 1 is not yours.");
        string text = view.FirstTurnBannerText!;
        // The banner lists what the engine reports for this turn, in the client's words for each code; the client works none of it out.
        bool noAttack = ruleset == "pocket-v1";
        var codes = model.Turn.FirstTurnLimits.Select(limit => limit.Code).ToList();
        var want = new List<string> { "FIRST_TURN_NO_ENERGY" };
        if (noAttack) want.Add("FIRST_TURN_NO_ATTACK");
        want.Add("FIRST_TURN_NO_EVOLVE");
        Require(codes.SequenceEqual(want), "The engine does not report the ruleset's first-turn limits: " + string.Join(", ", codes));
        var expected = new List<string> { SceneText.T(spanish, "first-turn") }.Concat(codes.Select(code => SceneText.T(spanish, "turn-limit." + code))).ToList();
        Require(expected.All(text.Contains) && text.Contains(SceneText.T(spanish, "turn-limit.FIRST_TURN_NO_ATTACK")) == noAttack, "The first-turn banner does not list the engine's limits: " + text);
        Require(model.Player.EnergyZone.Next == null, "The Energy Zone shows Energy on turn 1.");
        Require(!model.Decision!.Actions.Any(a => a.Role is ActionRole.AttachEnergy or ActionRole.Evolve), "Turn 1 offers Energy or evolving.");
        if (noAttack) Require(!model.Decision.Actions.Any(a => a.Role == ActionRole.Attack), "pocket-v1 offers an attack on turn 1.");
        table.Save(capture);
        for (int i = 0; i < 60 && view.FirstTurnBannerShown; i++) Table.Wait(100);
        Require(!view.FirstTurnBannerShown, "The first-turn banner did not go after its time.");
    }

    /// <summary>A second hit on a Pokémon whose first hit is still shown has its own full time: it does not go when the first one's is up.</summary>
    private static void LaterHit(PreparedScenes scenes)
    {
        using var table = new Table(scenes, spanish: false, 300);
        table.Deal("pikachu-ex", "honey-gather", "pocket-v4", youFirst: true);
        table.PlaceActiveOnly();
        table.Until(() => table.Admitted() && table.View.MomentsShown.Count == 0);
        var model = table.View.Presentation!;
        CardMomentPresentation Hit(int sequence) => new(sequence, CardMomentKind.Hit, model.ViewerId, model.Player.Active.Pokemon!.InstanceId) { Amount = 30 };
        void Show(int revision, params int[] sequences) => table.View.ShowPreview(model with { Revision = model.Revision + revision, Events = model.Events with { Moments = [.. sequences.Select(Hit)] } });
        bool Shown(int sequence) => table.View.MomentsShown.Any(m => m.Moment.EventSequence == sequence);
        Show(1, 100001);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 900) Table.Wait(10);
        Show(2, 100002);
        clock.Restart();
        Require(Shown(100001) && Shown(100002), "Two hits on one Pokémon are not shown together.");
        table.Until(() => !Shown(100001));
        Require(Shown(100002) && clock.ElapsedMilliseconds < 1700, "The second hit went with the first, after " + clock.ElapsedMilliseconds + " ms.");
        table.Until(() => !Shown(100002));
        Require(clock.ElapsedMilliseconds >= 1700, "The second hit was shown for only " + clock.ElapsedMilliseconds + " ms.");
        table.View.ShowPreview(null);
    }

    /// <summary>The coins flipped for Asleep and Burned at the Checkup stand on both players' Pokémon with what they led to, all of it inside the narrowest table.</summary>
    private static void RecoveryCoins(PreparedScenes scenes, bool spanish, double scale)
    {
        using var table = new Table(scenes, spanish, 300);
        table.Deal("pikachu-ex", "honey-gather", "pocket-v4", youFirst: true);
        table.PlaceActiveOnly();
        table.Until(() => table.Admitted() && table.View.MomentsShown.Count == 0);
        table.View.SetTextScale(scale);
        var model = table.View.Presentation!;
        int shown = 0;
        foreach (var from in new[] { StatusCondition.Asleep, StatusCondition.Burned })
            foreach (bool over in new[] { true, false })
            {
                CardMomentPresentation Flip(PlayerBoardPresentation seat, int number) => new(200000 + shown * 2 + number, CardMomentKind.Coins, seat.PlayerId, seat.Active.Pokemon!.InstanceId) { Coins = [over], RecoveryFrom = from, Recovered = over };
                table.View.ShowPreview(model with { Revision = model.Revision + ++shown, Events = model.Events with { Moments = [Flip(model.Player, 0), Flip(model.Opponent, 1)] } });
                Table.Wait(350);
                string text = SceneText.T(spanish, (from == StatusCondition.Asleep ? "moment-asleep-" : "moment-burned-") + (over ? "over" : "still"));
                var pills = table.View.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "moment_recovery" && (b.Child as TextBlock)?.Text == text).ToArray();
                Require(pills.Length == 2, $"'{text}' is on {pills.Length} cards instead of 2.");
                Require(table.View.GetVisualDescendants().OfType<Grid>().Count(g => g.Name == (over ? "coin_heads" : "coin_tails")) == 2, "The recovery coins are not both drawn: " + text);
                foreach (var pill in pills)
                {
                    double left = pill.TranslatePoint(default, table.View)!.Value.X;
                    Require(left >= 0 && left + pill.Bounds.Width <= table.View.Bounds.Width, $"'{text}' runs off the table: {left:0.#} to {left + pill.Bounds.Width:0.#}.");
                }
                table.Save($"recovery-{from.ToString().ToLowerInvariant()}-{(over ? "over" : "still")}{(spanish ? "-es-150" : "-en")}");
                table.Until(() => table.View.MomentsShown.Count == 0);
            }
        table.View.ShowPreview(null);
    }

    /// <summary>Plays a seeded match through the table: your Active alone, End Turn every turn, until the engine ends it.</summary>
    private static int FullMatch(PreparedScenes scenes)
    {
        using var table = new Table(scenes, spanish: false, 700);
        var view = table.View;
        table.Deal("pikachu-ex", "honey-gather", "pocket-v4", youFirst: null);
        var first = view.Presentation!.SessionId;
        table.PlaceActiveOnly();
        int ends = 0;
        while (view.Presentation?.Result == null)
        {
            table.Until(() => view.Presentation?.Result != null || (table.Admitted() && view.Presentation!.Decision != null), 30000);
            var model = view.Presentation!;
            if (model.Result != null) break;
            Require(model.Decision!.Choice == null, "The match asked you a choice the check does not answer: " + model.Decision.Prompt);
            Require(model.Decision.Actions.Any(a => a.Role == ActionRole.EndTurn), "Your turn offers no End Turn.");
            long revision = model.Revision;
            table.Tap(view.Stage!.EndTurnButton);
            table.Until(() => view.Presentation!.Revision > revision, 30000);
            Require(++ends <= 40, "The match did not end within 40 of your turns.");
        }
        var done = view.Presentation!;
        Require(done.Turn.Status == MatchStatusView.Finished && done.Result != null, "The match did not finish.");
        // The hit that ended it is seen on the board before the result covers it.
        Require(view.MomentsShown.Count > 0 && !view.ResultShown, "The result covers the hit that ended the match: " + done.Result!.Reason + ", result shown " + view.ResultShown + ", " + view.MomentsShown.Count + " moments shown of "
            + done.Events.Moments.Length + ".");
        table.Until(() => table.Named<Button>("result_play_again") != null && table.Named<Button>("result_change_decks") != null && table.Named<Border>("result_sheet") != null);
        table.Save("match-flow-finished");
        Require(done.Events.Tallies.Any(t => t.DamageDealt > 0), "The match ended without any damage counted.");

        // Play again deals the same decks under the same ruleset.
        Require(table.Session.LastDecks is { PlayerDeck: "pikachu-ex", OpponentDeck: "honey-gather", RulesetId: "pocket-v4" }, "The match's decks were not kept for Play again.");
        table.Tap(table.Named<Button>("result_play_again")!);
        table.Until(() => view.Presentation is { Turn.Status: MatchStatusView.Setup, Decision.Opening: not null } p && p.SessionId != first && table.Admitted());
        Require(table.Session.LastDecks is { PlayerDeck: "pikachu-ex", OpponentDeck: "honey-gather" }, "Play again changed the decks.");

        // Change decks: concede this one, then the result's Change decks opens the New match sheet.
        table.Tap(table.Named<Button>("opening_menu")!);
        table.Until(() => table.Named<Button>("menu_concede") is { IsEnabled: true });
        table.Tap(table.Named<Button>("menu_concede")!);
        table.Until(() => table.Named<Button>("concede_confirm") != null);
        table.Tap(table.Named<Button>("concede_confirm")!);
        table.Until(() => view.Presentation?.Result != null && table.Named<Button>("result_change_decks") != null);
        table.Tap(table.Named<Button>("result_change_decks")!);
        table.Until(() => view.NewMatchShown && table.Named<Button>("newmatch_start") != null);
        table.Save("match-flow-change-decks");
        return done.Turn.Number;
    }

    /// <summary>
    /// The match history (Milestone 6 G4), in new sessions as after a restart: the two matches <see cref="FullMatch"/> ended, the newest first; Clear asks, and
    /// Cancel keeps them; a damaged file opens as an empty list.
    /// </summary>
    private static void History(PreparedScenes scenes, int turns)
    {
        string file = Path.Combine(NewMatchPreferences.Folder!, "match-history.json");
        string kept = File.ReadAllText(file);
        foreach (bool spanish in new[] { false, true })
        {
            using var table = new Table(scenes, spanish, 40);
            var rows = Open(table);
            Require(rows.Length == 2, "The match history does not list the two finished matches after a restart: " + rows.Length);
            string T(string key) => SceneText.T(spanish, key);
            string[] newest = Texts(rows[0]), oldest = Texts(rows[1]);
            Require(newest[0] == T("result-you-lose") + " · " + T("result-reason.concede"), "The newest result is not the concede: " + newest[0]);
            var decks = table.Session.Decks;
            string Deck(string id) => decks.Single(d => d.Id == id).DisplayName;
            Require(newest.Concat(oldest).Count(t => t == string.Format(System.Globalization.CultureInfo.InvariantCulture, T("match-history-decks"), Deck("pikachu-ex"), Deck("honey-gather"))) == 2, "The decks are not named.");
            Require(oldest[2].EndsWith(string.Format(System.Globalization.CultureInfo.InvariantCulture, T("result-turns"), turns), StringComparison.Ordinal), "The turns are not those played: " + oldest[2]);
            Require(oldest[3].Contains(DateTime.Now.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), "The date is missing: " + oldest[3]);
            table.Save("match-history-" + (spanish ? "es" : "en"));
            table.Tap(table.Named<Button>("match_history_clear")!);
            table.Until(() => table.Named<Button>("match_history_clear_cancel") != null);
            table.Save("match-history-clear-" + (spanish ? "es" : "en"));
            table.Tap(table.Named<Button>("match_history_clear_cancel")!);
            table.Until(() => Rows(table).Length == 2);
        }
        Require(File.ReadAllText(file) == kept, "Looking at the match history changed it.");
        using (var table = new Table(scenes, spanish: false, 40))
        {
            Open(table);
            table.Tap(table.Named<Button>("match_history_clear")!);
            table.Until(() => table.Named<Button>("match_history_clear_confirm") != null);
            table.Tap(table.Named<Button>("match_history_clear_confirm")!);
            table.Until(() => table.Named<StackPanel>("match_history") != null);
            Require(Rows(table).Length == 0 && table.Named<Button>("match_history_clear") == null && !File.Exists(file), "Clear history left results.");
            table.Save("match-history-empty");
        }
        File.WriteAllText(file, kept[..(kept.Length / 2)]);
        using (var table = new Table(scenes, spanish: false, 40)) Require(Open(table).Length == 0, "A damaged match history is not an empty list.");

        static Border[] Rows(Table table) => [.. table.View.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "match_history_row" && b.IsEffectivelyVisible)];
        static string[] Texts(Border row) => [.. row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")];
        static Border[] Open(Table table)
        {
            table.Until(() => table.View.Stage?.MenuButton is { Bounds.Width: > 0 });
            table.Tap(table.View.Stage!.MenuButton!);
            table.Until(() => table.Named<Button>("menu_match-history") != null);
            table.Tap(table.Named<Button>("menu_match-history")!);
            table.Until(() => table.Named<StackPanel>("match_history") != null);
            return Rows(table);
        }
    }

    /// <summary>
    /// In Spanish the engine's own words are Spanish too: the opening prompt the engine sends, and every Battle Log line (turns, draws, plays, attacks), with the
    /// card names the card data prints in Spanish.
    /// </summary>
    private static void SpanishPromptsAndLog(PreparedScenes scenes)
    {
        using var table = new Table(scenes, spanish: true, 900);
        var view = table.View;
        table.Deal("pikachu-ex", "honey-gather", "pocket-v4", youFirst: true);
        string prompt = view.Presentation!.Decision!.Prompt;
        Require(prompt.StartsWith("Elige tu Pokémon Activo", StringComparison.Ordinal), "The opening prompt is not Spanish: " + prompt);
        for (int i = 0; i < 60 && view.CoinBannerShown; i++) Table.Wait(100);
        Require(view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == prompt && t.IsEffectivelyVisible), "The opening tray does not show the engine's Spanish prompt.");
        table.Save("spanish-opening-prompt");
        table.PlaceActiveOnly();
        for (int ends = 0; ends < 2; ends++)
        {
            table.Until(() => table.Admitted() && view.Presentation!.Decision?.Actions.Any(a => a.Role == ActionRole.EndTurn) == true, 30000);
            long revision = view.Presentation!.Revision;
            table.Tap(view.Stage!.EndTurnButton);
            table.Until(() => view.Presentation!.Revision > revision, 30000);
        }
        table.Until(() => table.Admitted() && view.Presentation!.Decision != null, 30000);
        table.Tap(view.Stage!.MenuButton!);
        table.Until(() => table.Named<Button>("menu_battle-log") != null);
        table.Tap(table.Named<Button>("menu_battle-log")!);
        table.Until(() => view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Name == "battle_log_line"));
        var lines = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "battle_log_line").Select(t => t.Text ?? "").ToList();
        Require(lines.Any(l => l.StartsWith("Empieza la partida.", StringComparison.Ordinal)) && lines.Any(l => l.StartsWith("Turno ", StringComparison.Ordinal))
            && lines.Any(l => l.Contains(" robó ", StringComparison.Ordinal)), "The Battle Log is not Spanish: " + string.Join(" | ", lines));
        string[] english = ["Match started", "Turn ", " drew ", " ended their turn", " put ", " attached ", " used "];
        Require(!lines.Any(l => english.Any(word => l.Contains(word, StringComparison.Ordinal))), "The Spanish Battle Log has English lines: " + string.Join(" | ", lines));
        table.Save("spanish-battle-log");
    }

    private sealed class Table : IDisposable
    {
        public ClientSession Session { get; }
        public BattlefieldView View { get; }
        private readonly Window _host;
        public Table(PreparedScenes scenes, bool spanish, long seed)
        {
            Session = new ClientSession(scenes.Catalog!, nextSeed: () => ++seed) { History = ResultHistory.OnDevice() };
            View = new BattlefieldView(scenes, spanish, 1, liveFactory: _ => Session);
            _host = new Window { Width = 360, Height = 640, Content = View }; _host.Show(); Pump();
        }
        /// <summary>Deals until the coin gives the wanted first player (any when null).</summary>
        public void Deal(string you, string them, string ruleset, bool? youFirst)
        {
            for (int deal = 0; ; deal++)
            {
                Complete(Session.StartNewMatchAsync(you, them, ruleset));
                Until(() => View.Presentation is { Decision.Opening: not null } && Admitted() && View.OpeningShown);
                var model = View.Presentation!;
                if (youFirst == null || (model.Turn.FirstPlayerId == model.ViewerId) == youFirst) return;
                Require(deal < 16, "Sixteen deals never gave the wanted first player.");
            }
        }
        public void PlaceActiveOnly()
        {
            string active = View.Presentation!.Decision!.Opening!.Candidates[0].InstanceId;
            var tile = View.GetVisualDescendants().OfType<CardTile>().First(t => t.Card.InstanceId == active && t.Name != "parked_card");
            tile.BringIntoView(); Pump();
            Tap(tile);
            Until(() => Admitted() && Session.OpeningDraft?.ActiveId == active && Named<Button>("submit_opening")?.IsEnabled == true);
            Tap(Named<Button>("submit_opening")!);
            Until(() => View.Presentation!.Turn.Status != MatchStatusView.Setup);
        }
        public bool Admitted() => View.Presentation != null && Session.CanAdmit(DisplayStamp.Of(View.Presentation));
        public void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), _host)!.Value;
            _host.MouseDown(point, MouseButton.Left); _host.MouseUp(point, MouseButton.Left); Pump();
        }
        public T? Named<T>(string name) where T : Control => View.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
        public void Save(string name)
        {
            Pump();
            using var frame = _host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        public void Until(Func<bool> predicate, int timeout = 15000)
        {
            var timer = Stopwatch.StartNew();
            // Waits in frames, so the banners' dispatcher timers run as they would in the app.
            while (!predicate()) { Wait(10); if (timer.ElapsedMilliseconds > timeout) throw new InvalidOperationException("Match flow check timed out."); }
        }
        private void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
        public static void Wait(int ms)
        {
            var frame = new DispatcherFrame();
            using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, ms, Timeout.Infinite);
            Dispatcher.UIThread.PushFrame(frame); Pump();
        }
        public void Dispose()
        {
            _host.Close(); Pump();
            var close = Session.CloseAsync(); Until(() => close.IsCompleted);
        }
    }

    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
