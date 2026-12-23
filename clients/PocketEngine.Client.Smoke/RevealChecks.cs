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
/// Milestone 6 G2, nothing hidden (live, real engine). Hand Scope is played by hand in a prepared match: the opponent's hand comes up as cards, stays while the match
/// goes on behind it, and goes when the player closes it, once and for all. Its cards can be read like any others. Either discard pile opens with a tap and holds
/// every card of that pile, the last one first. Captured in English at 1x and Spanish at 1.5x.
/// </summary>
public static class RevealChecks
{
    private const string Scenario = "10-revealed-cards", HandScope = "P-A:P-A-003";

    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Play(scenes, false, 1, "en");
        Play(scenes, true, 1.5, "es-150");
        File.WriteAllText("artifacts/reveals-evidence.json", JsonSerializer.Serialize(new
        {
            RevealShownAsCards = true, RevealStaysUntilClosed = true, RevealShownOnce = true, ShownCardOpens = true, BothDiscardPilesOpen = true, NewestFirst = true, OpponentHandHiddenBefore = true,
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Reveals: the opponent's hand shows as cards until it is closed, whatever happens behind it, and both discard piles open with a tap (EN 1x, ES 1.5x).");
    }

    private static void Play(PreparedScenes scenes, bool spanish, double scale, string capture)
    {
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); host.SetRenderScaling(2); Pump();
        Until(() => view.Stage != null);
        session.Controller.AiPacing = TimeSpan.Zero;
        Complete(session.StartAsync(Scenario)); Ready();
        Require(!view.CardSheetShown, "A match opens with a card sheet nobody asked for.");

        // Either discard pile: a tap opens it, newest card first, and Close, Escape or a tap beside it closes it.
        foreach (var (name, mine) in new[] { ("player_discard", true), ("opponent_discard", false) })
        {
            var board = mine ? view.Presentation!.Player : view.Presentation!.Opponent;
            Require(board.Discard.Length > 0, "The prepared match has an empty discard pile.");
            Tap(Named<Button>(name));
            Require(view.CardSheetShown && view.RevealShown == null && view.SheetCards.Select(c => c.InstanceId).SequenceEqual(board.Discard.Reverse().Select(c => c.InstanceId)),
                "A tap on " + name + " does not open every card of that pile, the last one first.");
            Save($"{name.Replace('_', '-')}-{capture}");
            if (mine) Tap(Named<Button>("card_sheet_close")); else Escape();
            Require(!view.CardSheetShown, "The discard pile did not close.");
        }
        Tap(Named<Button>("player_discard"));
        host.MouseDown(new Point(180, 3), MouseButton.Left); host.MouseUp(new Point(180, 3), MouseButton.Left); Pump();
        Require(!view.CardSheetShown, "A tap beside the sheet did not close it.");

        // Before Hand Scope the opponent's hand is a number; after it, the cards are on the sheet.
        int held = view.Presentation!.Opponent.HandCount;
        var scope = view.Presentation.Hand.Cards.First(c => c.DefinitionKey == HandScope);
        long revision = view.Presentation.Revision;
        var tile = view.Hand!.Children.OfType<CardTile>().First(t => t.Card.InstanceId == scope.InstanceId);
        var from = tile.TranslatePoint(view.Hand.VisiblePoint(tile), host)!.Value;
        host.MouseDown(from, MouseButton.Left); host.MouseMove(new Point(from.X, from.Y - 16));
        Until(() => view.Dragging && session.IsTargeting && view.PlayZone is { IsVisible: true, Bounds.Width: > 0 });
        var zone = view.PlayZone!.TranslatePoint(new Point(view.PlayZone!.Bounds.Width / 2, view.PlayZone.Bounds.Height / 2), host)!.Value;
        host.MouseMove(zone); host.MouseUp(zone, MouseButton.Left);
        Until(() => view.Presentation!.Revision > revision && !session.Busy && view.CardSheetShown); Ready();
        var reveal = view.RevealShown ?? throw new InvalidOperationException("Hand Scope shows no cards.");
        Require(view.SheetCards.Length == held && view.SheetCards.All(c => c.Face != null && c.Name.Length > 0), "Hand Scope does not show every card in the opponent's hand.");
        Until(() => view.GetVisualDescendants().OfType<CardTile>().Count(t => t.Name!.StartsWith("shown_", StringComparison.Ordinal) && t.IsEffectivelyVisible) == held);
        // The log names a card in the player's language, so the names are compared in English and the number of them in both.
        string line = view.Presentation!.Events.History.Last(l => l.Contains(": ", StringComparison.Ordinal));
        Require(line.Split(": ")[^1].Split(", ").Length == held && (spanish || view.SheetCards.All(c => line.Contains(c.Name, StringComparison.Ordinal))),
            "The Battle Log does not name the cards Hand Scope showed: " + line);
        Settle(); Save("reveal-" + capture);

        // A card on the sheet is read like any other: a tap opens it over the sheet, and closing it leaves the sheet.
        var shown = view.GetVisualDescendants().OfType<CardTile>().First(t => t.Name!.StartsWith("shown_", StringComparison.Ordinal));
        Tap(shown);
        Require(view.Inspection != null, "A tap on a shown card does not open it.");
        Settle(); Save("reveal-inspect-" + capture);
        Escape();
        Require(view.Inspection == null && view.RevealShown?.EventSequence == reveal.EventSequence, "Closing the card closed the sheet under it.");

        // The match goes on behind it: the reveal is still there, with the same cards, until the player closes it, and then it does not come back.
        string[] cards = [.. view.SheetCards.Select(c => c.InstanceId)];
        revision = view.Presentation!.Revision;
        var end = view.Presentation.Decision!.Actions.First(a => a.Role == ActionRole.EndTurn);
        Complete(session.SubmitAsync(DisplayStamp.Of(view.Presentation), end.Id));
        Until(() => view.Presentation!.Revision > revision + 1 && !session.Busy);
        Require(view.RevealShown?.EventSequence == reveal.EventSequence && view.SheetCards.Select(c => c.InstanceId).SequenceEqual(cards), "The reveal did not stay until it was closed.");
        view.SetLanguage(!spanish); Pump();
        Require(view.SheetCards.Select(c => c.InstanceId).SequenceEqual(cards), "The reveal did not survive a change of language.");
        view.SetLanguage(spanish); Pump();
        while (view.RevealShown?.EventSequence == reveal.EventSequence) Tap(Named<Button>("card_sheet_close"));
        Require(view.RevealShown == null, "The match shows a second reveal that never happened.");
        view.SetTextScale(scale); Pump();
        Require(!view.CardSheetShown, "A closed reveal came back.");

        Complete(session.CloseAsync()); host.Close(); Pump(); Complete(session.Controller.DrainShutdownAsync());

        void Ready() => Until(() => view.Presentation is { IsReadOnly: false } && session.CanAdmit(DisplayStamp.Of(view.Presentation)) && view.Stage?.IsArrangeValid == true);
        T Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible)
            ?? throw new InvalidOperationException("There is no " + name + " on screen.");
        void Escape() { host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(); }
        void Tap(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left); Pump();
        }
        void Save(string name)
        {
            Pump();
            using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
            frame.Save("artifacts/" + name + "-360x640.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }

    /// <summary>Lets the artwork arrive for the captures.</summary>
    private static void Settle() { for (int i = 0; i < 60; i++) Pump(); }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("Reveal check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
