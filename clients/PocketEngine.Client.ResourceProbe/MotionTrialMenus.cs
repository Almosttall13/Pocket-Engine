using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>Cards that are read, menus, the card browser, the deck editor and the result, as the game shows them (Milestone 9 E4).</summary>
public sealed partial class MotionTrialHost
{
    /// <summary>
    /// Opens and closes each of them once a round. A run begins with the first frame in which something is on its way and ends when all of it is there;
    /// <see cref="MotionRun.PrepareMs"/> is the time from the tap to that frame.
    /// </summary>
    public async Task MeasureMenusAsync(double pace = 1)
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _controls.IsVisible = false;
        var host = new ClientHost(_view!.Artwork) { MotionPace = 0 };
        ClientSession? session = null; BattlefieldView? view = null; int round = 1;
        try
        {
            long seed = 3000;
            view = new BattlefieldView(_scenes, artwork: _view.Artwork, liveFactory: scenes => session = new ClientSession(scenes.Catalog!, nextSeed: () => seed), host: host) { IsHitTestVisible = false };
            _table.Children.Insert(1, view); _view.IsVisible = false;
            await UntilAsync(() => session != null);
            // Something has to change every frame, or a frame that shows everything at rest looks like one that came late.
            var dot = Add(new Border { Background = ClientTheme.Brush("table") }, new Size(2, 2));
            dot.Place(default); dot.Shuttle(new Vector(0, 40), TimeSpan.FromSeconds(.5));
            await session!.StartAsync("02-attack"); await AtRest();
            var built = session.DeckContents("pikachu-ex")!;
            string deck = session.SaveDeck(built with { Name = "Trial", Cards = [.. built.Cards.Take(6)] })!.Id;
            for (round = 1; round <= _rounds; round++)
            {
                var model = view.Presentation!;
                foreach (var (name, card) in new[] { ("hand", model.Hand.Cards[0]), ("table", model.Player.Active.Pokemon!) })
                {
                    await Take("Read card, " + name, () => view.Inspect(card)); await Take("Close card, " + name, view.CloseOverlay);
                }
                await Take("Menu", Menu); await Take("Settings", () => Press("menu_settings")); await Take("Close settings", view.CloseOverlay);
                await Take("Menu", Menu); await Take("Battle Log", () => Press("menu_battle-log")); await Take("Close Battle Log", view.CloseOverlay);
                await Take("New match", view.OpenNewMatch); await Take("Close New match", view.CloseOverlay);

                await Take("Menu", Menu); await Take("Cards", () => Press("menu_cards"));
                await UntilAsync(() => view.CardBrowser is { Shown.Count: > 0 }); await Listed();
                var browser = view.CardBrowser!; var reader = (CardReader)browser.Reader.Parent!;
                // Another card each round, so that its large picture is not there already.
                var read = browser.Shown[(round - 1) % 6];
                await Take("Read card, list", () => reader.Open(read)); await Take("Close card, list", () => reader.Back()); await Take("Close cards", view.CloseOverlay);

                await Take("Menu", Menu); await Take("Decks", () => Press("menu_decks")); await Take("Deck editor", () => Press("deck_row_" + deck));
                var editor = view.Decks!.Editing!; await UntilAsync(() => editor.Finder.Shown.Count > 0 && editor.Strip.Cards.Count > 0); await Listed();
                var added = editor.Finder.Shown.First(c => editor.Deck.Copies(c.Key) == 0);
                await Take("Add a card", () => editor.CardTapped(added, minus: false)); await Take("Remove a card", () => editor.CardTapped(added, minus: true)); await Take("Close decks", view.CloseOverlay);
            }
            foreach (bool win in new[] { true, false })
            {
                while (!await PlayedAsync(win)) if ((seed += 20) >= 3400) throw new InvalidOperationException("No match ended with " + (win ? "a win." : "a loss."));
                for (round = 1; round <= _rounds; round++)
                {
                    await Take(win ? "Win" : "Loss", () => view.ShowResult(asNew: true)); await Take("Close result", () => Press("result_look"));
                }
            }
            Log(new { Event = "done", Runs = _runs.Count });

            void Menu() => view.Stage!.MenuButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Press(string name) => (view.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == name && b.IsEffectivelyVisible) ?? throw new InvalidOperationException("There is no " + name + ".")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Task Listed() => UntilAsync(() => view.GetVisualDescendants().OfType<CardGrid>().All(g => !g.IsEffectivelyVisible || g.DrawnCount > 0 && g.Unfinished == 0));
            bool Riding() => view.Sheets.Any(s => s.Rides.Any || s.Leaving > 0) || view.Decks is { } decks && (decks.Rides.Any || decks.Editing is { } page && (page.Strip.Rides.Any || page.Strip.Going > 0))
                || view.ResultCounting || view.GetVisualDescendants().OfType<EnergyStreak>().Any();
            async Task Take(string method, Action act)
            {
                await Task.Delay(_rest); host.MotionPace = pace;
                var before = Work(); long tapped = Now();
                act();
                // The time is taken where the frame is reported: the UI thread may be at something else by then.
                long start = await ElementComposition.GetElementVisual(view)!.Compositor.RequestCompositionBatchCommitAsync().Rendered
                    .ContinueWith(_ => Now(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                await UntilAsync(() => !Riding());
                var run = new MotionRun(round, method, 1, start, Now(), Math.Round((start - tapped) / 1e6, 1), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) { Work = [.. Work().Zip(before, (now, then) => now - then)] };
                _runs.Add(run); Log(new { Event = "run", Run = run });
                host.MotionPace = 0;
            }
            // Plays to win, or only ends its turns, and says whether it ended that way.
            async Task<bool> PlayedAsync(bool win)
            {
                await session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4"); await AtRest();
                await session.EditOpeningAsync(DisplayStamp.Of(view.Presentation!), new PlaceOpeningIntent(view.Presentation!.Decision!.Opening!.Candidates[0].InstanceId, [])); await AtRest();
                await session.SubmitOpeningAsync(DisplayStamp.Of(view.Presentation!)); await AtRest();
                for (int moves = 0; moves < 300 && view.Presentation is { Result: null, Decision: { } decision } model; moves++)
                {
                    if (decision.Choice is { } choice)
                    {
                        foreach (var option in choice.Options)
                        {
                            if (session.CanSubmit) break;
                            var draft = ChoiceDraft.Of(choice, session); draft.Toggle(option.Id);
                            await session.EditChoiceAsync(DisplayStamp.Of(view.Presentation!), draft.Answer()); await AtRest();
                        }
                        if (!session.CanSubmit || !await session.SubmitChoiceAsync(DisplayStamp.Of(view.Presentation!))) return false;
                    }
                    else
                    {
                        var action = (win ? Fighting : [ActionRole.EndTurn]).SelectMany(role => decision.Actions.Where(a => a.Role == role)).FirstOrDefault() ?? decision.Actions[^1];
                        await session.SubmitAsync(DisplayStamp.Of(model), action.Id);
                    }
                    await AtRest();
                }
                if (view.Presentation?.Result == null || MatchSummary.Of(view.Presentation)!.Outcome != (win ? MatchOutcome.Win : MatchOutcome.Loss)) return false;
                await UntilAsync(() => view.ResultShown); Press("result_look"); return true;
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
}
