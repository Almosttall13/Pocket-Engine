using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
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

    public static void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        CheckData();
        CheckBenchGeometry();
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
        Console.WriteLine("Table contract passed: a new ruleset (Bench 5, 4 points) from a local folder draws 5 Bench slots and \"0 / 4\" with no code change; packaged pocket-v4 still draws 3 and \"/ 3\".");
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
        foreach (var form in TableLayout.Default.Forms)
            foreach (string zone in TableLayout.RequiredZones) _ = form.Zone(zone, crowded: false);
    }

    /// <summary>Any Bench size from 1 to 8 fits its half without overlapping itself, the Active spot or the counters.</summary>
    private static void CheckBenchGeometry()
    {
        foreach (var form in TableLayout.Default.Forms)
            foreach (double aspect in new[] { form.MinAspect, form.MaxAspect })
                for (int capacity = 1; capacity <= 8; capacity++)
                {
                    bool crowded = form.IsCrowded(capacity);
                    Rect Place(ZoneRect zone) => new((zone.X - zone.W / 2) * aspect, zone.Y - zone.H * aspect / 2, zone.W * aspect, zone.H * aspect);
                    var slots = form.BenchSlots(capacity).Select(Place).ToArray();
                    Require(slots.Length == capacity, "Bench slot count mismatch.");
                    var fixedZones = new[] { "active", "deck", "discard", "energy", "points" }.Select(id => (id, Place(form.Zone(id, crowded)))).ToArray();
                    for (int i = 0; i < slots.Length; i++)
                    {
                        Require(slots[i].X >= 0 && slots[i].Right <= aspect + 1e-9 && slots[i].Bottom <= 1 + 1e-9, $"Bench slot {i} of {capacity} leaves the stage in form {form.Name}.");
                        for (int j = i + 1; j < slots.Length; j++)
                            Require(!slots[i].Intersects(slots[j]), $"Bench slots {i}/{j} of {capacity} overlap in form {form.Name}.");
                        foreach (var (id, rect) in fixedZones)
                            Require(!slots[i].Intersects(rect), $"Bench slot {i} of {capacity} overlaps {id} in form {form.Name} at aspect {aspect}.");
                    }
                }
    }

    private static void Render(PreparedScenes scenes, string id, int bench, int points)
    {
        var view = new BattlefieldView(scenes);
        var window = new Window { Width = 360, Height = 640, Content = view };
        window.Show(); Pump();
        CheckStage(view, bench, points, id);
        window.Close(); Pump();
    }

    private static void CheckStage(BattlefieldView view, int bench, int points, string id)
    {
        var model = view.Presentation ?? throw new InvalidOperationException("No scene.");
        var stage = view.Stage ?? throw new InvalidOperationException("No stage.");
        int playerSlots = stage.LayoutSnapshot.Count(p => p.Id.StartsWith(model.Player.PlayerId + ":bench:", StringComparison.Ordinal));
        Require(playerSlots == bench, $"{id}: expected {bench} Bench slots, drew {playerSlots}.");
        int opponentSlots = stage.LayoutSnapshot.Count(p => p.Id.StartsWith(model.Opponent.PlayerId + ":bench:", StringComparison.Ordinal));
        Require(model.Opponent.OpeningHidden || opponentSlots == bench, $"{id}: expected {bench} opponent Bench slots, drew {opponentSlots}.");
        string expected = model.Player.Points + " / " + points;
        Require(view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == expected), $"{id}: no \"{expected}\" points counter.");
        var cards = stage.LayoutSnapshot.Where(p => p.Id.Contains(":bench:", StringComparison.Ordinal) || p.Id.EndsWith(":active", StringComparison.Ordinal)).ToArray();
        var huds = stage.LayoutSnapshot.Where(p => p.Id.EndsWith(":energy", StringComparison.Ordinal) || p.Id.EndsWith(":deck", StringComparison.Ordinal)
            || p.Id.EndsWith(":discard", StringComparison.Ordinal) || p.Id.EndsWith(":points", StringComparison.Ordinal)).ToArray();
        for (int i = 0; i < cards.Length; i++)
        {
            for (int j = i + 1; j < cards.Length; j++)
                Require(!cards[i].Bounds.Intersects(cards[j].Bounds), $"{id}: card collision {cards[i].Id} / {cards[j].Id}.");
            foreach (var hud in huds) Require(!cards[i].Bounds.Intersects(hud.Bounds), $"{id}: card/HUD collision {cards[i].Id} / {hud.Id}.");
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
