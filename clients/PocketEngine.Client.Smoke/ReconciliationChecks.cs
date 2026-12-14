using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// What the table draws when the presentation under it changes in the same match (Milestone 4 B4): each case changes the prepared preview
/// and draws it through the view's own render path, then checks the controls on screen, not the reuse rule. A card whose drawing changed
/// gets a new tile; a card that moved is drawn in its new slot and its old slot is cleared; a card that left play has no tile; an unchanged
/// card keeps its control instance; and a changed hand keeps the model's order, with each card's visible part hitting that card. (Moments
/// staying on their slot across unrelated publications are checked against live matches in <see cref="MomentChecks"/>.)
/// </summary>
public static class ReconciliationChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        var view = new BattlefieldView(scenes);
        var host = new Window { Width = 360, Height = 640, Content = view }; host.Show(); Pump();
        Require(view.Stage != null && view.Presentation != null, "The preview table did not draw.");
        var stage = view.Stage!;
        // The prepared preview, filled up where it is short: an Active on each side, two Benched Pokemon of yours and four hand cards.
        var start = Filled(view.Presentation!);
        view.ShowPreview(start); Pump();
        Require(ReferenceEquals(view.Stage, stage), "Drawing the filled preview rebuilt the stage.");
        Require(start.Player.Active.Pokemon != null && start.Player.Bench.Count(b => b.Pokemon != null) >= 2 && start.Opponent.Active.Pokemon != null
            && start.Hand.Cards.Length >= 3, "The preview has no Active, two Benched Pokemon, an opponent's Active and three hand cards to change.");
        long revision = start.Revision;
        // A same-match change: the stamp moves on, the scope stays.
        var model = start;
        void Show(BattlefieldPresentation next) { model = next with { Revision = ++revision }; view.ShowPreview(model); Pump(); }
        string me = start.Player.PlayerId, them = start.Opponent.PlayerId;
        string Active(string player) => BattlefieldStage.SlotId(player, null);
        string Bench(string player, int number) => BattlefieldStage.SlotId(player, number);
        Dictionary<string, Control> Tiles() => stage.Tiles.ToDictionary(t => t.Card.InstanceId, t => (Control)t, StringComparer.Ordinal);
        int builds = 0;
        void Rendered() { Require(ReferenceEquals(view.Stage, stage), "A same-match change rebuilt the stage."); builds++; }

        // 4 and 1: the opponent's Active takes damage. Its tile is replaced, and it shows the new damage; every other card keeps its control.
        var before = Tiles();
        var target = model.Opponent.Active.Pokemon!;
        var hit = target with { Damage = target.Damage + 30 };
        Show(model with { Opponent = model.Opponent with { Active = model.Opponent.Active with { Pokemon = hit } } }); Rendered();
        var after = Tiles();
        Require(!ReferenceEquals(before[target.InstanceId], after[target.InstanceId]), "A card whose damage changed kept its old tile.");
        Require(stage.TileOf(target.InstanceId)!.Card.Damage == hit.Damage && stage.SlotOf(target.InstanceId) == Active(them), "The damaged card's new tile is not the damaged card in its slot.");
        foreach (var (id, control) in before.Where(t => t.Key != target.InstanceId))
            Require(after.TryGetValue(id, out var same) && ReferenceEquals(control, same), $"Unchanged card {id} was drawn again.");
        var hand = HandTiles();
        CheckHand("after an unrelated board change");

        // 2 and 3: your Active leaves play and your first Benched Pokemon moves up. The Active slot draws that card, its Bench slot is cleared
        // (the rest of the Bench closes up), the old Active has no tile left, and the opponent's cards keep their controls.
        before = Tiles();
        var gone = model.Player.Active.Pokemon!;
        var benched = model.Player.Bench.Where(b => b.Pokemon != null).Select(b => b.Pokemon!).ToList();
        var promoted = benched[0];
        var rest = benched.Skip(1).Select((card, i) => new PokemonSlotPresentation(i + 1, card)).ToImmutableArray();
        Show(model with { Player = model.Player with { Active = new PokemonSlotPresentation(null, promoted), Bench = rest,
            Discard = model.Player.Discard.Add(gone) } }); Rendered();
        after = Tiles();
        Require(stage.SlotOf(promoted.InstanceId) == Active(me) && stage.TileOf(promoted.InstanceId)?.Card.InstanceId == promoted.InstanceId,
            "The promoted card is not drawn in the Active slot.");
        Require(stage.TileOf(gone.InstanceId) == null && stage.SlotOf(gone.InstanceId) == null && !stage.Children.Contains(before[gone.InstanceId]),
            "The card that left play still has a tile on the stage.");
        Require(stage.SlotOf(benched[1].InstanceId) == Bench(me, 1), "The Bench did not close up behind the promoted card.");
        Require(!stage.Children.Contains(before[promoted.InstanceId]), "The promoted card's old Bench tile is still on the stage.");
        var oldLast = Bench(me, benched.Count);
        Require(!stage.Tiles.Any(t => stage.SlotOf(t.Card.InstanceId) == oldLast), "The last Bench slot still shows a card after the Bench closed up.");
        var placements = stage.LayoutSnapshot.ToDictionary(p => p.Id, p => p.Bounds, StringComparer.Ordinal);
        Require(placements.ContainsKey(Active(me)) && Visible(stage.TileOf(promoted.InstanceId)!, placements[Active(me)]), "The promoted card's tile is not where the Active slot is laid out.");
        foreach (var id in new[] { model.Opponent.Active.Pokemon!.InstanceId })
            Require(ReferenceEquals(before[id], after[id]), "A card the change did not touch was drawn again.");
        // The hand did not change: its tiles are the same controls.
        Require(HandTiles().SequenceEqual(hand), "An unchanged hand was drawn again.");

        // 6: the hand changes: the first card is played, the last two swap, and a new card is drawn at the end. The fan shows the model's
        // order, kept cards keep their controls, and each card's visible part is that card for the table's input.
        var cards = model.Hand.Cards;
        var drawn = cards[0] with { InstanceId = cards[0].InstanceId + "-drawn" };
        var reordered = cards.RemoveAt(0);
        reordered = reordered.SetItem(reordered.Length - 1, cards[^2]).SetItem(reordered.Length - 2, cards[^1]).Add(drawn);
        var handBefore = HandTiles().ToDictionary(t => t.Card.InstanceId, StringComparer.Ordinal);
        Show(model with { Hand = new HandPresentation(reordered), Player = model.Player with { HandCount = reordered.Length } }); Rendered();
        var handAfter = HandTiles();
        Require(handAfter.Select(t => t.Card.InstanceId).SequenceEqual(reordered.Select(c => c.InstanceId)), "The hand is not drawn in the model's order.");
        Require(!handAfter.Any(t => t.Card.InstanceId == cards[0].InstanceId), "The played card is still in the hand.");
        foreach (var tile in handAfter.Where(t => t.Card.InstanceId != drawn.InstanceId))
            Require(ReferenceEquals(handBefore[tile.Card.InstanceId], tile), $"Hand card {tile.Card.InstanceId} was drawn again although only its place changed.");
        CheckHand("after the hand changed");

        // Every change above was drawn in place: the stage control survived and no full build ran for a publication in the same match.
        Require(builds == 3, "Not every change was drawn.");
        host.Close(); Pump();
        Console.WriteLine("Reconciliation: a damaged card gets a new tile, a promoted card fills the Active slot and its Bench slot clears, a card that left play has no tile, unchanged cards keep their controls, and a changed hand keeps the model's order with each card hitting itself, all without a rebuild.");

        List<CardTile> HandTiles() => [.. view.Hand!.Children.OfType<CardTile>()];
        void CheckHand(string when)
        {
            var tiles = HandTiles();
            Require(tiles.Select(t => t.Card.InstanceId).SequenceEqual(model.Hand.Cards.Select(c => c.InstanceId)), "The hand's tiles are not the model's cards in order " + when + ".");
            foreach (var tile in tiles)
            {
                Require(tile.Kind == TargetKind.HandCard && tile.Target.CardId == tile.Card.InstanceId, $"Hand tile {tile.Card.InstanceId} names another target " + when + ".");
                var point = tile.TranslatePoint(view.Hand!.VisiblePoint(tile), host)!.Value;
                var (hitTarget, _) = InputTargets.Resolve(host.InputHitTest(point) as Visual, view);
                Require(hitTarget.Kind == TargetKind.HandCard && hitTarget.CardId == tile.Card.InstanceId,
                    $"The visible part of hand card {tile.Card.InstanceId} hits {hitTarget.Kind} {hitTarget.CardId} " + when + ".");
            }
        }
        bool Visible(Control tile, Rect slot)
        {
            var at = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), stage);
            return at is { } centre && slot.Inflate(2).Contains(centre);
        }
    }

    private static BattlefieldPresentation Filled(BattlefieldPresentation model)
    {
        var known = model.Hand.Cards.Concat(new[] { model.Player.Active, model.Opponent.Active }.Concat(model.Player.Bench).Concat(model.Opponent.Bench)
            .Select(s => s.Pokemon).OfType<CardPresentation>()).ToList();
        if (known.Count == 0) throw new InvalidOperationException("The preview has no card to fill the table with.");
        var pokemon = known.FirstOrDefault(c => c.MaxHp != null) ?? known[0];
        int made = 0;
        CardPresentation Copy() => pokemon with { InstanceId = "reconcile-" + (++made).ToString(System.Globalization.CultureInfo.InvariantCulture), Damage = 0 };
        var player = model.Player;
        if (player.Active.Pokemon == null) player = player with { Active = new PokemonSlotPresentation(null, Copy()) };
        var bench = player.Bench.Where(b => b.Pokemon != null).Select(b => b.Pokemon!).ToList();
        while (bench.Count < 2) bench.Add(Copy());
        player = player with { Bench = [.. bench.Select((card, i) => new PokemonSlotPresentation(i + 1, card))] };
        var opponent = model.Opponent;
        if (opponent.Active.Pokemon == null) opponent = opponent with { Active = new PokemonSlotPresentation(null, Copy()) };
        var hand = model.Hand.Cards;
        while (hand.Length < 4) hand = hand.Add((model.Hand.Cards.FirstOrDefault() ?? pokemon) with { InstanceId = "reconcile-hand-" + hand.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        return model with { Player = player with { HandCount = hand.Length }, Opponent = opponent, Hand = new HandPresentation(hand), Revision = model.Revision + 1 };
    }

    private static void Pump()
    {
        for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(10); }
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
