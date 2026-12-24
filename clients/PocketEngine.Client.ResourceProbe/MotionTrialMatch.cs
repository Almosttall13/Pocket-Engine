using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>
/// The moves and the attacks as the game plays them (Milestone 7 A2 and A3): a prepared match on a table of its own, with the real engine and opponent, played the same way every round.
/// </summary>
public sealed partial class MotionTrialHost
{
    /// <summary>What the player does in a turn, as far as the match offers it. An attack ends the turn, and a retreat may leave no Energy for one, so every third round has a retreat instead.</summary>
    private static readonly ActionRole[] Playing = [ActionRole.AttachEnergy, ActionRole.Evolve, ActionRole.Bench, ActionRole.PlayTrainer],
        Fighting = [.. Playing, ActionRole.Attack, ActionRole.EndTurn], Retreating = [.. Playing, ActionRole.Retreat, ActionRole.EndTurn];

    /// <param name="opening">Only the start of a match, once a round: the deal, the opening cards on their way to their places, both boards turned over and the first draw (A4).</param>
    public async Task MeasureMatchAsync(int turns = 3, double pace = 1, bool opening = false)
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _controls.IsVisible = false;
        var host = new ClientHost(_view!.Artwork) { MotionPace = pace };
        ClientSession? session = null; BattlefieldView? view = null;
        try
        {
            view = new BattlefieldView(_scenes, artwork: _view.Artwork, liveFactory: scenes => session = new ClientSession(scenes.Catalog!, nextSeed: () => 700) { AiPacing = global::PocketEngine.Client.Avalonia.App.OpponentPacing }, host: host) { IsHitTestVisible = false };
            _table.Children.Insert(1, view); _view.IsVisible = false;
            int round = 0;
            int[] before = []; view.Motion.Left += () => before = Work();
            view.Motion.Played += (kinds, from, prepared) =>
            {
                var run = new MotionRun(round, string.Join("+", kinds), 1, Nanoseconds(from), Now(), Math.Round(prepared, 1), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) { Work = [.. Work().Zip(before, (now, then) => now - then)] };
                _runs.Add(run); Log(new { Event = "run", Run = run });
            };
            view.Motion.Skipped += (kinds, why) => Log(new { Event = "skipped", Round = round, Method = string.Join("+", kinds), Why = why });
            await UntilAsync(() => session != null);
            // Something has to change every frame, or a frame that shows a card at rest looks like one that came late.
            var dot = Add(new Border { Background = ClientTheme.Brush("table") }, new Size(2, 2));
            dot.Place(default); dot.Shuttle(new Vector(0, 40), TimeSpan.FromSeconds(.5));
            for (round = 1; round <= _rounds; round++)
            {
                if (opening)
                {
                    await Task.Delay(_rest);
                    await session!.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4"); await AtRest();
                    var stamp = DisplayStamp.Of(view.Presentation!);
                    await session.EditOpeningAsync(stamp, new PlaceOpeningIntent(view.Presentation!.Decision!.Opening!.Candidates[0].InstanceId, [])); await AtRest();
                    await session.SubmitOpeningAsync(DisplayStamp.Of(view.Presentation!)); await AtRest();
                    continue;
                }
                await session!.StartAsync("01-card-energy"); await AtRest();
                for (int turn = 0; turn < turns; turn++)
                    foreach (var role in round % 3 == 0 ? Retreating : Fighting)
                    {
                        // Whose turn it became, a choice comes first: which Pokémon goes to the Active Spot, or what an effect asks.
                        while (view.Presentation is { Result: null, Decision.Choice: not null }) { if (!await AnswerAsync()) break; await AtRest(); }
                        var model = view.Presentation!;
                        if (model.Result != null || model.Decision is not { Choice: null } decision || decision.Actions.FirstOrDefault(a => a.Role == role) is not { } action) continue;
                        await Task.Delay(_rest);
                        await session.SubmitAsync(DisplayStamp.Of(model), action.Id); await AtRest();
                    }
            }
            Log(new { Event = "done", Runs = _runs.Count });

            // The first candidates it takes.
            async Task<bool> AnswerAsync()
            {
                var choice = view.Presentation!.Decision!.Choice!;
                foreach (var option in choice.Options)
                {
                    if (session!.CanSubmit) break;
                    var draft = ChoiceDraft.Of(choice, session); draft.Toggle(option.Id);
                    await session.EditChoiceAsync(DisplayStamp.Of(view.Presentation!), draft.Answer()); await AtRest();
                }
                return session!.CanSubmit && await session.SubmitChoiceAsync(DisplayStamp.Of(view.Presentation!));
            }
            Task AtRest() => UntilAsync(() => !view.Moving && view.Presentation is { } model && session!.CurrentStamp == DisplayStamp.Of(model)
                && (model.Result != null || model.Decision != null && session.CanAdmit(DisplayStamp.Of(model))));
        }
        catch (Exception error) { Fail(error); }
        finally
        {
            _layer.Children.Clear();
            if (view != null) _table.Children.Remove(view);
            _view.IsVisible = true; _controls.IsVisible = true; _busy = false;
            if (session != null) await session.CloseAsync();
        }
    }

    private static int[] Work() => [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), PrintedCards.BakeCount];
    private static long Nanoseconds(long timestamp) => (long)(timestamp * (1e9 / Stopwatch.Frequency));
}
