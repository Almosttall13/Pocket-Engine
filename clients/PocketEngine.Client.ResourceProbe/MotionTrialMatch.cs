using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>
/// The moves as the game plays them (Milestone 7 A2): a prepared match on a table of its own, with the real engine and opponent, played the same way every round.
/// Each round is played twice, with what moves drawn once as a picture and drawn again each frame, to see what the picture is worth.
/// </summary>
public sealed partial class MotionTrialHost
{
    /// <summary>What the player does in a round, as far as the match offers it.</summary>
    private static readonly ActionRole[] Turn = [ActionRole.AttachEnergy, ActionRole.Evolve, ActionRole.Bench, ActionRole.PlayTrainer, ActionRole.Retreat, ActionRole.EndTurn];

    public async Task MeasureMatchAsync(int turns = 2, double pace = 1)
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _controls.IsVisible = false;
        var host = new ClientHost(_view!.Artwork) { MotionPace = pace };
        ClientSession? session = null; BattlefieldView? view = null;
        try
        {
            view = new BattlefieldView(_scenes, artwork: _view.Artwork, liveFactory: scenes => session = new ClientSession(scenes.Catalog!) { AiPacing = global::PocketEngine.Client.Avalonia.App.OpponentPacing }, host: host) { IsHitTestVisible = false };
            _table.Children.Insert(1, view); _view.IsVisible = false;
            string method = ""; int round = 0;
            view.Motion.Played += (kinds, from, prepared) =>
            {
                var run = new MotionRun(round, method + string.Join("+", kinds), 1, Nanoseconds(from), Now(), Math.Round(prepared, 1), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
                _runs.Add(run); Log(new { Event = "run", Run = run });
            };
            await UntilAsync(() => session != null);
            // Something has to change every frame, or a frame that shows a card at rest looks like one that came late.
            var dot = Add(new Border { Background = ClientTheme.Brush("table") }, new Size(2, 2));
            dot.Place(default); dot.Shuttle(new Vector(0, 40), TimeSpan.FromSeconds(.5));
            for (round = 1; round <= _rounds; round++)
                foreach (bool pictures in new[] { true, false })
                {
                    MotionMover.Pictures = pictures; method = pictures ? "" : "Redrawn:";
                    await session!.StartAsync("01-card-energy"); await AtRest();
                    for (int turn = 0; turn < turns; turn++)
                        foreach (var role in Turn)
                        {
                            var model = view.Presentation!;
                            if (model.Result != null || model.Decision is not { Choice: null } decision || decision.Actions.FirstOrDefault(a => a.Role == role) is not { } action) continue;
                            await Task.Delay(_rest);
                            await session.SubmitAsync(DisplayStamp.Of(model), action.Id); await AtRest();
                        }
                }
            Log(new { Event = "done", Runs = _runs.Count });

            Task AtRest() => UntilAsync(() => !view.Moving && view.Presentation is { } model && session!.CurrentStamp == DisplayStamp.Of(model)
                && (model.Result != null || model.Decision != null && session.CanAdmit(DisplayStamp.Of(model))));
        }
        catch (Exception error) { Fail(error); }
        finally
        {
            MotionMover.Pictures = true; _layer.Children.Clear();
            if (view != null) _table.Children.Remove(view);
            _view.IsVisible = true; _controls.IsVisible = true; _busy = false;
            if (session != null) await session.CloseAsync();
        }
    }

    private static long Nanoseconds(long timestamp) => (long)(timestamp * (1e9 / Stopwatch.Frequency));
}
