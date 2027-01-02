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
/// The New match sheet (plan step 3): the menu opens it; your deck and the AI's, Random at first, are shown as chosen, and each opens the decks, where every packaged
/// one is listed and one is picked by mouse and by touch; Start deals a live match that opens at your opening placement; the picks are remembered.
/// Run in English at 1x and in Spanish at 1.5x text on a 360 x 640 phone, and once on a wide desktop window.
/// </summary>
public static class NewMatchChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        string folder = Path.Combine(Path.GetTempPath(), "pocket-new-match-" + Guid.NewGuid().ToString("N"));
        string? previous = NewMatchPreferences.Folder;
        NewMatchPreferences.Folder = folder;
        try
        {
            Check(scenes, spanish: false, scale: 1, 360, 640, touch: false, "new-match-en-360x640", first: true);
            Check(scenes, spanish: true, scale: 1.5, 360, 640, touch: true, "new-match-es-150-360x640");
            Check(scenes, spanish: false, scale: 1, 1366, 768, touch: false, "new-match-1366x768");
            CheckSaved(scenes, spanish: false, scale: 1, "saved-decks-en-360x640");
            CheckSaved(scenes, spanish: true, scale: 1.5, "saved-decks-es-150-360x640");
        }
        finally { NewMatchPreferences.Folder = previous; try { Directory.Delete(folder, true); } catch (IOException) { } }
        File.WriteAllText("artifacts/new-match-evidence.json", JsonSerializer.Serialize(new { MenuOpensSheet = true, EveryDeckListed = true, RandomIsDefault = true,
            MousePick = true, TouchPick = true, StartOpensPlacement = true, CoinBannerBothResults = true, PicksRemembered = true, LevelPicked = true, SavedDecks = true, SpanishLargeText = true, Desktop = true }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("New match: the menu opens the sheet, each side's deck opens the decks, which list every one with Random first for the AI, mouse and touch picks, Start deals a live match at the opening placement with a first-player banner (both results seen), the picks are remembered, and saved decks head the list, with the reason when one cannot be played (EN 1x, ES 1.5x, desktop).");
    }

    private static void Check(PreparedScenes scenes, bool spanish, double scale, double width, double height, bool touch, string capture, bool first = false)
    {
        long seed = 500;
        var session = new ClientSession(scenes.Catalog!, nextSeed: () => ++seed);
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        var host = new Window { Width = width, Height = height, Content = view }; host.Show(); Pump();
        Until(() => view.Stage?.MenuButton != null);
        var decks = session.Decks;
        string ruleset = session.DefaultRulesetId;
        Require(decks.Length >= 13, "The packaged decks are missing from the session.");

        Tap(view.Stage!.MenuButton!);
        Until(() => Named<Button>("menu_new-match") != null);
        Tap(Named<Button>("menu_new-match")!);
        Until(() => view.NewMatchShown && Named<Button>("newmatch_start") != null && Named<Button>("newmatch_opponent") != null);
        var sheet = Named<Border>("new_match_sheet")!;
        Require(sheet.Bounds.Width <= OverlaySurface.NewMatch.MaxWidthIn(width) + 1 && sheet.Bounds.Bottom >= host.Bounds.Height - 30, "The New match sheet is not a bottom sheet of at most its width for this window.");
        Require(Chosen("newmatch_opponent") == SceneText.T(spanish, "random-deck"), "Random is not the AI's default deck.");
        Require(Named<Button>("newmatch_start")!.IsEnabled, "Start is not enabled with a deck picked.");
        Save(host, capture);
        foreach (string side in new[] { "newmatch_player", "newmatch_opponent" })
        {
            Open(side);
            foreach (var deck in decks)
                Require(Find<Button>("deck_row_" + deck.Id) is { } row && row.IsEnabled == deck.IsPlayableUnder(ruleset), side + ": the deck list is missing or misstates " + deck.Id + ".");
            Require(Find<Button>("deck_random")?.Classes.Contains("primary") == (side == "newmatch_opponent" ? true : null), side + ": Random is the AI's alone, and chosen at first.");
            Tap(Named<Button>("decks_close")!); Until(() => view.NewMatchShown && Named<Button>(side) != null);
        }

        Pick("newmatch_player", "pikachu-ex");
        Pick("newmatch_opponent", "honey-gather");
        Require(Level() == (first ? "normal" : "hard"), "The sheet does not show the default level first, then the one picked last: " + Level() + ".");
        foreach (string level in new[] { "easy", "expert", "hard" })
        {
            Tap(Find<Button>("newmatch_level_" + level)!);
            Until(() => view.NewMatchShown && Named<Button>("newmatch_start") != null && Level() == level);
            Require(NewMatchPreferences.Load().Level == level, "The level was not remembered.");
        }
        var energy = Find<Button>("newmatch_player")!.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "energy_lightning");
        Require(energy, "The chosen deck does not show its Energy type.");
        Save(host, capture + "-picked");
        Tap(Named<Button>("newmatch_start")!);
        Until(() => session.Started && !view.NewMatchShown && view.Presentation is { Decision.Opening: not null } && view.OpeningShown);
        var live = view.Presentation!;
        Require(session.LastDecks?.Level == "hard", "The match was not started at the level picked.");
        Require(live.Turn.Status == MatchStatusView.Setup && live.Hand.Cards.Length == 5 && live.Table?.RulesetId == ruleset, "Start did not deal a new match at the opening placement.");
        Require(view.CoinBannerShown && view.CoinBannerText == ExpectedCoin(), "The first-player banner is missing or names the wrong player.");
        Save(host, capture + "-started");
        // Dispatcher timers run only while the dispatcher waits in a frame, so wait in frames until the banner's time is up.
        for (int i = 0; i < 40 && view.CoinBannerShown; i++) Wait(100);
        Require(!view.CoinBannerShown, "The first-player banner did not go after its time.");
        Require(view.OpeningShown && view.Presentation!.Decision?.Opening != null, "The banner going took the opening placement with it.");
        if (!touch && width < 400)
        {
            // Both coin results, from the engine's turn order: new deals until each player has gone first once.
            var seen = new HashSet<bool>();
            for (int deal = 0; deal < 16 && seen.Count < 2; deal++)
            {
                Complete(session.StartNewMatchAsync("pikachu-ex", "honey-gather"));
                Until(() => view.Presentation is { Turn.Status: MatchStatusView.Setup } p && p.SessionId != live.SessionId && view.CoinBannerShown);
                live = view.Presentation!;
                Require(view.CoinBannerText == ExpectedCoin() && live.Hand.Cards.Length == 5, "A new deal did not show its first player and a five-card hand.");
                if (seen.Add(live.Turn.FirstPlayerId == live.ViewerId)) Save(host, capture + (live.Turn.FirstPlayerId == live.ViewerId ? "-coin-you" : "-coin-opponent"));
            }
            Require(seen.Count == 2, "Sixteen deals never showed both coin results.");
            // Conceded while the banner is still up: the result is not covered by it.
            Complete(session.StartNewMatchAsync("pikachu-ex", "honey-gather")); Until(() => view.CoinBannerShown);
            Complete(session.ConcedeAsync()); Until(() => view.Presentation?.Result != null);
            Require(!view.CoinBannerShown, "The first-player banner covers the result of a match conceded at its start.");
            Until(() => view.ResultShown);
        }

        var saved = NewMatchPreferences.Load();
        Require(saved is { PlayerDeck: "pikachu-ex", OpponentDeck: "honey-gather", OpponentRandom: false }, "The picks were not remembered: " + saved + ".");
        // Back to Random for the next run, by reopening the sheet: the remembered picks are preselected.
        view.OpenNewMatch(); Until(() => view.NewMatchShown && Named<Button>("newmatch_opponent") != null);
        Require(Chosen("newmatch_player") == Name("pikachu-ex") && Chosen("newmatch_opponent") == Name("honey-gather"), "The remembered picks are not preselected.");
        Pick("newmatch_opponent", null);
        Require(NewMatchPreferences.Load().OpponentRandom, "Going back to Random was not remembered.");
        view.CloseOverlay(); Pump();
        host.Close(); Pump();
        Complete(session.CloseAsync());

        string Level() => session.Levels.Single(id => Find<Button>("newmatch_level_" + id)?.Classes.Contains("primary") == true);
        string Name(string id) => decks.Single(d => d.Id == id).DisplayName;
        string Chosen(string side) => Find<Button>(side)!.GetVisualDescendants().OfType<TextBlock>().First().Text!;
        void Open(string side) { Until(() => Named<Button>(side) is { IsArrangeValid: true }); Tap(Named<Button>(side)!); Until(() => Find<Button>("deck_row_pikachu-ex") != null); }
        void Pick(string side, string? deck)
        {
            Open(side);
            string name = deck == null ? "deck_random" : "deck_row_" + deck;
            var row = Find<Button>(name) ?? throw new InvalidOperationException("No row " + name + ".");
            row.BringIntoView(); Pump(); Pump();
            Tap(row);
            Until(() => view.NewMatchShown && Find<Button>(side) != null);
            Require(Chosen(side) == (deck == null ? SceneText.T(spanish, "random-deck") : Name(deck)), "Picking a deck did not show it.");
        }
        void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            if (touch) { var finger = host.TouchBegin(point); host.TouchEnd(finger, point); finger.Dispose(); }
            else { host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left); }
            Pump();
        }
        string ExpectedCoin() => SceneText.T(spanish, view.Presentation!.Turn.FirstPlayerId == view.Presentation.ViewerId ? "coin-you-first" : "coin-opponent-first");
        T? Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
        T? Find<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name);
    }

    /// <summary>
    /// The player's own decks (Milestone 8 B2): they head the list without a restart, a damaged one and one with a missing card say why and cannot be picked, a
    /// deleted one is gone, a match is dealt from one, and Play again goes once its deck is deleted.
    /// </summary>
    private static void CheckSaved(PreparedScenes scenes, bool spanish, double scale, string capture)
    {
        ClientSession Launch() => new(scenes.Catalog!, nextSeed: () => 900) { DeckFiles = SavedDeckFiles.OnDevice() };
        var session = Launch();
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        Until(() => view.Stage?.MenuButton != null);
        T? Find<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name);
        void Open()
        {
            view.CloseOverlay(); Pump(); view.OpenNewMatch(); Until(() => view.NewMatchShown && Find<Button>("newmatch_player") != null);
            Find<Button>("newmatch_player")!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Until(() => Find<Button>("deck_row_pikachu-ex") != null);
        }
        string? Reason(string id) => Find<Button>("deck_row_" + id)!.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "deck_reason")?.Text;
        Open();
        int packaged = session.Decks.Length;
        var pikachu = session.DeckContents("pikachu-ex")!;
        string mine = session.SaveDeck(pikachu with { Name = "Storm" })!.Id;
        string missing = session.SaveDeck(pikachu with { Name = "Tomorrow", Cards = pikachu.Cards.SetItem(0, new("ZZ:ZZ-001", "Card Of Tomorrow", 2)) })!.Id;
        string doomed = session.SaveDeck(pikachu with { Name = "Doomed" })!.Id;
        Open();
        Require(session.Decks.Length == packaged + 3 && Find<Button>("deck_row_" + mine) is { IsEnabled: true },
            "A saved deck did not appear in New match without a restart.");
        Require(Find<Button>("deck_row_" + missing) is { IsEnabled: false } && Reason(missing)!.Contains("Card Of Tomorrow", StringComparison.Ordinal), "A deck with a missing card does not name it.");
        Require(session.DeleteDeck(doomed), "The deck was not deleted."); Open();
        Require(Find<Button>("deck_row_" + doomed) == null, "A deleted deck is still listed.");
        host.Close(); Pump(); Complete(session.CloseAsync());

        // The next launch, after one file was damaged.
        File.WriteAllText(ClientStorage.PathOf(Path.Combine("my-decks", "broken.json"))!, "{ not json");
        session = Launch();
        view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        Until(() => view.Stage?.MenuButton != null); Open();
        Require(Find<Button>("deck_row_broken") is { IsEnabled: false } && Reason("broken") == SceneText.T(spanish, "deck-damaged"), "A damaged deck does not say so.");
        Require(session.Decks.Take(3).All(d => d.IsSaved) && !session.Decks[3].IsSaved && Find<Button>("deck_row_" + mine)!.IsEnabled, "The saved decks are not first after a restart.");
        Save(host, capture);
        view.CloseOverlay(); Pump();
        Complete(session.StartNewMatchAsync(mine, "honey-gather")); Until(() => view.Presentation?.Decision?.Opening != null);
        Complete(session.ConcedeAsync()); Until(() => view.ResultShown && Find<Button>("result_play_again") != null);
        Require(session.Summarize(view.Presentation!)?.You.Deck == "Storm", "The result does not name the saved deck.");
        foreach (var deck in session.Decks.Where(d => d.IsSaved)) session.DeleteDeck(deck.Id);
        Require(session.Summarize(view.Presentation!)?.You.Deck == "Storm", "Deleting the deck changed the result.");
        // Drawn again, as Settings does, the result no longer offers the deck that is gone.
        view.SetLanguage(spanish); Until(() => view.ResultShown && Find<Button>("result_change_decks") != null);
        Require(!session.CanPlayAgain && Find<Button>("result_play_again") == null, "A deleted deck can be played again.");
        host.Close(); Pump(); Complete(session.CloseAsync());
    }

    private static void Save(Window host, string name)
    {
        Pump();
        using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
        frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    private static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, ms, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("New match check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
