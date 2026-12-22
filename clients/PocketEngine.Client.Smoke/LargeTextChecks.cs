using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The Large text setting (1.5x) on a 360x640 phone, as the Moto G showed it: names on Board cards are never cut more than Standard text cuts them, the type
/// symbol stays, empty-zone labels ("Stadium") stay inside their dashed box, and the Full card's text stays on the card, in English
/// and Spanish, in the preview and with the Active's action rows.
/// </summary>
public static class LargeTextChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        foreach (bool spanish in new[] { false, true })
            foreach (string scenario in new[] { "01-card-energy", "02-attack" })
                Check(scenes, scenario, spanish);
        Console.WriteLine("Large text (1.5x) at 360x640: Board names are cut no more than at Standard, type symbols stay, empty-zone labels stay in their boxes, and Full card text stays on the card (EN/ES).");
    }

    private static void Check(PreparedScenes scenes, string scenario, bool spanish)
    {
        string id = "large-text-" + scenario + (spanish ? "-es" : "-en");
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, spanish, 1.5, liveFactory: _ => session);
        var window = new Window { Width = 360, Height = 640, Content = view };
        window.Show(); Pump();
        Complete(session.StartAsync(scenario));
        PumpUntil(() => view.Presentation is { IsReadOnly: false } && session.CanAdmit(DisplayStamp.Of(view.Presentation)) && view.Stage?.IsArrangeValid == true);

        Save(window, id);
        var boards = view.GetVisualDescendants().OfType<CardFace>().Where(f => f.TierName == "board" && f.IsEffectivelyVisible).ToArray();
        Require(boards.Length >= 2, id + ": expected both Active cards on the board.");
        // Board cards bake in idle moments after the table is laid out, never during layout, so a table of new cards does not stall a frame.
        PumpUntil(() => boards.All(f => !f.IsPrinted || f.Bake != null));
        Require(PrintedCards.BoardBakesInLayout == 0, id + ": " + PrintedCards.BoardBakesInLayout + " board cards were baked during layout.");
        Require(PrintedCards.BoardWidths.Count > 0, id + ": the board card widths were not noted for prebaking.");
        foreach (var face in boards)
        {
            var card = face.Card!;
            if (face.IsPrinted)
            {
                // A Pokémon on the board is the baked simplified card: its name is printed on it, sized to its slot whatever the text
                // scale. The live HP badge over it keeps its whole number and stays within the card's sides (larger text may lift it over the top edge).
                Require(face.Bake != null, id + ": " + card.Name + "'s board card was not baked.");
                var hp = face.SlotControl("hp") ?? throw new InvalidOperationException(id + ": " + card.Name + " has no HP badge.");
                var hpText = hp as TextBlock ?? hp.GetVisualDescendants().OfType<TextBlock>().First();
                var hpBox = Box(hp, face);
                Require(hp.IsEffectivelyVisible && !Trimmed(hpText) && hpBox.X >= -.5 && hpBox.Right <= face.Bounds.Width + .5,
                    id + ": " + card.Name + "'s HP is cut or runs off the side of its card.");
                continue;
            }
            var nameSlot = face.SlotControl("name") ?? throw new InvalidOperationException(id + ": " + card.Name + " has no name.");
            var name = nameSlot as TextBlock ?? nameSlot.GetVisualDescendants().OfType<TextBlock>().First();
            // Large text may not cost the name letters: a name that is cut at all is cut no more than Standard text cuts it, because the
            // top row (name and HP) has stepped back to the Standard size, which is the slot's floor.
            var slot = CardTemplates.Default.Tier("board").For(face.Kind).First(sl => sl.Name == "name");
            double standard = Math.Max(slot.Size * face.Bounds.Width / CardTemplates.Default.Tier("board").Size.Width, slot.Min);
            Require(!Trimmed(name) || name.FontSize <= standard + .01, id + ": the Board name \"" + card.Name + "\" ends in an ellipsis at " + name.FontSize.ToString("0.#")
                + " dp (Standard " + standard.ToString("0.#") + " dp) in " + name.Bounds.Width.ToString("0.#") + " dp on a " + face.Bounds.Width.ToString("0.#") + " dp card.");
            Require(Inside(name, face), id + ": the Board name \"" + card.Name + "\" leaves its card.");
            if (card.Face?.Types is { Length: > 0 })
                Require(face.SlotControl("type") is { IsEffectivelyVisible: true }, id + ": " + card.Name + " lost its type symbol.");
        }
        foreach (var zone in view.GetVisualDescendants().OfType<BattlefieldStage.EmptyZone>().Where(z => z.IsEffectivelyVisible))
            Require(Inside(zone.Label, zone), id + ": the empty-zone label \"" + zone.Label.Text + "\" spills out of its box.");

        // The Active's Full card, with its action rows, and the opponent's Full card: all text stays on the card.
        view.Inspect(view.Presentation!.Player.Active.Pokemon!); Pump(); Pump();
        CheckFull(view.Inspection!, id + " (Active)");
        Save(window, id + "-active");
        view.Inspect(view.Presentation!.Opponent.Active.Pokemon!); Pump(); Pump();
        CheckFull(view.Inspection!, id + " (opponent)");
        Save(window, id + "-inspection");

        window.Close(); Pump();
        Complete(session.CloseAsync());
    }

    private static void CheckFull(CardInspection inspection, string id)
    {
        var card = inspection.CardBounds;
        foreach (var text in inspection.Face.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
        {
            var box = Box(text, inspection);
            Require(box.Left >= card.Left - .5 && box.Right <= card.Right + .5, id + ": \"" + Short(text.Text!) + "\" runs off the card: " + box + " / " + card + ".");
        }
    }

    private static string Short(string text) => text.Length > 30 ? text[..30] + "…" : text;
    private static bool Trimmed(TextBlock text) => text.TextLayout.TextLines.Any(l => l.HasCollapsed);
    private static Rect Box(Visual visual, Visual to) => new(visual.TranslatePoint(default, to)!.Value, visual.Bounds.Size);
    private static bool Inside(TextBlock text, Control box)
    {
        // The ink, not the block: a centred block may be wider than its text.
        var bounds = Box(text, box);
        double scale = RenderScaleOf(text);
        bounds = new Rect(bounds.Position, bounds.Size * scale);
        double ink = Math.Min(bounds.Width, text.TextLayout.WidthIncludingTrailingWhitespace * scale);
        double left = bounds.X + (bounds.Width - ink) / 2;
        return left >= -.5 && left + ink <= box.Bounds.Width + .5 && bounds.Y >= -.5 && bounds.Bottom <= box.Bounds.Height + .5;
    }
    /// <summary>A text inside a Viewbox or a PlateBox is drawn smaller than it lays out.</summary>
    private static double RenderScaleOf(Visual visual)
    {
        var origin = visual.TranslatePoint(default, TopLevel.GetTopLevel(visual)!)!.Value;
        var corner = visual.TranslatePoint(new Point(visual.Bounds.Width, 0), TopLevel.GetTopLevel(visual)!)!.Value;
        return visual.Bounds.Width <= 0 ? 1 : (corner.X - origin.X) / visual.Bounds.Width;
    }

    private static void Save(Window window, string id)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame.");
        Directory.CreateDirectory("artifacts");
        frame.Save("artifacts/" + id + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    private static void Complete(Task task) { PumpUntil(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void PumpUntil(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition()) { if (clock.ElapsedMilliseconds > 20000) throw new TimeoutException("Large text check timed out."); Pump(); }
        Pump(); Pump();
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(20); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
