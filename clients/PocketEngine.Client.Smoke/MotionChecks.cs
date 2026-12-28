using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Cards that move (Milestone 7 A2), against the real engine: every single move plays to its end; a tap, another window size, the background and a concede in
/// the middle of one leave exactly the board the engine published, at every size of the layout grid; no input is taken while cards move; and the opponent waits
/// for the cards to come to rest. Everywhere else in these checks motion is off. Run alone with <c>--motion-only</c>; <c>--frames</c> also saves what the moves look like.
/// </summary>
public static partial class MotionChecks
{
    private enum Cut { Tap, Resize, Background, Concede }

    public static void Run(PreparedScenes scenes, string[] args)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        bool frames = args.Contains("--frames", StringComparer.Ordinal);
        Require(FeedbackTimings.Default.WaitingDelay >= 2 * PocketEngine.Client.Avalonia.App.OpponentPacing, "The rest between two moves of the opponent can show that the table waits for them.");
        StartsWithoutMotion(scenes);
        // One part of it alone, to look into or to run beside the others.
        if (args.Contains("--opening", StringComparer.Ordinal)) { Opening(scenes, frames); return; }
        if (args.Contains("--dropped", StringComparer.Ordinal)) { Dropped(scenes, frames); return; }
        if (args.FirstOrDefault(a => a.StartsWith("--late", StringComparison.Ordinal)) is { } late) { Late(scenes, late.Contains('=') ? late[(late.IndexOf('=') + 1)..] : null); Console.WriteLine("Late frames and pictures, and moves that share a publication, passed."); return; }
        if (args.Contains("--cut", StringComparer.Ordinal)) { int only = Array.FindIndex(args, a => a.StartsWith("--half=", StringComparison.Ordinal)); Console.WriteLine(Interrupted(scenes, only < 0 ? null : args[only][^1] - '0') + " moves cut short"); return; }
        if (args.Contains("--scenes", StringComparer.Ordinal)) { Prepared(scenes, frames, args.FirstOrDefault(a => a.StartsWith("--scene=", StringComparison.Ordinal))?[8..]); Console.WriteLine("The prepared attacks play in the engine's order, for both players."); return; }
        if (args.Contains("--energy", StringComparer.Ordinal)) { Console.WriteLine(Energy(scenes, frames) + " energy effects play"); return; }
        if (args.Contains("--flashes", StringComparer.Ordinal)) { int only = Array.FindIndex(args, a => a.StartsWith("--half=", StringComparison.Ordinal)); Console.WriteLine(Flashing(scenes, only < 0 ? null : args[only][^1] - '0') + " moves flash no more than three times a second"); return; }
        if (args.Contains("--reduced", StringComparer.Ordinal)) { Console.WriteLine("Reduced: " + string.Join(", ", Match(scenes, frames, reduced: true).Order())); return; }
        if (args.Contains("--returned", StringComparer.Ordinal)) { Returned(scenes, frames); return; }
        if (args.Contains("--glides", StringComparer.Ordinal)) { int part = Array.FindIndex(args, a => a.StartsWith("--half=", StringComparison.Ordinal)); Console.WriteLine(Glides(scenes, frames, part < 0 ? null : args[part][^1] - '0') + " placements glide and end as they should"); return; }
        if (args.Contains("--menu-film", StringComparer.Ordinal)) { MenuFilm(scenes, args); return; }
        if (args.Contains("--menus", StringComparer.Ordinal)) { Console.WriteLine(Menus(scenes, args.FirstOrDefault(a => a.StartsWith("--part=", StringComparison.Ordinal))?[7..]) + " ways through the menus, decks and results"); return; }
        if (args.Contains("--settings", StringComparer.Ordinal)) { MotionSettings(scenes, frames); return; }
        var played = Match(scenes, frames);
        if (args.Contains("--match", StringComparer.Ordinal)) { Console.WriteLine(string.Join(", ", played.Order())); return; }
        Require(Match(scenes, frames, reduced: true).IsSupersetOf([MotionKind.Draw, MotionKind.Play, MotionKind.Energy, MotionKind.Trainer, MotionKind.Discard]), "Reduced motion does not show every kind of move.");
        Opening(scenes, frames);
        MotionSettings(scenes, frames);
        Returned(scenes, frames);
        Dropped(scenes, frames);
        Prepared(scenes, frames);
        int effects = Energy(scenes, frames);
        // It takes minutes, so the build runs it beside this.
        int flashes = args.Contains("--without-flashes", StringComparer.Ordinal) ? 0 : Flashing(scenes);
        Late(scenes);
        int glides = Glides(scenes, frames);
        int cuts = Interrupted(scenes);
        int menus = Menus(scenes);
        Console.WriteLine($"Motion: {string.Join(", ", played.Order())} play to the published board; a tap, a resize, the background and a concede in the middle of a move leave it too, "
            + $"at {LayoutRules.Sizes.Length} sizes ({cuts} moves cut short); a dropped card and Energy go on from the finger, a frame or picture that is too late shows the board at once, and no input is taken on the way. "
            + $"The energy effects play for both players ({effects} plays). " + (flashes > 0 ? $"No move flashes more than three times a second ({flashes} plays). " : "")
            + $"Cards placed in setup and the hand glide at every size in both languages ({glides} placements), take input meanwhile and leave the right board. "
            + $"Menus, screens, cards that are read, the deck's row and the result take input from their first frame and leave nothing behind, however they are closed ({menus} times).");
    }

    /// <summary>A match played through, taking whatever the engine offers first of the moves not seen yet.</summary>
    private static HashSet<MotionKind> Match(PreparedScenes scenes, bool frames, bool reduced = false)
    {
        var seen = new HashSet<MotionKind>(); var photographed = new HashSet<string>();
        // Decks whose cards bring every kind of single move, and the opponent's side of them.
        foreach (var (you, them, seed) in new[] { ("pikachu-ex", "honey-gather", 500L), ("honey-gather", "pikachu-ex", 900L) })
        {
            using var table = new Table(scenes, seed, pace: frames ? 1 : .4);
            if (reduced) table.View.SetMotion(ClientSettings.ReducedMotion);
            table.Start(() => table.Session.StartNewMatchAsync(you, them, "pocket-v4"));
            table.PlaceOpening();
            for (int moves = 0; moves < 200 && table.View.Presentation?.Result == null; moves++)
            {
                table.Settle();
                var model = table.View.Presentation!;
                if (model.Result != null || model.Decision is not { } decision) break;
                if (decision.Choice != null)
                {
                    if (!table.Answer()) break;
                }
                else
                {
                    var next = new[] { ActionRole.Evolve, ActionRole.AttachEnergy, ActionRole.AttachTool, ActionRole.PlayTrainer, ActionRole.Bench, ActionRole.Retreat, ActionRole.Attack, ActionRole.EndTurn }
                        .SelectMany(role => decision.Actions.Where(a => a.Role == role && (role != ActionRole.Retreat || moves % 3 == 0))).FirstOrDefault() ?? decision.Actions[^1];
                    table.Submit(next.Id);
                }
                table.Until(() => table.Moving || table.AtRest);
                if (!table.Moving) continue;
                var kinds = table.View.Motion.Kinds.ToHashSet(); seen.UnionWith(kinds);
                table.NoInput();
                string name = string.Join("-", table.View.Motion.Kinds.Select(k => (table.View.Motion.Own(k) ? "" : "their-") + k)).ToLowerInvariant();
                if (frames && photographed.Add(name)) table.Film((reduced ? "reduced-" : "motion-") + name);
                table.Until(() => !table.Moving || table.View.Motion.Kinds.ToHashSet().SetEquals(kinds) == false, 6000);
            }
            table.Settle(); table.RequireBoard("a match played through");
            Require(table.View.Presentation!.Result != null, "The match was not played to its end; it asks for " + table.View.Presentation.Decision?.Choice?.Kind + ".");
            Require(table.View.Motion.Count.Ended > 5, "Few motions played to their end: " + table.View.Motion.Count);
            Require(table.Session.WatchdogActivations == 0, "The display watchdog fired while cards moved.");
        }
        foreach (var kind in new[] { MotionKind.Draw, MotionKind.Play, MotionKind.Evolve, MotionKind.Energy, MotionKind.Trainer, MotionKind.Discard, MotionKind.Switch, MotionKind.Attack, MotionKind.Hit })
            Require(seen.Contains(kind), "No " + kind + " was seen to move: " + string.Join(", ", seen));
        return seen;
    }

    /// <summary>The start screen is drawn without anything from motion.json, which is read soon after, before anything moves.</summary>
    private static void StartsWithoutMotion(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 1, pace: 1);
        table.Until(() => table.View.Stage is { Bounds.Width: > 0 } && CardMotion.Read, what: "the start screen, and motion.json after it");
        // The app draws it once its content is there, in a window that is already up. Here that is so only for another drawing of it.
        int asked = CardMotion.Asked;
        table.View.SetLanguage(true); table.View.UpdateLayout(); Table.Wait(1);
        Require(CardMotion.Asked == asked, "The start screen waits for motion.json, though nothing on it moves.");
    }

    /// <summary>A card and the Energy let go over the board move on from the finger: what is held does not go back to where it came from first.</summary>
    private static void Dropped(PreparedScenes scenes, bool frames)
    {
        using var table = new Table(scenes, 1, pace: 1);
        table.Start(() => table.Session.StartAsync("01-card-energy"));
        var view = table.View; var model = view.Presentation!;
        var target = view.Stage!.TargetSnapshot.First(t => t.CardId == model.Player.Active.Pokemon!.InstanceId).Bounds;
        var over = view.Stage.TranslatePoint(target.Center + new Point(9, 13), table.Window)!.Value;
        table.Drag(view.Stage.EnergyButton!, over);
        table.Until(() => table.Moving);
        Require(view.Motion.Origin is { } energy && Near(energy, over), "Energy does not go on from the finger: " + view.Motion.Origin + " instead of " + over);
        if (frames) table.Film("motion-dropped-energy");
        table.Settle(); table.RequireBoard("dropped Energy");
        model = view.Presentation!;
        var play = model.Decision!.Actions.First(a => a.Role is ActionRole.Bench or ActionRole.Evolve && a.HandCardId != null);
        var tile = view.Hand!.Children.OfType<CardTile>().First(t => t.Card.InstanceId == play.HandCardId);
        var place = play.TargetCardId is { } on ? view.Stage!.TargetSnapshot.First(t => t.CardId == on).Bounds : view.Stage!.TargetSnapshot.FirstOrDefault(t => t.EmptyBench)?.Bounds ?? target;
        over = view.Stage.TranslatePoint(place.Center + new Point(-7, 11), table.Window)!.Value;
        table.Drag(tile, over);
        table.Until(() => table.Moving);
        Require(view.Motion.Origin is { } card && Near(card, over), "A dropped card does not go on from the finger: " + view.Motion.Origin + " instead of " + over);
        if (frames) table.Film("motion-dropped-card");
        table.Settle(); table.RequireBoard("a dropped card");
        static bool Near(Point a, Point b) => Math.Abs(a.X - b.X) < 2 && Math.Abs(a.Y - b.Y) < 2;
    }

    /// <summary>At every size of the layout grid, each way to cut a move short, a different move and moment each time.</summary>
    private static int Interrupted(PreparedScenes scenes, int? half = null)
    {
        int cuts = 0;
        using var table = new Table(scenes, 40, pace: 1.5);
        foreach (var size in LayoutRules.Sizes.Where((_, i) => half == null || i % 2 == half))
            foreach (var cut in Enum.GetValues<Cut>())
            {
                table.Window.Width = size.Width; table.Window.Height = size.Height;
                table.Start(() => table.Session.StartAsync("01-card-energy"));
                table.Settle();
                var view = table.View; var actions = view.Presentation!.Decision!.Actions;
                var moves = actions.Where(a => a.Role is ActionRole.AttachEnergy or ActionRole.Bench or ActionRole.Evolve or ActionRole.EndTurn).DistinctBy(a => (a.Role, a.HandCardId)).ToArray();
                table.Host.MotionPace = 1.5;
                table.Submit(moves[cuts % moves.Length].Id);
                string what = $"{cut} at {size.Width} x {size.Height} during {moves[cuts % moves.Length].Role}";
                table.Until(() => table.Moving, what: what);
                // Before it starts, just after, and well on its way.
                Table.Wait(new[] { 0, 60, 180, 400 }[cuts / 4 % 4]);
                Require(view.Moving, "The move was over before it was cut short: " + what);
                table.NoInput();
                var stamp = table.Session.CurrentStamp!.Value;
                // Once the board is seen, the opponent may already be on the way to the next one.
                table.Host.MotionPace = 0; // that is for the check of that one move: the turn after it is not waited for
                bool Ended() => !view.Moving || table.Session.CurrentStamp != stamp;
                switch (cut)
                {
                    case Cut.Tap:
                        // On End Turn: the tap ends the motion and does not press it.
                        table.Tap(view.Stage!.EndTurnButton);
                        // The cards are put where they end first, and the board is drawn after the frame that shows them there.
                        table.Until(Ended, 2000, "the end of the motion after a tap: " + what);
                        Require(view.RecentIntents.All(i => i.Kind != IntentKind.EndTurn), "The tap did more than end the motion: " + what);
                        break;
                    case Cut.Resize:
                        table.Window.Width = size.Width + 30; table.Window.Height = size.Height - 40; Table.Wait(1);
                        Require(Ended(), "Another size did not end the motion: " + what);
                        break;
                    case Cut.Background:
                        table.Host.SetSurfaceActive(false); Table.Wait(1);
                        Require(Ended(), "The background did not end the motion: " + what);
                        table.Host.SetSurfaceActive(true);
                        break;
                    case Cut.Concede:
                        var conceding = table.Session.ConcedeAsync(); table.Until(() => conceding.IsCompleted, what: what);
                        table.Until(() => view.Presentation?.Result != null, what: what);
                        Require(!view.Moving, "Cards still move under the result: " + what);
                        break;
                }
                if (cut == Cut.Tap && table.Session.CurrentStamp == stamp) Require(DisplayStamp.Of(view.Presentation!) == stamp, "The tap did not show the published board: " + what);
                if (cut != Cut.Concede) table.Settle(what);
                table.RequireBoard(what);
                cuts++;
            }
        return cuts;
    }

    private sealed class Table : IDisposable
    {
        public ClientHost Host { get; }
        public ClientSession Session { get; }
        public BattlefieldView View { get; }
        public Window Window { get; }

        public Control Find(string text) => View.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content is TextBlock label && label.Text == text);
        public Table(PreparedScenes scenes, long seed, double pace, ArtworkCache? artwork = null, bool banners = false, bool moments = false)
        {
            // Moments fade by themselves, at a time of their own: here they are gone at once, so that two pictures of one board are the same.
            var blink = TimeSpan.FromMilliseconds(1);
            Host = new ClientHost(ClientHost.Process.Artwork, ClientHost.Process.Clock) { MotionPace = pace, Feedback = banners ? FeedbackTimings.Default : FeedbackTimings.Default with { Moment = moments ? FeedbackTimings.Default.Moment : blink, Coin = blink, Reveal = blink, FirstTurn = blink } };
            Session = new ClientSession(scenes.Catalog!, nextSeed: () => ++seed) { AiPacing = TimeSpan.FromMilliseconds(30) };
            View = new BattlefieldView(scenes, artwork: artwork, liveFactory: _ => Session, host: Host);
            Window = new Window { Width = 360, Height = 640, Content = View }; Window.Show(); Pump();
        }

        public bool Moving => View.Moving;
        /// <summary>The published board is on screen and takes input, or the match is over.</summary>
        public bool AtRest => !View.Moving && View.Presentation is { } model && Session.CurrentStamp == DisplayStamp.Of(model) && (model.Result != null || Session.CanAdmit(DisplayStamp.Of(model)) && model.Decision != null);

        /// <summary>The number of cards a player's deck says it has.</summary>
        public int Deck(string player) => int.Parse(View.Stage!.ControlIn(player + ":deck")!.GetVisualDescendants().OfType<TextBlock>().Last().Text!, System.Globalization.CultureInfo.InvariantCulture);

        public void Start(Func<Task> start)
        {
            var before = View.Presentation?.SessionId;
            var starting = start(); Until(() => starting.IsCompleted); starting.GetAwaiter().GetResult();
            Until(() => AtRest && View.Presentation!.SessionId != before);
        }
        public void Settle(string what = "a move") => Until(() => AtRest, 20000, what);
        public void Submit(ActionId id) => _ = Session.SubmitAsync(DisplayStamp.Of(View.Presentation!), id);
        public void PlaceOpening(bool wait = true, Action? ready = null)
        {
            var opening = View.Presentation!.Decision!.Opening!;
            var stamp = DisplayStamp.Of(View.Presentation!);
            Complete(Session.EditOpeningAsync(stamp, new PlaceOpeningIntent(opening.Candidates[0].InstanceId, [])));
            Until(() => Session.CanAdmit(DisplayStamp.Of(View.Presentation!)) && Session.Controller.Interaction.CanSubmit);
            ready?.Invoke();
            _ = Session.SubmitOpeningAsync(DisplayStamp.Of(View.Presentation!));
            if (wait) Until(() => View.Presentation!.Turn.Status != MatchStatusView.Setup);
        }
        /// <summary>Answers a choice with the first candidates it takes; false when that is not enough of an answer.</summary>
        public bool Answer()
        {
            var choice = View.Presentation!.Decision!.Choice!;
            foreach (string id in ChoiceDraft.Of(choice, Session).Entries.Select(e => e.Id).ToArray())
            {
                if (Session.CanSubmit) break;
                var draft = ChoiceDraft.Of(choice, Session); draft.Toggle(id);
                Complete(Session.EditChoiceAsync(DisplayStamp.Of(View.Presentation!), draft.Answer()));
                Until(() => Session.CanAdmit(DisplayStamp.Of(View.Presentation!)));
            }
            if (!Session.CanSubmit) return false;
            _ = Session.SubmitChoiceAsync(DisplayStamp.Of(View.Presentation!));
            return true;
        }

        /// <summary>Nothing on the table can be used while the published board is not on it.</summary>
        public void NoInput()
        {
            if (!View.Moving) return;
            Require(Session.CurrentStamp is { } stamp && !Session.CanAdmit(stamp), "Input is taken for a board the player has not seen.");
            Require(View.Presentation is { } shown && !Session.CanAdmit(DisplayStamp.Of(shown)), "Input is taken for a board that is over.");
            Require(!View.WaitingShown, "The table says it waits for the opponent while cards move.");
            Require(!View.Stage!.EndTurnButton.IsEnabled && View.Stage.EnergyButton?.IsEnabled != true, "End Turn or the Energy can be pressed while cards move.");
        }

        /// <summary>
        /// The table shows the board the engine published, and what a table drawn from scratch shows for it: nothing is left hidden, moved or lying over it.
        /// </summary>
        public void RequireBoard(string what, bool live = true)
        {
            var model = View.Presentation!;
            Require(!View.Moving && (!live || DisplayStamp.Of(model) == Session.CurrentStamp), "The table does not show the published board: " + what);
            Until(() => !View.Motion.Layer.Children.Any() && !View.ResultCounting && View.Sheets.All(l => !l.Rides.Any), what: what); // the result has counted up
            Require(View.Hand!.Children.OfType<CardTile>().Select(t => t.Card.InstanceId).SequenceEqual(model.Hand.Cards.Select(c => c.InstanceId)), "The hand is not the published one: " + what);
            foreach (var card in new[] { model.Player, model.Opponent }.SelectMany(b => b.Bench.Select(s => s.Pokemon).Prepend(b.Active.Pokemon)).OfType<CardPresentation>())
                Require(View.Stage!.TileOf(card.InstanceId) != null, card.Name + " is not on the table: " + what);
            var hidden = View.GetVisualDescendants().OfType<CardTile>().FirstOrDefault(t => t.IsEffectivelyVisible && t.GetSelfAndVisualAncestors().Any(v => v.Opacity == 0));
            Require(hidden == null, hidden?.Card.Name + " is still hidden: " + what);
            // Under a sheet the table is shown as a picture of itself, in which the edges of a few letters differ. Then without it, to the pixel.
            var pictured = View.Sheets.Any(l => l.IsOpen) ? Picture() : null;
            foreach (var layer in View.Sheets) layer.Release();
            var after = Picture(); Save("motion-wrong");
            if (pictured != null)
            {
                int stale = pictured.Zip(after).Select((p, i) => (Pixel: i / 4, Off: Math.Abs(p.First - p.Second) > 40)).Where(p => p.Off).Select(p => p.Pixel).Distinct().Count();
                Require(stale <= after.Length / 4 / 1000, $"The picture of the table is not the table ({stale} pixels differ): {what}");
            }
            // Where the renderer draws only a part of the window again, a turned card or a letter can differ in single pixels along that part's edge. The same table drawn again whole has none of them.
            // Everything is told, because the view itself draws nothing and what only lies in it would be left as it is.
            foreach (var control in View.GetVisualDescendants().OfType<Control>()) control.InvalidateVisual();
            View.InvalidateVisual(); var whole = Picture();
            View.SetLanguage(View.Settings.Spanish); var fresh = Picture();
            int Wrong(byte[] picture) => picture.Zip(fresh).Select((p, i) => (Pixel: i / 4, Off: Math.Abs(p.First - p.Second) > 40)).Where(p => p.Off).Select(p => p.Pixel).Distinct().Count(); // a letter's edge may differ by less than can be seen
            if (Wrong(after) == 0 || Wrong(after) <= 2 && Wrong(whole) == 0) { File.Delete("artifacts/motion-wrong.png"); return; }
            Save("motion-wrong-fresh"); throw new InvalidOperationException($"The table is not what a new one shows ({Wrong(after)} pixels differ, {Wrong(whole)} when it is drawn again whole): {what}");
        }
        private byte[] Picture()
        {
            // Until the pictures of the cards are there and nothing changes any more.
            byte[] last = [];
            var clock = Stopwatch.StartNew(); int same = 0;
            while (same < 2 && clock.ElapsedMilliseconds < 5000)
            {
                Wait(20);
                using var frame = Window.CaptureRenderedFrame()!; using var pixels = frame.Lock();
                var now = new byte[pixels.RowBytes * pixels.Size.Height];
                System.Runtime.InteropServices.Marshal.Copy(pixels.Address, now, 0, now.Length);
                bool ready = View.GetVisualDescendants().OfType<CardFace>().All(f => !f.IsEffectivelyVisible || !f.IsPrinted || f.Bake != null);
                same = ready && now.AsSpan().SequenceEqual(last) ? same + 1 : 0; last = now;
            }
            return last;
        }

        public void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(point, MouseButton.Left); Window.MouseUp(point, MouseButton.Left);
        }
        public void Drag(Control from, Point to)
        {
            var start = from is CardTile tile && View.Hand!.Children.Contains(tile) ? tile.TranslatePoint(View.Hand.VisiblePoint(tile), Window)!.Value
                : from.TranslatePoint(new Point(from.Bounds.Width / 2, from.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(start, MouseButton.Left); Window.MouseMove(start - new Point(0, 16));
            Until(() => View.Dragging && Session.IsTargeting, what: $"picking up {from.Name ?? from.GetType().Name} at {start} ({string.Join(", ", View.RecentIntents.TakeLast(3))}; {View.Dragging}, {Session.IsTargeting})");
            for (int i = 1; i <= 8; i++) { Window.MouseMove(start + (to - start) * i / 8); Wait(5); }
            Window.MouseUp(to, MouseButton.Left);
        }
        /// <summary>Saves the move on screen as it goes, a frame about every 60 ms.</summary>
        public void Film(string name)
        {
            name = name.Length > 60 ? name[..60] : name;
            for (int i = 0; View.Moving && i < 160; i++)
            {
                Pump();
                using (var frame = Window.CaptureRenderedFrame()!) frame.Save($"artifacts/{name}-{i:00}.png", PngBitmapEncoderOptions.Default);
                Wait(25);
            }
            Save($"{name}-end");
        }
        public void Save(string name) { Pump(); using var frame = Window.CaptureRenderedFrame()!; frame.Save("artifacts/" + name + ".png", PngBitmapEncoderOptions.Default); }

        public void Until(Func<bool> predicate, int timeout = 15000, string what = "a move")
        {
            var timer = Stopwatch.StartNew();
            while (!predicate())
            {
                Wait(5);
                if (timer.ElapsedMilliseconds > timeout) { Save("motion-stuck"); throw new InvalidOperationException("The motion check waited too long: " + what); }
            }
        }
        private void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
        public static void Wait(int ms)
        {
            var frame = new DispatcherFrame();
            using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, ms, Timeout.Infinite);
            Dispatcher.UIThread.PushFrame(frame); Pump();
        }
        public void Dispose() { Window.Close(); Pump(); var close = Session.CloseAsync(); Until(() => close.IsCompleted); }
    }

    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
