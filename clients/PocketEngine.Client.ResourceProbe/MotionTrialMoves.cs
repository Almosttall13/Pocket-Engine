using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>
/// The moves as the owner described them (docs/client/roadmap/milestone-7-animation-spec.md), with the energy effects of
/// <see cref="Effects"/> when they are on. A move first gets everything it shows ready, so that only its motion is timed.
/// </summary>
public sealed partial class MotionTrialHost
{
    private delegate Task Play();

    /// <summary>The moves that can be played by hand.</summary>
    public static IReadOnlyList<string> Moves { get; } = ["Draw", "Draw 2", "Play", "Evolve", "Energy", "Trainer", "Switch", "Attack", "Knock Out", "Point", "2 points", "Whole attack"];

    /// <summary>
    /// Plays every move <c>rounds</c> times and logs when each ran. A dot in the corner keeps moving meanwhile, so the phone shows a frame every
    /// refresh even while a card hovers, and a gap between frames is a late frame and not a pause of the move.
    /// </summary>
    /// <param name="effects">Only the moves that have an energy effect, with it, drawn each way (Milestone 9 E0).</param>
    public async Task MeasureMovesAsync(double speed = 1, bool effects = false)
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _controls.IsVisible = false; double chosen = _speed; var drawn = _effects; _speed = speed;
        try
        {
            await Task.Delay(_rest * 2);
            for (int round = 1; round <= _rounds; round++)
                foreach (var (move, method) in effects ? Effects.SelectMany(m => Enum.GetValues<EffectMethod>().Select(e => (m, (EffectMethod?)e))) : Moves.Select(m => (m, (EffectMethod?)null)))
                {
                    _effects = method;
                    var run = await StageAsync(move, async (play, prepared) =>
                    {
                        var dot = Add(new Border { Background = ClientTheme.Brush("table") }, new Size(2, 2));
                        dot.Place(default); dot.Shuttle(new Vector(0, 40), TimeSpan.FromSeconds(.5));
                        await Task.Delay(_rest);
                        double cpu = Cpu(); long start = Now(); await play(); long end = Now(); cpu = Cpu() - cpu;
                        return new MotionRun(round, method == null ? move : $"{move}, {method}", 1, start, end, prepared, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) { CpuMs = Math.Round(cpu, 1) };
                    });
                    _runs.Add(run); Log(new { Event = "run", Run = run });
                    await Task.Delay(_rest);
                }
            Log(new { Event = "done", Runs = _runs.Count });
        }
        catch (Exception error) { Fail(error); }
        finally { _controls.IsVisible = true; _speed = chosen; _effects = drawn; _busy = false; }
    }

    /// <summary>Plays one move at the chosen speed; the table is as it was afterwards.</summary>
    public async Task PlayAsync(string move)
    {
        if (_busy || !Ready) return;
        _busy = true;
        try { await StageAsync(move, async (play, _) => { await play(); await Task.Delay(400); return true; }); }
        catch (Exception error) { Fail(error); }
        finally { _busy = false; }
    }

    private async Task<T> StageAsync<T>(string move, Func<Play, double, Task<T>> run)
    {
        var hidden = new List<Control>(); var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var play = await PrepareMoveAsync(move, hidden);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); // what was made is laid out
            return await run(play, Math.Round(watch.Elapsed.TotalMilliseconds, 1));
        }
        finally { foreach (var control in hidden) control.Opacity = 1; _layer.Children.Clear(); }
    }

    private Task Wait(double seconds) => Task.Delay(Time(seconds));

    private async Task<Play> PrepareMoveAsync(string move, List<Control> hidden)
    {
        var model = _view!.Presentation!; var stage = _view.Stage!;
        string you = model.Player.PlayerId, they = model.Opponent.PlayerId;
        var active = model.Player.Active.Pokemon!; var foe = model.Opponent.Active.Pokemon!;
        Rect mine = Spot(you + ":active"), theirs = Spot(they + ":active"), bench = Spot(you + ":bench:0"), deck = Spot(you + ":deck"), discard = Spot(you + ":discard");
        var tiles = _view.Hand!.Children.OfType<CardTile>().ToArray();
        Rect Hand(CardTile tile) => new(tile.TranslatePoint(default, _layer) ?? default, tile.Bounds.Size);
        var middle = new Point(_layer.Bounds.Width / 2, _layer.Bounds.Height / 2);
        double aspect = CardParts.Default.Size.Height / CardParts.Default.Size.Width, handWidth = tiles[^1].Bounds.Width;
        double full = Math.Min(_layer.Bounds.Width, _layer.Bounds.Height / aspect) * .94; // a card toward the camera fills the screen
        void Hide(CardPresentation card) { if (stage.TileOf(card.InstanceId) is { } tile) { tile.Opacity = 0; hidden.Add(tile); } }
        async Task<Mover> Board(CardPresentation card, Rect at) => (await MoverAsync(card, false, at.Size, MotionMethod.Control)).WithShadow();
        async Task<Mover> Held(CardPresentation card) => (await MoverAsync(card, true, tiles[^1].Bounds.Size, MotionMethod.Control)).WithShadow();
        // A Pokémon goes from one spot to another through the air: up, across while it is high, and then straight down.
        async Task Carry(Mover card, Rect from, Rect to, Action? across = null)
        {
            var above = new Point(0, 24);
            card.Lift(1, Time(.22)); card.To(from.Center - above, from.Width * 1.45, Time(.22), new CubicEaseOut()); await Wait(.24);
            across?.Invoke();
            card.To(to.Center - above, to.Width * 1.3, Time(.32), new SineEaseInOut()); await Wait(.38);
            card.Drop(to.Center, to.Width, Time(.3)); await Wait(.3);
        }

        async Task<(Mover Card, Control Back, Control Face)> CloseUp(CardPresentation card)
        {
            var size = new Size(full, full * aspect); bool here = true;
            var art = _scenes!.Artwork.GetValueOrDefault(card.ArtworkKey);
            var face = new CardFace(card, "full", false, 1, _view.Artwork, art, () => here, ArtworkPriority.Full) { Width = size.Width, Height = size.Height };
            face.DetachedFromVisualTree += (_, _) => here = false;
            var back = new Viewbox { Stretch = Stretch.Fill, Child = CardFace.Back(1), Width = size.Width, Height = size.Height, Opacity = 0 };
            var both = Add(new Panel { Children = { face, back } }, size);
            await UntilAsync(() => face.Bounds.Width > 0 && ArtReady(face) && (!face.IsPrinted || face.Bake != null));
            return (both, back, face);
        }
        async Task<Play> DrawAsync(int count)
        {
            var cards = new List<(Mover Card, Control Back, Control Face, Rect Home)>();
            for (int i = 0; i < count; i++)
            {
                var tile = tiles[^(count - i)]; var (card, back, face) = await CloseUp(tile.Card); cards.Add((card, back, face, Hand(tile)));
            }
            async Task One(Mover card, Control back, Control face, Rect home, Task? before, TaskCompletionSource dropping)
            {
                var below = new Point(middle.X, _layer.Bounds.Height + full * aspect * .3);
                back.Opacity = 1; face.Opacity = 0; // hidden and not collapsed: a collapsed card lets its artwork go
                card.Show(deck.Center, deck.Width); card.To(below, handWidth, Time(.25), new CubicEaseIn());
                await Wait(.25);
                if (before != null) await before;
                // It turns over on the way up: the back until it is edge on, then the face.
                card.To(middle, full, Time(.5), new CubicEaseOut());
                await card.TurnAsync(0, 90, Time(.2));
                back.Opacity = 0; face.Opacity = 1;
                await card.TurnAsync(-90, 0, Time(.3));
                await Wait(.35);
                dropping.TrySetResult();
                card.To(home.Center, home.Width, Time(.35), new CubicEaseIn()); await Wait(.35);
            }
            return async () =>
            {
                Task? before = null; var all = new List<Task>();
                foreach (var (card, back, face, home) in cards)
                {
                    var dropping = new TaskCompletionSource(); all.Add(One(card, back, face, home, before, dropping)); before = dropping.Task;
                }
                await Task.WhenAll(all);
            };
        }
        // A dragged card is let go beside its slot: it hovers, rises, and becomes the board's picture of it as it drops.
        async Task<Play> DropAsync(Rect slot, double hover)
        {
            var held = await Held(active); var landed = await Board(active, slot);
            var hand = slot.Center + new Point(26, 34);
            // Energy rushes to the card while it is up; the white hides that it becomes the board's picture.
            const double Rushing = .5; bool energy = hover > 0 && _effects != null; double up = energy ? Rushing : hover;
            if (energy) { held.WithEnergy(Evolving); landed.WithEnergy(Evolving); }
            Action rush = energy ? await WithEffectAsync(() => Rush(slot.Center - new Point(0, 24), Time(Rushing).TotalMilliseconds, 1)) : () => { };
            Action shoot = energy ? await WithEffectAsync(() => ShootUp(slot, Time(.45).TotalMilliseconds, 1)) : () => { };
            return async () =>
            {
                var above = slot.Center - new Point(0, 24); double high = Math.Max(slot.Width, handWidth) * 1.4;
                held.Show(hand, handWidth); await Wait(.1);
                held.Lift(1, Time(.2)); held.To(above, high * .8, Time(.2), new CubicEaseOut()); await Wait(.2);
                rush(); held.Whiten(Time(Rushing), Time(.2)); await Wait(up);
                // It becomes the board's picture while it is still high, so that nothing but the fall is seen as it falls.
                landed.Show(above, high * .85); landed.Lift(1, TimeSpan.FromMilliseconds(1)); landed.To(above, high, Time(.1), new CubicEaseOut());
                landed.Fade(0, 1, Time(.08)); held.Fade(1, 0, Time(.1)); held.Lift(0, Time(.06)); landed.Whiten(TimeSpan.FromMilliseconds(1), Time(.4)); await Wait(.14);
                landed.Drop(slot.Center, slot.Width, Time(.3)); await Wait(.3 * .62); shoot(); await Wait(.3 * .38 + (energy ? .3 : 0));
            };
        }
        async Task<Play> EnergyAsync()
        {
            var disc = Add(SemanticIcons.EnergyDisc(model.Player.EnergyZone.Next ?? EnergyType.Grass), new Size(40, 40));
            await UntilAsync(() => disc.Root.Bounds.Width > 0);
            var over = mine.Center + new Point(20, 10); var spot = new Point(mine.X + 9, mine.Bottom + 2);
            return async () =>
            {
                disc.Show(over, 40); await Wait(.05);
                disc.To(over, 56, Time(.08)); await Wait(.08); disc.To(over, 30, Time(.08)); await Wait(.08);
                disc.To(spot, 14, Time(.16), new CubicEaseIn()); await Wait(.16);
                disc.To(spot, 24, Time(.08)); await Wait(.08); disc.To(spot, 14, Time(.1)); await Wait(.1);
            };
        }
        async Task<Play> TrainerAsync()
        {
            var card = tiles.Select(t => t.Card).FirstOrDefault(c => c.Face?.PrintedHp == null) ?? tiles[^1].Card;
            var (face, _, _) = await CloseUp(card); bool energy = _effects != null;
            var burst = await WithEffectAsync(() => Burst(middle, _layer.Bounds.Width, Time(.45).TotalMilliseconds, Bursting, 1));
            return async () =>
            {
                face.Show(mine.Center, handWidth); face.To(middle, full, Time(.4), new CubicEaseOut());
                await face.TurnAsync(-16, 0, Time(.6)); await Wait(.4); // it stops when it faces the player
                if (energy) { burst(); face.To(middle, full * 1.08, Time(.12)); face.Fade(1, 0, Time(.12)); await Wait(.45); return; }
                face.To(discard.Center, discard.Width * .8, Time(.3), new CubicEaseIn()); await Wait(.3); face.Root.IsVisible = false;
            };
        }
        async Task<Play> SwitchAsync()
        {
            // The prepared turn has no Benched Pokémon of yours: the opponent's Active stands in for one.
            var front = await Board(active, mine); var reserve = await Board(foe, mine);
            return async () =>
            {
                Hide(active); front.Show(mine.Center, mine.Width); reserve.Show(bench.Center, bench.Width); await Wait(.05);
                await Carry(reserve, bench, mine, () => front.To(bench.Center, bench.Width, Time(.32)));
            };
        }

        // The attack, the Knock Out and the point share their two cards.
        var target = move is "Attack" or "Knock Out" or "Whole attack" ? await Board(foe, theirs) : null;
        var attacker = move is "Attack" or "Knock Out" or "Whole attack" ? await Board(active, mine) : null;
        void Fighters() { Hide(foe); Hide(active); target!.Show(theirs.Center, theirs.Width); attacker!.Show(mine.Center, mine.Width); }
        async Task<Play> AttackAsync()
        {
            var name = active.Face?.Attacks.FirstOrDefault()?.Name ?? "Attack";
            // Just below the raised attacker, and rising to the right, so that the card stays in view.
            const double Tilt = -5; var raised = mine.Center - new Point(0, 16); double wide = mine.Width * 1.35;
            var under = new Point(middle.X, raised.Y + mine.Height * 1.35 / 2 + Math.Tan(-Tilt * Math.PI / 180) * wide / 2 + BannerHeight / 2);
            var size = new Size(Length(Tilt), BannerHeight);
            var bar = AttackBanner.Create(name, active.Face?.Name ?? active.Name, AttackBanner.TypeOf(active), size, _layer.Bounds.Width);
            bar.RenderTransform = new RotateTransform(Tilt);
            var banner = Add(bar, size);
            var sides = await WithEffectAsync(() => FromSides(mine, Time(.35).TotalMilliseconds, AttackColor(active), 1));
            await UntilAsync(() => banner.Root.Bounds.Width > 0);
            return async () =>
            {
                attacker!.To(raised, wide, Time(.22), new CubicEaseOut());
                var turning = attacker.TurnAsync(-14, 14, Time(1.35)); await Wait(.22);
                await Through(banner, under, Tilt, .8);
                await turning; _ = attacker.TurnAsync(14, 0, Time(.12));
                attacker.To(mine.Center, mine.Width, Time(.15), new CubicEaseIn()); await Wait(.15);
                sides(); target!.Shake(Time(.35)); await Wait(.35);
            };
        }
        async Task<Play> KnockOutAsync()
        {
            var stamp = Add(new Border { Background = ClientTheme.Brush("knockout"), CornerRadius = new CornerRadius(6), Child = Line("KO", 20, "knockoutInk") }, new Size(56, 30));
            await UntilAsync(() => stamp.Root.Bounds.Width > 0);
            var pile = Spot(they + ":discard");
            var beam = await WithEffectAsync(() => Beam(theirs.Center, pile.Center, Time(.35).TotalMilliseconds, 1));
            return async () =>
            {
                stamp.Show(theirs.Center, 150); stamp.To(theirs.Center, 56, Time(.18), new CubicEaseIn()); await Wait(.18 + .25);
                target!.To(theirs.Center, 1, Time(.2), new CubicEaseIn()); await Wait(.2); target.Root.IsVisible = false;
                beam(); stamp.Fade(1, 0, Time(.15)); await Wait(.15);
                target.Show(pile.Center - new Point(0, 26), theirs.Width * .8); target.Root.IsVisible = true;
                target.To(pile.Center, pile.Width, Time(.25), new CubicEaseIn()); await Wait(.25); target.Root.IsVisible = false;
            };
        }
        async Task<Play> PointAsync(int points)
        {
            int spaces = model.PointsToWin ?? model.Table?.PointsToWin ?? 3, held = model.Player.Points;
            var gold = new List<Ellipse>(); var glows = new List<Ellipse>();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < spaces; i++)
            {
                var glow = new Ellipse { Width = 34, Height = 34, Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromRgb(255, 214, 64), .55), new GradientStop(Color.FromArgb(0, 255, 214, 64), 1) } }, Opacity = 0 };
                var fill = new Ellipse { Width = 22, Height = 22, Fill = Brushes.Gold, Opacity = i < held ? 1 : 0 };
                glows.Add(glow); gold.Add(fill);
                row.Children.Add(new Grid { Width = 34, Height = 34, Children = { glow, new Ellipse { Width = 24, Height = 24, Stroke = ClientTheme.Brush("pointLine"), StrokeThickness = 2 }, fill } });
            }
            var banner = Banner(0, Line(model.Player.PlayerId, 20, "hudInk"), row);
            var plus = Add(new Border { Background = ClientTheme.Brush("hud"), CornerRadius = new CornerRadius(22),
                Child = Line($"+{points} point{(points == 1 ? "" : "s")}!", 28, "hudInk") }, new Size(220, 48));
            await UntilAsync(() => banner.Root.Bounds.Width > 0 && plus.Root.Bounds.Width > 0);
            return async () =>
            {
                Enter(banner, middle); await Wait(.2);
                for (int i = held; i < Math.Min(spaces, held + points); i++)
                {
                    glows[i].Opacity = 1; await Wait(.25); gold[i].Opacity = 1; await Wait(.12); glows[i].Opacity = 0;
                }
                var over = middle - new Point(0, 78);
                plus.Show(over, 90); plus.Fade(0, 1, Time(.08)); plus.To(over, 220, Time(.15), new BackEaseOut()); await Wait(.6);
                Leave(banner, middle); plus.To(over + new Point(_layer.Bounds.Width, 0), 220, Time(.2), new CubicEaseIn()); await Wait(.2);
            };
        }
        async Task<Play> WholeAsync()
        {
            var attack = await AttackAsync(); var knockOut = await KnockOutAsync(); var point = await PointAsync(1);
            var reserve = model.Opponent.Bench.Select(s => s.Pokemon).OfType<CardPresentation>().First();
            var from = Spot(stage.SlotOf(reserve.InstanceId)!); var next = await Board(reserve, theirs);
            var pack = Spot(they + ":deck"); var back = Add(CardFace.Back(1), new Size(handWidth, handWidth * OpponentHandFan.BackAspect));
            return async () =>
            {
                Fighters(); await attack(); await knockOut(); await point();
                Hide(reserve); next.Show(from.Center, from.Width); await Carry(next, from, theirs); await Wait(.1);
                back.Show(pack.Center, pack.Width); back.To(new Point(middle.X, 0), pack.Width, Time(.3)); await Wait(.3);
            };
        }
        Play WithFighters(Play play) => async () => { Fighters(); await Wait(.05); await play(); };
        return move switch
        {
            "Draw" => await DrawAsync(1), "Draw 2" => await DrawAsync(2), "Play" => await DropAsync(bench, 0), "Evolve" => await DropAsync(mine, .35),
            "Energy" => await EnergyAsync(), "Trainer" => await TrainerAsync(), "Switch" => await SwitchAsync(), "Attack" => WithFighters(await AttackAsync()),
            "Knock Out" => WithFighters(await KnockOutAsync()), "Point" => await PointAsync(1), "2 points" => await PointAsync(2), "Whole attack" => await WholeAsync(),
            _ => throw new ArgumentException("No such move: " + move),
        };
    }

    // ----- Banners -----

    private static TextBlock Line(string text, double size, string ink) => new()
    {
        Text = text, FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight, FontSize = size, Foreground = ClientTheme.Brush(ink), TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
    private const double BannerHeight = 84;
    /// <summary>A bar across the table, tilted by <paramref name="tilt"/> degrees and then long enough to still reach past both edges.</summary>
    private Mover Banner(double tilt, params Control[] lines)
    {
        var column = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; column.Children.AddRange(lines);
        var bar = new Border { Background = ClientTheme.Brush("hud"), Padding = new Thickness(12, 6), Child = column };
        if (tilt != 0) bar.RenderTransform = new RotateTransform(tilt);
        return Add(bar, new Size(Length(tilt), BannerHeight));
    }
    private double Length(double tilt) => _layer.Bounds.Width * (tilt == 0 ? 1 : 1.1);
    /// <summary>A banner's length to the left (-1) or right (1) of <paramref name="centre"/>, along its own slope.</summary>
    private Point Beside(Point centre, double tilt, int side)
    {
        double away = Length(tilt) * 1.05 * side, angle = tilt * Math.PI / 180;
        return centre + new Point(away * Math.Cos(angle), away * Math.Sin(angle));
    }
    private void Enter(Mover banner, Point centre, double tilt = 0) { banner.Show(Beside(centre, tilt, -1), Length(tilt)); banner.To(centre, Length(tilt), Time(.2), new CubicEaseOut()); }
    private void Leave(Mover banner, Point centre, double tilt = 0) => banner.To(Beside(centre, tilt, 1), Length(tilt), Time(.2), new CubicEaseIn());
    /// <summary>In from the left, a moment in the middle, and out to the right.</summary>
    private async Task Through(Mover banner, Point centre, double tilt, double stay) { Enter(banner, centre, tilt); await Wait(.2 + stay); Leave(banner, centre, tilt); await Wait(.2); }
}
