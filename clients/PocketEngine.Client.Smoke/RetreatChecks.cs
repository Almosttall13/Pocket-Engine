using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Retreat on the board (Milestone 8 B1), live, with the mouse in English and by touch in Spanish at 1.5x text: the Active's Retreat row closes the card, the
/// Benched Pokémon it can retreat to glow, a tap on one retreats, and Energy buttons ask which to discard only when the engine offers more than one way to pay.
/// Back, a tap elsewhere and the background cancel; a resize keeps the question. Nothing is submitted before the last tap.
/// </summary>
public static class RetreatChecks
{
    private const string SeveralPayments = "12-retreat-payments", OnePayment = "02-attack";

    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        Check(scenes, spanish: false, scale: 1, touch: false, "retreat-en-360x640");
        Check(scenes, spanish: true, scale: 1.5, touch: true, "retreat-es-150-360x640");
        Console.WriteLine("Retreat: the board asks where to and, when there is a choice, which Energy pays; one tap retreats with one payment; Back, a tap elsewhere and the background cancel; a resize keeps it (mouse EN, touch ES 1.5x).");
    }

    private static void Check(PreparedScenes scenes, bool spanish, double scale, bool touch, string capture)
    {
        var session = new ClientSession(scenes.Catalog!);
        var host = new ClientHost { MotionPace = 0 };
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session, host: host);
        var window = new Window { Width = 360, Height = 640, Content = view }; window.Show(); Pump();

        // Several ways to pay: two questions.
        Start(SeveralPayments);
        var offers = Offers();
        string[] places = [.. offers.Select(o => o.TargetCardId!).Distinct()];
        Require(places.Length >= 2 && places.All(p => offers.Count(o => o.TargetCardId == p) >= 2), "The scenario does not offer two places and two payments.");
        long revision = view.Presentation!.Revision;
        Ask();
        Require(places.All(p => Tile(p).RingVisible), "A Pokémon the Active can retreat to does not glow.");
        Require(view.Stage!.Tiles.Where(t => session.Targets(t.Card.InstanceId, null).IsEmpty).All(t => !places.Contains(t.Card.InstanceId)), "A Pokémon without an offer is a target.");
        Require(Banner() == SceneText.T(spanish, "retreat-choose-bench") && Payments().Length == 0, "The board does not ask where to: " + Banner());
        Clear(); Save(capture + "-where");

        // Every way out leaves the board as it was.
        foreach (var (way, cancel) in new (string, Action)[]
        {
            ("Escape", () => window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null)),
            ("Android Back", AndroidBack),
            ("a tap on the board", () => TapAt(view.Stage!.TranslatePoint(new Point(view.Stage.Bounds.Width / 2, 3), window)!.Value)),
            ("a tap on the Active", () => Tap(Tile(Active()))),
            ("the background", () => { host.SetSurfaceActive(false); Wait(30); host.SetSurfaceActive(true); Until(Admitted); }),
        })
            foreach (bool chosen in new[] { false, true })
            {
                if (!session.Retreating) Ask();
                if (chosen) { Tap(Tile(places[0])); Until(() => session.RetreatDestination == places[0] && Payments().Length > 0); }
                cancel(); Until(() => !session.IsTargeting && Admitted());
                Require(Banner() == null && Payments().Length == 0 && view.Inspection == null && view.Presentation!.Revision == revision && Active() == offers[0].SourceCardId,
                    "The retreat was not cancelled cleanly by " + way + (chosen ? " at the payment." : "."));
            }

        // The payment: the chosen Pokémon is marked, another can still be chosen, and each button is one of the engine's offers.
        Ask(); Tap(Tile(places[0])); Until(() => session.RetreatDestination == places[0] && Payments().Length > 0);
        Require(Banner() == SceneText.T(spanish, "retreat-choose-energy") && Payments().Length == offers.Count(o => o.TargetCardId == places[0]), "The board does not ask which Energy to discard.");
        Clear(); Save(capture + "-payment");
        Tap(Tile(places[1])); Until(() => session.RetreatDestination == places[1]);
        window.Width = 800; window.Height = 1280; Pump(); Pump(); Until(Admitted);
        Require(session.RetreatDestination == places[1] && Payments().Length > 0, "A resize lost the retreat."); Clear();
        window.Width = 360; window.Height = 640; Pump(); Pump(); Until(Admitted); Clear();
        Require(view.Presentation!.Revision == revision, "Something was submitted before the last tap.");
        var paid = offers.Where(o => o.TargetCardId == places[1]).ToArray()[^1];
        var energy = Pokemon(Active()).AttachedEnergy; string left = Active();
        Tap(Payments()[^1]); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(Active() == places[1] && !session.IsTargeting && Payments().Length == 0 && Banner() == null, "The Active did not retreat to the chosen Pokémon.");
        var kept = energy.ToList(); foreach (var type in paid.EnergyToDiscard) kept.Remove(type);
        Require(Pokemon(left).AttachedEnergy.Order().SequenceEqual(kept.Order()), "The retreat was not paid with the chosen Energy.");
        Save(capture + "-done");

        // One way to pay: the tap on the Bench is the last one, also when only one Pokémon is there.
        Start(OnePayment);
        offers = Offers();
        Require(offers.Length > 0 && offers.GroupBy(o => o.TargetCardId).All(g => g.Count() == 1), "The scenario does not offer a retreat with one payment.");
        revision = view.Presentation!.Revision;
        Ask(); Require(view.Presentation!.Revision == revision, "The Retreat row alone retreated.");
        Tap(Tile(offers[0].TargetCardId!)); Until(() => view.Presentation!.Revision > revision && Admitted());
        Require(Active() == offers[0].TargetCardId, "One tap on the Bench did not retreat.");
        window.Close(); Pump(); Complete(session.CloseAsync());

        ActionPresentation[] Offers() => [.. view.Presentation!.Decision!.Actions.Where(a => a.Role == ActionRole.Retreat)];
        string Active() => view.Presentation!.Player.Active.Pokemon!.InstanceId;
        CardPresentation Pokemon(string id) => view.Presentation!.Player.Bench.Select(s => s.Pokemon).Append(view.Presentation.Player.Active.Pokemon).Single(p => p?.InstanceId == id)!;
        CardTile Tile(string id) => view.Stage!.TileOf(id) ?? throw new InvalidOperationException(id + " is not on the board.");
        string? Banner() => Named<Border>("choice_banner")?.GetVisualDescendants().OfType<TextBlock>().Single().Text;
        Button[] Payments() => [.. view.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "retreat_payment" && b.IsEffectivelyVisible)];
        // Opens the Active and presses its Retreat row: the card closes and the board asks.
        void Ask()
        {
            Tap(Tile(Active())); Until(() => view.Inspection != null); Pump();
            Tap(view.Inspection!.ActionRows.Single(b => ((CardActionRow)b.Tag!).Kind == "retreat"));
            Until(() => session.Retreating && Admitted() && Banner() != null); Pump();
            Require(view.Inspection == null && view.GetVisualDescendants().OfType<Button>().All(b => b.Name != "cancel_offer"), "Retreat still opens a menu over the board.");
        }
        // The question and its buttons cover no Pokémon the Active can retreat to.
        void Clear()
        {
            Pump();
            var question = Payments().Cast<Control>().Append(Named<Border>("choice_banner")!).Select(Box).ToArray();
            foreach (string id in places) Require(!question.Any(q => q.Intersects(Box(Tile(id)))), "The question covers a Pokémon the Active can retreat to at " + window.ClientSize + ".");
        }
        void Start(string scenario) { Complete(session.StartAsync(scenario)); Until(Admitted); }
        void AndroidBack()
        {
            var back = new global::Avalonia.Interactivity.RoutedEventArgs(TopLevel.BackRequestedEvent);
            window.RaiseEvent(back); Require(back.Handled, "Android Back was kept from the table while the board asks where to retreat.");
        }
        bool Admitted() => view.Presentation != null && session.CanAdmit(DisplayStamp.Of(view.Presentation)) && !session.Busy;
        Rect Box(Control control) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);
        T? Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
        void Tap(Control control) => TapAt(Box(control).Center);
        void TapAt(Point point)
        {
            if (touch) { var finger = window.TouchBegin(point); window.TouchEnd(finger, point); finger.Dispose(); }
            else { window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); }
            Pump();
        }
        void Save(string name)
        {
            Pump();
            using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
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
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Retreat check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
