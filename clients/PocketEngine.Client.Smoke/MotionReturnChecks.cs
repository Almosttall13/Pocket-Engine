using Avalonia;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>A Trainer that is played and does not stay away (Milestone 7 A4).</summary>
public static partial class MotionChecks
{
    /// <summary>
    /// Lucky Ice Pop, played by the real engine: with heads it goes back to the hand, and with tails to the discard pile. It is seen to go there with
    /// reduced motion as with full. The plan gives that no step with a time of its own, so the look of the played card has to show it.
    /// </summary>
    private static void Returned(PreparedScenes scenes, bool frames)
    {
        using var table = new Table(scenes, 1, pace: 0);
        table.Start(() => table.Session.StartAsync("01-card-energy"));
        var view = table.View; int match = 5000; var (cards, rules) = scenes.Catalog!.Content;
        foreach (bool reduced in new[] { false, true })
            foreach (bool heads in new[] { true, false })
                foreach (string viewer in heads ? ["A"] : new[] { "A", "B" }) // a card that goes back to the opponent's hand is on no board of the player's, so there is no picture of it to show
                {
                    string what = $"Lucky Ice Pop, {(heads ? "heads" : "tails")}, as {viewer} sees it, {(reduced ? "reduced" : "full")}";
                    view.SetMotion(reduced ? ClientSettings.ReducedMotion : ClientSettings.FullMotion);
                    var (before, after, card) = IcePopScene.Play(cards, rules, viewer, heads, new(++match));
                    table.Host.MotionPace = 0; view.ShowPreview(before); Table.Wait(50);
                    table.Host.MotionPace = 1; view.ShowPreview(after);
                    table.Until(() => view.Motion.Synchronized || !view.Moving, what: what);
                    Require(view.Motion.Synchronized, "It does not play: " + what);
                    var script = view.Motion.Script!; var played = script.Plan.Steps.Single(s => s.Kind == MotionKind.Trainer);
                    Require(script.Plan.Steps.Any(s => s.Kind == (heads ? MotionKind.Return : MotionKind.Discard)), "The card does not leave the middle: " + what);
                    // Where the card is headed: its place in the player's hand, the opponent's hand, or a discard pile.
                    var to = view.GeometryFor(after)!; bool own = viewer == "A";
                    var home = !heads ? Centre(to.DiscardPlate(!own)) : own ? Centre(to.Find(GeometryIds.HandCard(card))!.Bounds) : Centre(to.OpponentHand);
                    double seen = reduced && heads ? played.End : played.End - 60; // one fades in until the end of the step, the others are gone by then
                    var going = script.Movers.Where(m => Math.Abs(m.Last.Centre.X - home.X) < 20 && Math.Abs(m.Last.Centre.Y - home.Y) < 20 && m.SeenAt(seen)).ToArray();
                    Require(going.Length == 1, $"{going.Length} cards are seen to go where the played one does, to {home}: {what}; {string.Join(", ", script.Movers.Select(m => m.Last + " " + m.Span))}");
                    if (reduced && heads && own) Require(going[0].Lands == card && going[0].SeenAt(script.Length), "The card does not stay in the hand it came back to: " + what);
                    if (frames) table.Film($"returned-{(reduced ? "reduced" : "full")}-{(heads ? "heads" : "tails")}-{viewer}");
                    table.Until(() => !view.Moving, what: what);
                    Require(ReferenceEquals(view.Presentation, after) && after.Hand.Cards.Any(c => c.InstanceId == card) == (heads && own), "The published board is not on the table: " + what);
                    if (heads && own) Require(view.Hand!.Children.OfType<CardTile>().Single(t => t.Card.InstanceId == card).Opacity == 1, "The card that came back is hidden: " + what);
                }
        static Point Centre(InputRect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    }
}
