using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The table on screen is where its geometry says (Milestone 5 L1): the portable tests judge <see cref="TableGeometry"/>, and this ties what
/// they judge to what is drawn, at whatever size, render scale and hand the caller has on screen.
/// </summary>
public static class GeometryChecks
{
    public static void Drawn(BattlefieldView view, string id)
    {
        var geometry = view.Geometry ?? throw new InvalidOperationException(id + ": the table has no geometry.");
        var stage = view.Stage!; var hand = view.Hand!;
        // The geometry is the usable area's; the view may have the system bars' room around it.
        var usable = new Vector(view.Padding.Left, view.Padding.Top);
        Same("stage", stage, geometry.StageArea);
        foreach (var place in stage.LayoutSnapshot.Where(p => !p.Id.StartsWith("moment:", StringComparison.Ordinal)))
        {
            var expected = geometry.Find(place.Id) ?? throw new InvalidOperationException($"{id}: the geometry has no {place.Id}.");
            Near(place.Id, place.Bounds.Translate(stage.TranslatePoint(default, view)!.Value), expected.Bounds, .01);
        }
        // A hand past its limit pans: its places are those of the unscrolled hand.
        double panned = view.HandScroll!.Offset.X;
        var cards = hand.Children.OfType<CardTile>().ToArray();
        foreach (var tile in cards)
        {
            var expected = geometry.Find(GeometryIds.HandCard(tile.Card.InstanceId)) ?? throw new InvalidOperationException($"{id}: the geometry has no hand card {tile.Card.InstanceId}.");
            // Without the turn, and without the lift of a card under the mouse.
            if (!ReferenceEquals(tile, hand.Hovered)) Near("hand card", tile.Bounds.Translate(hand.TranslatePoint(default, view)!.Value + new Point(panned, 0)), expected.Bounds, 1.01);
        }
        int placed = geometry.Placements.Count(p => p.Kind == PlacementKind.HandCard);
        if (placed != cards.Length) throw new InvalidOperationException($"{id}: the geometry places {placed} hand cards, {cards.Length} are drawn.");
        var backs = stage.OpponentHand.Children;
        for (int i = 0; i < backs.Count; i++)
            Near("card back", backs[i].Bounds.Translate(stage.OpponentHand.TranslatePoint(default, view)!.Value), geometry.Find(GeometryIds.OpponentBack(i))!.Bounds, 1.01);
        Same("player's HUD bar", stage.PlayerHud.Children.Single(), geometry.Find(GeometryIds.PlayerHud)!.Bounds);
        if (geometry.Dock > 0) return;
        var tabs = view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Name is "battle_log_tab" or "match_status_tab").Select(b => (Control)b.Parent!).ToArray();
        if (tabs.Length != 2) throw new InvalidOperationException($"{id}: {tabs.Length} edge tabs are drawn.");
        Same("Battle Log tab", tabs[0], geometry.Find(GeometryIds.BattleLogTab)!.Bounds);
        Same("match status tab", tabs[1], geometry.Find(GeometryIds.MatchStatusTab)!.Bounds);

        void Same(string what, Control control, InputRect expected) => Near(what, new Rect(control.TranslatePoint(default, view)!.Value, control.Bounds.Size), expected, 1.01);
        // Controls are drawn on whole pixels: up to one pixel from the computed place.
        void Near(string what, Rect drawn, InputRect expected, double tolerance)
        {
            drawn = drawn.Translate(-usable);
            if (Math.Abs(drawn.X - expected.X) > tolerance || Math.Abs(drawn.Y - expected.Y) > tolerance || Math.Abs(drawn.Width - expected.Width) > tolerance
                || Math.Abs(drawn.Height - expected.Height) > tolerance)
                throw new InvalidOperationException($"{id}: {what} is drawn at {drawn}, not where the geometry puts it, {expected}.");
        }
    }
}
