using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The definition of done for "the table draws whatever the ruleset describes": a ruleset the client does not ship (Bench 5,
/// 4 points to win) and a match recorded under it sit in a local content folder, and the client draws five Bench slots and
/// "0 / 4" with no code change. The packaged matches still draw their own ruleset's table in the same session.
/// </summary>
public static class TableContractChecks
{
    private const string Scenario = "contract-bench5", RulesetId = "contract-bench5-points4";

    /// <summary>Decks are content too: the local folder's two decks join the packaged ones, the short one listed with its reason, with no code change.</summary>
    private static void CheckDecks(PreparedMatchCatalog catalog)
    {
        var decks = catalog.Decks;
        Require(decks.Length >= 15, $"Expected the packaged decks plus two local ones, got {decks.Length}.");
        var local = decks.SingleOrDefault(d => d.Id == "contract-deck");
        Require(local is { DisplayName: "Table contract deck", CardCount: 20 } && local.IsPlayableUnder(RulesetId) && local.IsPlayableUnder("pocket-v4")
            && local.EnergyTypes.SequenceEqual(["lightning"]), "A local deck did not join the deck list as a playable deck.");
        var shortDeck = decks.SingleOrDefault(d => d.Id == "contract-short");
        Require(shortDeck is { CardCount: 19 } && !shortDeck.IsPlayableUnder(RulesetId)
            && shortDeck.Problems[RulesetId].Select(p => p.Code).SequenceEqual(["INVALID_DECK_SIZE"]), "A short local deck was not listed with its reason.");
        Require(decks.Single(d => d.Id == "pikachu-ex").IsPlayableUnder("pocket-v4"), "A packaged deck is missing or unplayable.");
    }

    public static void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        CheckData();
        CheckBenchGeometry();
        CheckHandFan();
        CheckHostFolders();
        // data/client-fixtures/table-contract is laid out as a local content folder; tools/PrepareClientFixtures writes it.
        string folder = Path.Combine(RepositoryRoot(), "data", "client-fixtures", "table-contract");
        string? previous = Environment.GetEnvironmentVariable(ContentFolder.EnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(ContentFolder.EnvironmentVariable, folder);
            var scenes = SceneResources.LoadFreshAsync(Scenario).GetAwaiter().GetResult();
            var table = scenes.English.Table ?? throw new InvalidOperationException("Projection carries no table shape.");
            Require(table is { RulesetId: RulesetId, BenchCapacity: 5, PointsToWin: 4 }, "Table shape does not follow the ruleset: " + table);
            Require(scenes.Catalog!.Scenarios.Contains("01-card-energy") && scenes.Catalog.RulesetIds.Contains(RulesetId), "Local content did not join the packaged content.");
            CheckDecks(scenes.Catalog);
            Render(scenes, "table-contract-preview", 5, 4);

            var session = new ClientSession(scenes.Catalog);
            var view = new BattlefieldView(scenes, liveFactory: _ => session);
            var window = new Window { Width = 360, Height = 640, Content = view };
            window.Show(); Pump();
            Complete(session.StartAsync(Scenario)); Ready(view);
            Require(session.Controller.ActiveRuleset.RulesetId == RulesetId, "Live match did not restore under its recorded ruleset.");
            CheckStage(view, 5, 4, "table-contract-live");
            Complete(session.StartAsync("01-card-energy")); Ready(view);
            Require(session.Controller.ActiveRuleset.RulesetId == "pocket-v4", "Packaged match did not switch back to its own ruleset.");
            CheckStage(view, 3, 3, "table-contract-packaged");
            window.Close(); Pump();
            Complete(session.CloseAsync());
        }
        finally
        {
            Environment.SetEnvironmentVariable(ContentFolder.EnvironmentVariable, previous);
        }
        Console.WriteLine("Table contract passed: a new ruleset (Bench 5, 4 points) from a local folder draws 5 Bench slots and \"0 / 4\" with no code change; packaged pocket-v4 still draws 3 and \"/ 3\"; the folder's decks join the packaged ones, the short one listed with its reason.");
    }

    /// <summary>
    /// What a release APK relies on: art packaged with the host is registered per card when no artwork folder exists and opens and
    /// decodes, and the host's external folder (Android's adb-writable files folder) is searched for content and art.
    /// </summary>
    private static void CheckHostFolders()
    {
        string manifest = File.ReadAllText(Path.Combine(RepositoryRoot(), "data", "images", "artwork.json"));
        var packaged = SceneResources.RegisterArtwork(manifest, null, "avares://PocketEngine.Client.Smoke/Assets/Art/");
        Require(packaged.Keys.Order(StringComparer.Ordinal).SequenceEqual(["A1:A1-089", "A1:A1-225"]),
            "Packaged art should register exactly the two packaged cards: " + string.Join(", ", packaged.Keys));
        Require(SceneResources.RegisterArtwork(manifest, null, null).IsEmpty, "No folder and no package should register no art.");
        using (var cache = new ArtworkCache())
        {
            var result = cache.RequestAsync(packaged["A1:A1-089"], 160).GetAwaiter().GetResult();
            Require(result.Lease != null, "Packaged art did not decode: " + result.Kind);
            result.Lease!.Dispose();
        }

        string external = Path.Combine(Path.GetTempPath(), "pocket-engine-external-" + Guid.NewGuid().ToString("N"));
        string? previousContent = Environment.GetEnvironmentVariable(ContentFolder.EnvironmentVariable);
        string? previousArt = Environment.GetEnvironmentVariable(ArtworkFolder.EnvironmentVariable);
        try
        {
            Directory.CreateDirectory(Path.Combine(external, "content"));
            Directory.CreateDirectory(Path.Combine(external, "artwork"));
            Environment.SetEnvironmentVariable(ContentFolder.EnvironmentVariable, null);
            Environment.SetEnvironmentVariable(ArtworkFolder.EnvironmentVariable, null);
            HostFolders.External = external;
            Require(ContentFolder.Candidates().Contains(Path.Combine(external, "content")), "The host's external folder is not searched for content.");
            Require(ArtworkFolder.Candidates().Contains(Path.Combine(external, "artwork")), "The host's external folder is not searched for art.");
        }
        finally
        {
            HostFolders.External = null;
            Environment.SetEnvironmentVariable(ContentFolder.EnvironmentVariable, previousContent);
            Environment.SetEnvironmentVariable(ArtworkFolder.EnvironmentVariable, previousArt);
            Directory.Delete(external, true);
        }
    }

    /// <summary>Strings exist in every locale for every key, and every Energy type has a look.</summary>
    private static void CheckData()
    {
        var english = ClientContent.StringsFor("en");
        var spanish = ClientContent.StringsFor("es");
        var missing = english.Keys.Except(spanish.Keys).Concat(spanish.Keys.Except(english.Keys)).ToArray();
        Require(english.Count > 0 && missing.Length == 0, "Locales disagree on string keys: " + string.Join(", ", missing));
        Require(ClientContent.Text("es", "no-such-key") == "no-such-key", "A missing string must fall back to its key.");
        Require(Enum.GetValues<EnergyType>().All(ClientContent.EnergyTypes.ContainsKey), "An Energy type has no theme entry.");
        Require(ClientTheme.RequiredColors.All(ClientTheme.Palette.ContainsKey), "table-theme.json lacks a colour role.");
        foreach (var form in PackagedLayout.Default.Forms)
            foreach (string zone in TableLayout.RequiredZones) _ = form.Zone(zone, 3, form.MaxStage);
    }

    /// <summary>
    /// Any Bench size from 1 to 8 fits the table: on both halves (the opponent's is the player's turned about the centre), no two
    /// zones overlap, Bench slots, piles, counters, the player's End Turn and menu buttons, the opponent's hand and a Stadium on either side included,
    /// and nothing leaves the stage.
    /// </summary>
    private static void CheckBenchGeometry()
    {
        string[] mirrored = ["active", "deck", "discard", "energy", "effects"];
        string[] single = ["endTurn", "opponentHand"];
        foreach (var form in PackagedLayout.Default.Forms)
            // Every shape the data names, and one between each two.
            foreach (double aspect in form.StageAspects.Concat(form.StageAspects.Zip(form.StageAspects.Skip(1), (a, b) => (a + b) / 2)))
                for (int capacity = 1; capacity <= 8; capacity++)
                {
                    // Stage units: x across the width, y down the height; a zone's height is a fraction of the width.
                    Rect Place(StageRect zone, bool opponent)
                    {
                        if (opponent) zone = zone.Turned();
                        return new(zone.X, zone.Y * aspect + .5, zone.W, zone.H * aspect);
                    }
                    var slots = form.BenchSlots(capacity, aspect);
                    Require(slots.Length == capacity, "Bench slot count mismatch.");
                    var placed = new List<(string Id, Rect Rect)>();
                    foreach (bool opponent in new[] { false, true })
                    {
                        string side = opponent ? "opponent " : "";
                        placed.AddRange(mirrored.Select(id => (side + id, Place(form.Zone(id, capacity, aspect), opponent))));
                        placed.AddRange(slots.Select((slot, i) => (side + "bench " + i, Place(slot, opponent))));
                    }
                    // The player's own HUD bar lies over the hand, below the stage.
                    placed.Add(("opponent hud", Place(form.Zone("hud", capacity, aspect), true)));
                    placed.AddRange(single.Select(id => (id, Place(form.Zone(id, capacity, aspect), false))));
                    placed.Add(("menu", Place(form.MenuZone(capacity, aspect), false)));
                    // A Bench of 3 (today's rulesets) has the menu button beside it; only a Bench that fills the row sends it to the corner below.
                    Require(form.MenuIsBeside(capacity) == capacity <= 3, $"The menu button is in the wrong place with Bench {capacity}.");
                    var stage = new Rect(0, 0, 1, 1).Inflate(1e-9);
                    foreach (var (id, rect) in placed)
                        Require(stage.Contains(rect), $"{id} leaves the stage with Bench {capacity} in form {form.Name} at aspect {aspect}.");
                    for (int i = 0; i < placed.Count; i++)
                        for (int j = i + 1; j < placed.Count; j++)
                            Require(!Overlap(placed[i].Rect, placed[j].Rect), $"{placed[i].Id} overlaps {placed[j].Id} with Bench {capacity} in form {form.Name} at aspect {aspect}.");
                    // One Stadium is in play at a time, on its owner's side.
                    foreach (bool opponent in new[] { false, true })
                    {
                        var stadium = Place(form.Zone("stadium", capacity, aspect), opponent);
                        Require(stage.Contains(stadium), $"Stadium leaves the stage in form {form.Name}.");
                        foreach (var (id, rect) in placed)
                            Require(!Overlap(stadium, rect), $"{(opponent ? "Opponent's" : "Player's")} Stadium overlaps {id} with Bench {capacity} in form {form.Name} at aspect {aspect}.");
                    }
                }
    }

    /// <summary>
    /// The hand fan: a full hand at the ruleset's limit fits the span and still shows the minimum strip of every card, a larger limit
    /// means narrower cards, a hand past the limit keeps the strip (and pans), and the fan turns symmetrically about its middle card.
    /// </summary>
    private static void CheckHandFan()
    {
        var style = PackagedLayout.Default.Hand;
        const double span = 331, preferred = 100;
        foreach (int limit in new[] { 1, 5, 10, 20, 60 })
        {
            double width = style.FitWidth(preferred, span, limit);
            double step = style.StepFor(limit, width, span);
            Require(width + (limit - 1) * step <= span + 1e-6, $"A full hand of {limit} does not fit the hand span.");
            Require(limit == 1 || step >= width * style.MinStrip - 1e-9, $"A full hand of {limit} shows less than the minimum strip.");
            Require(step <= width * style.Step + 1e-9, "Hand cards spread further apart than the fan step.");
            double crowded = style.StepFor(limit * 3, width, span);
            Require(limit == 1 || crowded >= width * style.MinStrip - 1e-9, "A hand past its limit dropped below the minimum strip.");
        }
        Require(style.FitWidth(preferred, span, 60) < style.FitWidth(preferred, span, 10), "The ruleset's hand limit does not set the overlap.");
        for (int count = 1; count <= 15; count++)
        {
            var (first, firstDrop) = style.Pose(0, count);
            var (last, lastDrop) = style.Pose(count - 1, count);
            Require(Math.Abs(first + last) < 1e-9 && first <= 0 && Math.Abs(firstDrop - lastDrop) < 1e-9 && Math.Abs(first) <= style.MaxTilt,
                $"The hand fan of {count} is not symmetric about its middle card.");
        }
    }

    /// <summary>Overlap by more than rounding: zones may touch.</summary>
    private static bool Overlap(Rect a, Rect b) => a.Intersect(b) is { Width: > 1e-6, Height: > 1e-6 };

    private static void Render(PreparedScenes scenes, string id, int bench, int points)
    {
        var view = new BattlefieldView(scenes);
        var window = new Window { Width = 360, Height = 640, Content = view };
        window.Show(); Pump();
        CheckStage(view, bench, points, id);
        // The geometry is what is drawn, at rest, with the hand expanded and at a fractional render scale.
        GeometryChecks.Drawn(view, id);
        view.ExpandHand(true); Pump(); GeometryChecks.Drawn(view, id + " with the hand expanded");
        window.SetRenderScaling(1.75); Pump(); GeometryChecks.Drawn(view, id + " expanded at render scale 1.75");
        view.ExpandHand(false); Pump(); GeometryChecks.Drawn(view, id + " at render scale 1.75");
        window.SetRenderScaling(1); Pump(); SafeArea(view, id);
        window.Close(); Pump();
    }

    /// <summary>
    /// The room system bars and a cutout take (layout rule 7), which Android has Avalonia put around the view as its padding: the table is laid
    /// out for what is left, nothing of it or of a surface over it lies under a bar, and it gets its size back when the bars go.
    /// </summary>
    private static void SafeArea(BattlefieldView view, string id)
    {
        var before = view.Geometry!;
        var bars = new Thickness(8, 24, 0, 48);
        var usable = new Rect(view.Bounds.Size).Deflate(bars);
        view.Padding = bars; Pump();
        GeometryChecks.Drawn(view, id + " between system bars");
        var room = view.Geometry!.StageArea;
        Require(Math.Abs(room.Width - usable.Width) < .01 && room.Height < before.StageArea.Height, $"{id}: the stage does not give way to the system bars.");
        Inside("the table");
        view.Stage!.MenuButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); Inside("the menu"); view.CloseOverlay(); Pump();
        view.Inspect(view.Presentation!.Player.Active.Pokemon!); Pump(); Inside("an inspected card"); view.CloseOverlay(); Pump();
        view.OpenNewMatch(); Pump(); Inside("New match"); view.CloseOverlay(); Pump();
        view.Padding = default; Pump();
        Require(view.Geometry!.SameAs(before), id + ": the table does not get its size back when the system bars go.");

        void Inside(string what)
        {
            foreach (var button in view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.FindAncestorOfType<ScrollViewer>() == null))
            {
                var at = new Rect(button.TranslatePoint(default, view)!.Value, button.Bounds.Size);
                Require(usable.Inflate(1.01).Contains(at), $"{id}: {button.Name ?? "a button"} of {what} is at {at}, under a system bar; the usable area is {usable}.");
            }
        }
    }

    private static void CheckStage(BattlefieldView view, int bench, int points, string id)
    {
        var model = view.Presentation ?? throw new InvalidOperationException("No scene.");
        var stage = view.Stage ?? throw new InvalidOperationException("No stage.");
        int playerSlots = stage.LayoutSnapshot.Count(p => p.Id.StartsWith(model.Player.PlayerId + ":bench:", StringComparison.Ordinal));
        Require(playerSlots == bench, $"{id}: expected {bench} Bench slots, drew {playerSlots}.");
        int opponentSlots = stage.LayoutSnapshot.Count(p => p.Id.StartsWith(model.Opponent.PlayerId + ":bench:", StringComparison.Ordinal));
        Require(model.Opponent.OpeningHidden || opponentSlots == bench, $"{id}: expected {bench} opponent Bench slots, drew {opponentSlots}.");
        // End Turn's label (Start before a match) is drawn after the button is styled, and still takes the primary button's ink.
        var endTurn = stage.EndTurnButton.GetVisualDescendants().OfType<TextBlock>().Single();
        Require(endTurn.Foreground is global::Avalonia.Media.ISolidColorBrush ink && ink.Color == ((global::Avalonia.Media.ISolidColorBrush)ClientTheme.Brush("primaryInk")).Color,
            $"{id}: the \"{endTurn.Text}\" label is not in the primary button's ink.");
        // The HUD bar draws one pip per point the ruleset asks for, and its accessible name carries the count.
        string expected = model.Player.Points + " / " + points;
        var bar = view.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "hud_bar"
            && global::Avalonia.Automation.AutomationProperties.GetName(b)?.EndsWith(expected, StringComparison.Ordinal) == true);
        Require(bar != null, $"{id}: no HUD bar names \"{expected}\" points.");
        int pips = bar!.GetVisualDescendants().OfType<StackPanel>().First(p => p.Name == "hud_pips").Children.Count;
        Require(pips == points, $"{id}: the HUD bar draws {pips} pips for {points} points.");
        // The opponent's bar sits flush on the stage's top-right corner, the player's on the window's bottom-left, over the hand and out of its input's way.
        var ownHud = stage.PlayerHud.Placed;
        var otherHud = stage.LayoutSnapshot.Single(p => p.Id == model.Opponent.PlayerId + ":hud").Bounds;
        var ownBar = stage.PlayerHud.Children.Single();
        double below = view.Bounds.Height - ownBar.TranslatePoint(new Point(0, ownBar.Bounds.Height), view)!.Value.Y;
        Require(stage.LayoutSnapshot.All(p => p.Bounds.Top >= otherHud.Top - .5) && Math.Abs(otherHud.Top) < 1
            && Math.Abs(ownHud.Left + otherHud.Right - stage.Bounds.Width) < 1 && Math.Abs(below) < 1 && ownHud.Size.Width > 0
            && Math.Abs(ownHud.Width - otherHud.Width) < 1 && Math.Abs(ownHud.Height - otherHud.Height) < 1 && !stage.PlayerHud.IsHitTestVisible,
            $"{id}: the HUD bars are not flush on their corners: {ownHud}, {below:0.#} dp above the bottom / {otherHud}.");
        if (view.Hand is { Expanded: false } fan && fan.Children.Count > 0)
        {
            // The raised hand: most of each card shows, and the board keeps its size because the hand reaches over the stage's bottom edge.
            var middle = fan.Children[fan.Children.Count / 2];
            double cardTop = middle.Bounds.Y + fan.TranslatePoint(default, view)!.Value.Y;
            Require(view.Bounds.Height - cardTop > middle.Bounds.Height * .85 && cardTop >= stage.TranslatePoint(new Point(0, stage.Bounds.Height), view)!.Value.Y - 1,
                $"{id}: the hand's top is at {cardTop:0.#}.");
        }
        // The menu button is drawn smaller than a fingertip; the area round it that opens the menu is 48 dp tall and, left of the Bench, 44 dp wide on a 360 dp phone.
        var menuBounds = stage.LayoutSnapshot.Single(p => p.Id == "menu").Bounds;
        Require(menuBounds.Width >= 43.5 && menuBounds.Height >= 48 - .5, $"{id}: the menu button is {menuBounds.Width:0.#} x {menuBounds.Height:0.#} dp, under the touch minimum.");
        var cards = stage.LayoutSnapshot.Where(p => p.Id.Contains(":bench:", StringComparison.Ordinal) || p.Id.EndsWith(":active", StringComparison.Ordinal)).ToArray();
        var huds = stage.LayoutSnapshot.Where(p => p.Id.EndsWith(":energy", StringComparison.Ordinal) || p.Id.EndsWith(":deck", StringComparison.Ordinal)
            || p.Id.EndsWith(":discard", StringComparison.Ordinal) || p.Id.EndsWith(":hud", StringComparison.Ordinal) || p.Id.EndsWith(":effects", StringComparison.Ordinal)
            || p.Id is "end-turn" or "menu" or "opponent-hand-count" or "stadium" or "stadium-empty" or "opponent-stadium-empty").ToArray();
        // Board F: up to five Bench slots share one row, each wide enough for a readable Board-tier card at 360 dp.
        var playerBench = stage.LayoutSnapshot.Where(p => p.Id.StartsWith(model.Player.PlayerId + ":bench:", StringComparison.Ordinal)).ToArray();
        if (bench <= 5)
            Require(playerBench.All(p => Math.Abs(p.Bounds.Y - playerBench[0].Bounds.Y) < .5) && playerBench.All(p => p.Bounds.Width >= 54),
                $"{id}: {bench} Bench slots do not share one row of cards at least 54 dp wide: " + string.Join(", ", playerBench.Select(p => p.Bounds)));
        // Each half without a Stadium in play shows the dashed Stadium zone, where the ruleset has Stadiums.
        if (model.Table?.HasStadium != false)
        {
            int zones = stage.LayoutSnapshot.Count(p => p.Id is "stadium" or "stadium-empty" or "opponent-stadium-empty");
            Require(zones == 2, $"{id}: expected a Stadium zone on each half, drew {zones}.");
        }
        for (int i = 0; i < huds.Length; i++)
            for (int j = i + 1; j < huds.Length; j++)
                Require(!Overlap(huds[i].Bounds, huds[j].Bounds), $"{id}: HUD collision {huds[i].Id} / {huds[j].Id}.");
        for (int i = 0; i < cards.Length; i++)
        {
            for (int j = i + 1; j < cards.Length; j++)
                Require(!cards[i].Bounds.Intersects(cards[j].Bounds), $"{id}: card collision {cards[i].Id} / {cards[j].Id}.");
            foreach (var hud in huds) Require(!Overlap(cards[i].Bounds, hud.Bounds), $"{id}: card/HUD collision {cards[i].Id} / {hud.Id}.");
        }
        if (TopLevel.GetTopLevel(view) is Window window)
            using (var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame."))
            {
                Directory.CreateDirectory("artifacts");
                frame.Save("artifacts/" + id + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "data", "rulesets", "pocket-v4.json"))) return directory.FullName;
        throw new InvalidOperationException("Run from a repository checkout: the contract check reads data/client-fixtures/table-contract.");
    }

    private static void Ready(BattlefieldView view) => PumpUntil(() => view.Presentation is { IsReadOnly: false } && view.Stage?.IsArrangeValid == true, 20000);
    private static void Complete(Task task) { PumpUntil(() => task.IsCompleted, 20000); task.GetAwaiter().GetResult(); }
    private static void PumpUntil(Func<bool> condition, int timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!condition()) { if (clock.ElapsedMilliseconds > timeout) throw new TimeoutException("Table contract check timed out."); Pump(); }
        Pump(); Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(20); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
