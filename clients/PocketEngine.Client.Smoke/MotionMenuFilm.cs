using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Films of the menus, decks and results to look at (Milestone 9 E4), not a check: <c>--motion-only --menu-film</c>, with <c>--film=result</c> for one of them. Everything
/// plays <see cref="Slowed"/> times as long as in the app and a picture is taken for every fiftieth of a second of the app's time, so played back at that rate the films
/// are as smooth as the motion is meant to be, whatever machine they are made on. They say nothing about how smoothly a device draws it.
/// </summary>
public static partial class MotionChecks
{
    private const double Slowed = 12, FrameTime = 20;

    private static void MenuFilm(PreparedScenes scenes, string[] args)
    {
        string? only = args.FirstOrDefault(a => a.StartsWith("--film=", StringComparison.Ordinal))?[7..];
        foreach (var (name, film) in new (string, Action<PreparedScenes>)[] { ("cards", FilmCards), ("menus", FilmMenus), ("decks", FilmDecks), ("result", FilmResults) })
            if (only == null || only == name) film(scenes);
    }

    private sealed class Reel
    {
        private readonly Table _table; private readonly string _folder; private int _frame;
        public Reel(Table table, string name)
        {
            _table = table; _folder = "artifacts/film/" + name;
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
            Directory.CreateDirectory(_folder);
        }
        /// <summary>Films what an action starts, for a time as the app has it, and then holds the last picture.</summary>
        public void Take(Action act, double time = 260, double hold = 500)
        {
            _table.Host.MotionPace = Slowed; act();
            var clock = Stopwatch.StartNew();
            for (int i = 0; i * FrameTime <= time; i++)
            {
                while (clock.Elapsed.TotalMilliseconds < i * FrameTime * Slowed) Table.Wait(2);
                Shoot(FrameTime);
            }
            Hold(hold);
        }
        public void Hold(double time) { _table.Until(() => _table.View.Sheets.All(s => !s.Rides.Any), 8000, "a film"); Table.Wait(80); Shoot(time); }
        private void Shoot(double time)
        {
            Pump(); using var frame = _table.Window.CaptureRenderedFrame()!;
            frame.Save($"{_folder}/{_frame++:0000}-{time:0}.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }

    private static T Shown<T>(Table table, string name) where T : Control
    {
        T? found = null;
        table.Until(() => (found = table.View.GetVisualDescendants().OfType<T>().LastOrDefault(c => c.Name == name && c.IsEffectivelyVisible && c.Bounds.Width > 0)) != null, 8000, name);
        return found!;
    }
    private static void Click(Table table, string name) { var button = Shown<Button>(table, name); button.BringIntoView(); Table.Wait(1); table.Tap(button); }

    private static Table Filmed(PreparedScenes scenes, string scenario)
    {
        var table = new Table(scenes, 1, pace: 0); table.Window.SetRenderScaling(1.5);
        table.Start(() => table.Session.StartAsync(scenario)); Table.Wait(500);
        return table;
    }

    private static void FilmCards(PreparedScenes scenes)
    {
        using var table = Filmed(scenes, "02-attack"); var view = table.View; var reel = new Reel(table, "cards"); reel.Hold(500);
        var board = view.Presentation!; string hand = board.Hand.Cards.First(c => c.Face?.PrintedHp != null).InstanceId;
        foreach (string id in new[] { hand, board.Player.Active.Pokemon!.InstanceId, board.Opponent.Active.Pokemon!.InstanceId })
        {
            reel.Take(() => view.Inspect(view.Presentation!.Hand.Cards.Concat([view.Presentation.Player.Active.Pokemon!, view.Presentation.Opponent.Active.Pokemon!]).First(c => c.InstanceId == id)), hold: 700);
            reel.Take(view.CloseOverlay);
        }
    }

    private static void FilmMenus(PreparedScenes scenes)
    {
        using var table = Filmed(scenes, "02-attack"); var view = table.View; var reel = new Reel(table, "menus"); reel.Hold(500);
        reel.Take(() => table.Tap(view.Stage!.MenuButton!)); reel.Take(() => Click(table, "menu_settings")); reel.Take(view.CloseOverlay, hold: 300);
        reel.Take(() => table.Tap(view.Stage!.MenuButton!)); reel.Take(() => Click(table, "menu_battle-log")); reel.Take(view.CloseOverlay, hold: 300);
        reel.Take(() => table.Tap(view.Stage!.MenuButton!)); reel.Take(() => Click(table, "menu_new-match")); reel.Take(view.CloseOverlay);
    }

    private static void FilmDecks(PreparedScenes scenes)
    {
        using var table = Filmed(scenes, "02-attack"); var view = table.View;
        var deck = table.Session.DeckContents("pikachu-ex")!;
        string id = table.Session.SaveDeck(deck with { Name = "Pikachu ex", Cards = [.. deck.Cards.Take(6)] })!.Id;
        table.Tap(view.Stage!.MenuButton!); var reel = new Reel(table, "decks"); reel.Hold(400);
        reel.Take(() => Click(table, "menu_decks"));
        reel.Take(() => Click(table, "deck_row_" + id), hold: 0);
        table.Until(() => view.Decks!.Editing is { Finder.Shown.Count: > 0 } && Shown<CardGrid>(table, "card_grid").Unfinished == 0, 8000, "the editor"); Table.Wait(300); reel.Hold(600);
        var editor = view.Decks!.Editing!;
        void Minus(int at) { var tile = editor.Strip.Cards[at].Tile; Press(table, tile.TranslatePoint(new Point(20, tile.Bounds.Height - 20), table.Window)!.Value); }
        while (editor.Deck.Copies(editor.Strip.Cards[1].Card.Key) > 1) { reel.Take(() => Minus(1), hold: 300); Table.Wait(400); }
        reel.Take(() => Minus(1), hold: 400); Table.Wait(400);
        foreach (int at in new[] { 1, 4, 4 })
        {
            var tile = Shown<CardGrid>(table, "card_grid").Children.OfType<CardThumb>().OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X).ElementAt(at); int had = editor.Deck.Count;
            reel.Take(() => Press(table, tile.TranslatePoint(new Point(tile.Bounds.Width / 2, 30), table.Window)!.Value), hold: 500); Table.Wait(400);
            Require(editor.Deck.Count == had + 1, "Nothing was added.");
        }
        var card = Shown<CardGrid>(table, "card_grid").Children.OfType<CardThumb>().OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X).ElementAt(2);
        reel.Take(() => { var at = card.TranslatePoint(new Point(card.Bounds.Width / 2, 30), table.Window)!.Value; table.Window.MouseDown(at, MouseButton.Left); table.Until(() => view.Decks!.Reading != null, 3000, "a hold"); table.Window.MouseUp(at, MouseButton.Left); }, hold: 700);
        reel.Take(() => view.Decks!.Back());
    }

    private static void FilmResults(PreparedScenes scenes)
    {
        foreach (bool win in new[] { true, false })
        {
            using var table = Finished(scenes, win); table.Window.SetRenderScaling(1.5);
            var reel = new Reel(table, win ? "win" : "loss"); table.Host.MotionPace = 0;
            Table.Wait(500); reel.Hold(400);
            reel.Take(() => table.View.ShowResult(asNew: true), win ? 1300 : 1400, 1200);
            reel.Take(() => Click(table, "result_look"), hold: 600);
        }
    }
}
