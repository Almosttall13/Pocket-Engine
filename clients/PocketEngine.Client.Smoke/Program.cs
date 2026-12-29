using System.Text;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;
using ClientApplication = PocketEngine.Client.Avalonia.App;

AppBuilder.Configure<ClientApplication>().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
// App installs the client's error handlers (LIF-4), which keep a UI-thread failure from ending the app. Here an unexpected one must
// still fail the run where it happens, so only the failures the contract checks inject are left to those handlers.
Dispatcher.UIThread.UnhandledExceptionFilter += (_, e) =>
{
    if (!e.Exception.ToString().Contains(PocketEngine.Client.Smoke.ContractChecks.Marker, StringComparison.Ordinal)) e.RequestCatch = false;
};
// Only the motion checks look at cards on their way; everywhere else a published board is on screen at once.
ClientHost.Process.MotionPace = 0;
// With no local font folder every role uses its bundled stand-in; a local folder may supply Gill Sans Nova and Futura instead.
bool localFonts = ClientFonts.LocalFolder != null;
Check("names", ClientFonts.Names, ClientFonts.NamesWeight, localFonts ? "" : "Inter", "Pokémon Energía Habilidad ñ é");
Check("prose", ClientFonts.Prose, ClientFonts.ProseWeight, localFonts ? "" : "Inter", "Roba una carta. Durante tu próximo turno, este Pokémon hace más daño.");
Check("numbers", ClientFonts.Numbers, ClientFonts.NumbersWeight, localFonts ? "" : "Jost", "0123456789 +−×%");
var window = new Window { Width = 360, Height = 640, Content = ClientApplication.CreateBootstrapView() };
window.Show();
Dispatcher.UIThread.RunJobs();
AvaloniaHeadlessPlatform.ForceRenderTimerTick();
using (var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No headless rendered frame."))
{
    Directory.CreateDirectory("artifacts");
    frame.Save("artifacts/bootstrap-fonts.png", Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
}
window.Close();
Console.WriteLine("Three exact bundled font roles resolve in headless Avalonia/Skia and cover the required Latin/numeric samples.");

// The galleries draw the prepared turn's preview; the start screen's own empty table is checked in StartScreenChecks.
var scenes = SceneResources.LoadFreshAsync(SceneResources.DefaultScenario).GetAwaiter().GetResult();
if (args.Contains("--resource-workloads-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.ResourceWorkloadChecks.Run(); return; }
if (args.Contains("--deck-codes-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.DeckCodeChecks.Run(); return; }
if (args.Contains("--deck-code-screens-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.DeckCodeScreenChecks.Run(scenes); return; }
if (args.Contains("--motion-trial-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.MotionTrialChecks.Run(); return; }
if (args.Contains("--scroll-trial-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.MotionTrialChecks.RunScroll(); return; }
if (args.Contains("--motion-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.MotionChecks.Run(scenes, args); return; }
if (args.Contains("--gestures-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.GestureChecks.Run(scenes); return; }
if (args.Contains("--moments-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.MomentChecks.Run(scenes); return; }
if (args.Contains("--playable-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.PlayableChecks.Run(scenes); return; }
if (args.Contains("--resources-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.ResourceChecks.Run(scenes); return; }
if (args.Contains("--choices-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.ChoiceChecks.Run(scenes); return; }
if (args.Contains("--reveals-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.RevealChecks.Run(scenes); return; }
if (args.Contains("--new-match-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.NewMatchChecks.Run(scenes); return; }
if (args.Contains("--card-browser-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.CardBrowserChecks.Run(scenes); return; }
if (args.Contains("--retreat-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.RetreatChecks.Run(scenes); return; }
if (args.Contains("--setup-table-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.SetupTableChecks.Run(); return; }
if (args.Contains("--decks-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.DeckChecks.Run(scenes); return; }
if (args.Contains("--match-flow-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.MatchFlowChecks.Run(scenes); return; }
if (args.Contains("--stopped-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.StoppedChecks.Run(scenes); return; }
if (args.Contains("--shared-table-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.SharedTableChecks.Run(scenes); return; }
if (args.Contains("--nearby-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.NearbyChecks.Run(scenes); return; }
if (args.Contains("--interactions-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.InteractionChecks.Run(scenes); return; }
if (args.Contains("--reconciliation-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.ReconciliationChecks.Run(scenes); return; }
if (args.Contains("--ledger-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.LedgerChecks.Run(scenes); return; }
if (args.Contains("--perf-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.PerfScenarioChecks.Run(scenes); return; }
if (args.Contains("--text-cache-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.TextCacheChecks.Run(); return; }
if (args.Contains("--resize-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.ResizeChecks.Run(scenes); return; }
if (args.Contains("--layout-baseline-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.LayoutBaselineChecks.Run(scenes, args); return; }
if (args.Contains("--layout-grid-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.LayoutGridChecks.Run(scenes, args); return; }
if (args.Contains("--large-text-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.LargeTextChecks.Run(scenes); return; }
if (args.Contains("--table-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.TableContractChecks.Run(); return; }
if (args.Contains("--contracts-only", StringComparer.Ordinal)) { PocketEngine.Client.Smoke.ContractChecks.Run(scenes); PocketEngine.Client.Smoke.ContractChecks.RequireNoUnexpectedFailures(); return; }
if (args.Contains("--cards-only", StringComparer.Ordinal) || args.Contains("--update-goldens", StringComparer.Ordinal))
{ PocketEngine.Client.Smoke.CardFaceChecks.Run(scenes, args.Contains("--update-goldens", StringComparer.Ordinal)); return; }
if (scenes.English.Player.EnergyZone.Preview == null || scenes.English.Opponent.EnergyZone.Preview == null)
    throw new InvalidOperationException("Both public Energy previews are required.");
if (!scenes.English.IsReadOnly || scenes.English.Hand.Cards.Any(c => c.Face == null)) throw new InvalidOperationException("Missing typed scene projection.");
var source = scenes.Artwork[scenes.English.Player.Active.Pokemon!.ArtworkKey];
using (var denied = new ArtworkCache(1024, 1024))
{
    var result = denied.RequestAsync(source, 160).GetAwaiter().GetResult();
    if (result.Kind != ArtworkResultKind.BudgetUnavailable || denied.Metrics.OwnedBytes != 0 || denied.Metrics.ReservedBytes != 0)
        throw new InvalidOperationException("Denied decode allocated or leaked pixels.");
}
var ownership = new ArtworkCache();
var pair = Task.WhenAll(ownership.RequestAsync(source, 160), ownership.RequestAsync(source, 160)).GetAwaiter().GetResult();
if (pair.Any(r => r.Lease == null) || !ReferenceEquals(pair[0].Lease!.Pixels, pair[1].Lease!.Pixels)) throw new InvalidOperationException("Raster requests did not coalesce.");
var retainedDraw = pair[0].Lease!.Retain();
ownership.Dispose(); pair[0].Lease!.Dispose(); pair[1].Lease!.Dispose();
if (ownership.Metrics.OwnedBytes == 0) throw new InvalidOperationException("Disposed art while a deferred draw retained it.");
retainedDraw.Dispose();
if (ownership.Metrics.OwnedBytes != 0 || ownership.Metrics.ReservedBytes != 0) throw new InvalidOperationException("Artwork teardown leaked ownership.");

var captures = new List<object>();
Capture("battlefield-en-360x640", scenes, false, 1, 360, 640);
Capture("battlefield-en-150-360x640", scenes, false, 1.5, 360, 640);
Capture("battlefield-en-360x780", scenes, false, 1, 360, 780);
Capture("battlefield-es-150-360x640", scenes, true, 1.5, 360, 640);
Capture("battlefield-es-150-render2", scenes, true, 1.5, 360, 640, renderScale: 2);
Capture("battlefield-wide", scenes, false, 1, 1200, 800);
Capture("menu-en-360x640", scenes, false, 1, 360, 640, menu: true);
Capture("inspection-es-150", scenes, true, 1.5, 360, 640, inspect: true);
var synthetic = Stress(scenes);
Capture("battlefield-stress-es-150", synthetic, true, 1.5, 360, 640, scrollHand: true, stress: true);
Capture("inspection-long-rows", synthetic, true, 1.5, 360, 640, inspect: true, stress: true);
var unknownCard = scenes.English.Hand.Cards[0] with { Face = null, Name = "Unknown template", Description = string.Join(" ", Enumerable.Repeat("Complete neutral details remain readable without a decorative template.", 30)) };
var unknownModel = scenes.English with { Hand = new HandPresentation([unknownCard]) };
Capture("inspection-unknown-missing-art", scenes with { English = unknownModel, Spanish = unknownModel, Artwork = ImmutableDictionary<string, ArtworkSource>.Empty }, false, 1.5, 360, 640, inspect: true, stress: true);
CheckIcons();
File.WriteAllText("artifacts/scene-evidence.json", JsonSerializer.Serialize(new { Scope = "A3 presentation gallery; live gameplay verified separately", BothPublicPreviews = true,
    ResourceAndProjectionMilliseconds = scenes.ResourceAndProjectionMilliseconds,
    CoalescedRaster = true, BudgetDenialBeforeAllocation = true, RetainedDrawSurvivesCacheDisposal = true, TeardownZero = true, Captures = captures }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine("Read-only prepared scene, both previews, raster denial/coalescing/deferred-draw ownership and gallery captures passed.");
PocketEngine.Client.Smoke.CardFaceChecks.Run(scenes, updateGoldens: false);
PocketEngine.Client.Smoke.PlayableChecks.Run(scenes);
PocketEngine.Client.Smoke.TableContractChecks.Run();
PocketEngine.Client.Smoke.GestureChecks.Run(scenes);
PocketEngine.Client.Smoke.ReconciliationChecks.Run(scenes);
PocketEngine.Client.Smoke.ChoiceChecks.Run(scenes);
PocketEngine.Client.Smoke.RevealChecks.Run(scenes);
PocketEngine.Client.Smoke.NewMatchChecks.Run(scenes);
PocketEngine.Client.Smoke.CardBrowserChecks.Run(scenes);
PocketEngine.Client.Smoke.DeckChecks.Run(scenes);
PocketEngine.Client.Smoke.SetupTableChecks.Run();
PocketEngine.Client.Smoke.RetreatChecks.Run(scenes);
PocketEngine.Client.Smoke.MatchFlowChecks.Run(scenes);
PocketEngine.Client.Smoke.StoppedChecks.Run(scenes);
PocketEngine.Client.Smoke.SharedTableChecks.Run(scenes);
PocketEngine.Client.Smoke.NearbyChecks.Run(scenes);
PocketEngine.Client.Smoke.MomentChecks.Run(scenes);
PocketEngine.Client.Smoke.InteractionChecks.Run(scenes);
PocketEngine.Client.Smoke.ResizeChecks.Run(scenes);
// The desktop build checks the moves in a job of their own, next to this one: they take as long as everything else together.
if (!args.Contains("--without-motion", StringComparer.Ordinal)) PocketEngine.Client.Smoke.MotionChecks.Run(scenes, args);
PocketEngine.Client.Smoke.LargeTextChecks.Run(scenes);
PocketEngine.Client.Smoke.ResourceChecks.Run(scenes);
PocketEngine.Client.Smoke.TextCacheChecks.Run();
PocketEngine.Client.Smoke.ResourceWorkloadChecks.Run();
PocketEngine.Client.Smoke.MotionTrialChecks.Run();
PocketEngine.Client.Smoke.MotionTrialChecks.RunScroll();
PocketEngine.Client.Smoke.DeckCodeChecks.Run();
PocketEngine.Client.Smoke.DeckCodeScreenChecks.Run(scenes);
PocketEngine.Client.Smoke.PerfScenarioChecks.Run(scenes);
PocketEngine.Client.Smoke.LedgerChecks.Run(scenes);
PocketEngine.Client.Smoke.ContractChecks.Run(scenes);
PocketEngine.Client.Smoke.ContractChecks.RequireNoUnexpectedFailures();

void Capture(string id, PreparedScenes data, bool spanish, double scale, int width, int height, bool inspect = false, bool scrollHand = false, bool stress = false, double renderScale = 1, bool menu = false)
{
    var view = new BattlefieldView(data, spanish, scale);
    var host = new Window { Width = width, Height = height, Content = view };
    host.Show(); Pump();
    host.SetRenderScaling(renderScale); Pump();
    if (view.Stage == null || view.Presentation == null) throw new InvalidOperationException("Scene failed to load.");
    var visible = view.Presentation.Hand.Cards[0];
    view.Inspect(visible with { InstanceId = "not-authorized" });
    if (view.Inspection != null) throw new InvalidOperationException("Unpublished card opened in inspection.");
    view.Inspect(visible with { Name = "FORGED DISPLAY DATA", Face = visible.Face is { } face ? face with { Name = "FORGED DISPLAY DATA" } : null });
    if (view.Inspection!.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "FORGED DISPLAY DATA"))
        throw new InvalidOperationException("Inspection trusted caller data instead of the current publication.");
    view.CloseOverlay(); Pump();
    var stage = view.Stage.LayoutSnapshot;
    var a = stage.Single(p => p.Id == view.Presentation.Player.PlayerId + ":active").Bounds;
    var b = stage.Single(p => p.Id == view.Presentation.Opponent.PlayerId + ":active").Bounds;
    if (a.Size != b.Size || Math.Abs(a.Center.X + b.Center.X - view.Stage.Bounds.Width) > .1
        || Math.Abs(a.Center.Y + b.Center.Y - view.Stage.Bounds.Height) > .1) throw new InvalidOperationException("Stage symmetry failed.");
    var slots = stage.Where(p => p.Id.Contains(":bench:", StringComparison.Ordinal) || p.Id.EndsWith(":active", StringComparison.Ordinal)).ToArray();
    for (int i = 0; i < slots.Length; i++)
        for (int j = i + 1; j < slots.Length; j++)
            if (slots[i].Bounds.Intersects(slots[j].Bounds)) throw new InvalidOperationException("Stage card collision: " + slots[i].Id + " / " + slots[j].Id);
    foreach (var slot in slots)
        foreach (var hud in stage.Where(p => p.Id.EndsWith(":energy", StringComparison.Ordinal) || p.Id.EndsWith(":deck", StringComparison.Ordinal) || p.Id.EndsWith(":discard", StringComparison.Ordinal)))
            if (slot.Bounds.Intersects(hud.Bounds)) throw new InvalidOperationException("Stage card/HUD collision in " + id + ": " + slot.Id + " " + slot.Bounds + " / " + hud.Id + " " + hud.Bounds);
    if (scrollHand && view.HandScroll is { } hand) { hand.Offset = new Vector(Math.Max(0, hand.Extent.Width - hand.Viewport.Width), 0); Pump(); }
    if (view.Stage.OpponentHand.Children.Count != Math.Min(view.Presentation.Opponent.HandCount, 40) || view.Stage.OpponentHand.Count != view.Presentation.Opponent.HandCount)
        throw new InvalidOperationException("The opponent's hand is not drawn from its public count.");
    var fanned = view.Hand!.Children.OfType<CardTile>().Select(t => t.Bounds).ToArray();
    for (int i = 1; i < fanned.Length; i++)
        if (!(fanned[i].X > fanned[i - 1].X && fanned[i].X < fanned[i - 1].Right)) throw new InvalidOperationException("Hand cards are not fanned left to right with overlap.");
    if (fanned.Any(b => b.Height <= b.Width)) throw new InvalidOperationException("Hand cards are not portrait.");
    var tiles = view.GetVisualDescendants().OfType<CardTile>().ToArray();
    foreach (var tile in tiles.Where(t => t.Artwork.IsInViewport && data.Artwork.ContainsKey(t.Card.ArtworkKey)))
        if (!tile.Artwork.HasArtwork) throw new InvalidOperationException("Registered art did not load: " + tile.Card.ArtworkKey + " / " + tile.Artwork.LastResult);
    if (scrollHand && view.Hand is { } fan)
    {
        // Every card of the crowded hand shows at least its strip inside the window, either in place or once the hand has panned.
        var last = fan.Children.OfType<CardTile>().Last();
        var strip = last.TranslatePoint(fan.VisiblePoint(last), host);
        if (strip is not { } point || point.X < 0 || point.X > width || point.Y < 0 || point.Y > height) throw new InvalidOperationException("Crowded hand's last card is unreachable.");
        if (fan.Children.Count > 1 && fan.CardStep < fan.CardSize.Width * PocketEngine.Client.Avalonia.PackagedLayout.Default.Hand.MinStrip - .01)
            throw new InvalidOperationException("Crowded hand shows less than the minimum strip of each card.");
    }
    if (inspect)
    {
        view.Inspect(view.Presentation.Hand.Cards.FirstOrDefault(c => c.Face?.Attacks.Length > 0 || c.Face?.RulesText.Length > 0) ?? view.Presentation.Hand.Cards[0]); Pump();
        var details = view.Inspection!.DetailsScroll;
        details.Offset = new Vector(0, Math.Max(0, details.Extent.Height - details.Viewport.Height)); Pump();
        if (details.Extent.Height > details.Viewport.Height && details.Offset.Y <= 0) throw new InvalidOperationException("Full rules/credit cannot be reached.");
    }
    // A player-wide effect draws its marker beside the menu, on each half that has one.
    foreach (var board in new[] { view.Presentation.Player, view.Presentation.Opponent })
        if (!board.StandingEffects.IsEmpty != stage.Any(p => p.Id == board.PlayerId + ":effects"))
            throw new InvalidOperationException("The player-wide effect marker does not follow " + board.PlayerId + "'s effects.");
    if (menu)
    {
        view.Stage.MenuButton!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); Pump();
        if (!view.GetVisualDescendants().OfType<global::Avalonia.Controls.Button>().Any(b => b.Name == "menu_concede" && !b.IsEnabled))
            throw new InvalidOperationException("The menu sheet has no disabled Concede before a match is started.");
    }
    using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("Scene has no rendered frame."))
    {
        if (frame.PixelSize.Width != (int)(width * renderScale) || frame.PixelSize.Height != (int)(height * renderScale)) throw new InvalidOperationException("Render-scale capture has incorrect physical dimensions.");
        frame.Save("artifacts/" + id + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    if (!inspect && !menu) PocketEngine.Client.Smoke.GeometryChecks.Drawn(view, id);
    var metrics = view.Artwork.Metrics;
    if (metrics.PeakBytes > 16 * 1024 * 1024) throw new InvalidOperationException("Artwork budget exceeded.");
    captures.Add(new { Id = id, Width = width, Height = height, Locale = spanish ? "es" : "en", TextScale = scale, RenderScale = renderScale,
        SyntheticPresentation = stress, Metrics = metrics, Scope = "Read-only scene capture" });
    host.Close(); Pump();
    if (view.Artwork.Metrics.OwnedBytes != 0 || view.Artwork.Metrics.ReservedBytes != 0)
        throw new InvalidOperationException("Scene close left artwork ownership: " + id);
}

void Pump()
{
    var clock = Stopwatch.StartNew();
    do { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(20); }
    while (clock.ElapsedMilliseconds < 600);
}

PreparedScenes Stress(PreparedScenes original)
{
    var basis = original.Spanish.Player.Active.Pokemon!;
    var face = basis.Face! with { Name = "Pokémon de nombre extraordinariamente largo", RulesText = string.Join(" ", Enumerable.Repeat("Durante tu próximo turno, inspecciona esta carta para leer todas sus reglas y efectos.", 12)),
        Attacks = [new("attack:long", "Nombre de ataque extraordinariamente largo para comprobar el ajuste", string.Join(" ", Enumerable.Repeat("Roba una carta y aplica el efecto descrito durante tu próximo turno.", 18)), [EnergyType.Grass, EnergyType.Colorless], 120)],
        Abilities = [new("ability:long", "Habilidad de descripción extraordinariamente larga", string.Join(" ", Enumerable.Repeat("Esta habilidad conserva todo su texto en los detalles desplazables.", 18)), [], null)], EvolutionStackCount = 3,
        Tools = [new("tool1", "Herramienta 1", "Texto"), new("tool2", "Herramienta 2", "Texto"), new("tool3", "Herramienta 3", "Texto"), new("tool4", "Herramienta 4", "Texto")] };
    CardPresentation Card(int i) => basis with { InstanceId = "gallery-" + i, Face = face, StandingEffects = ["Attack damage +10"], StatusConditions = i == 0 ? [StatusCondition.Burned, StatusCondition.Poisoned] : [] };
    var board = original.Spanish.Player with { Active = new PokemonSlotPresentation(null, Card(0)), Points = 4,
        StandingEffects = ["Los ataques de tus Pokémon hacen 10 puntos de daño más este turno", "Retirada −1 este turno"], Bench = Enumerable.Range(1, 6).Select(i => new PokemonSlotPresentation(i, Card(i))).ToImmutableArray() };
    var model = original.Spanish with { PointsToWin = 8, Player = board, Opponent = original.Spanish.Opponent with { StandingEffects = ["Daño recibido −20"] }, Hand = new HandPresentation(Enumerable.Range(10, 15).Select(Card).ToImmutableArray()) };
    return original with { English = model, Spanish = model };
}

void CheckIcons()
{
    if (SemanticIcons.EnergyGlyphs.Count != Enum.GetValues<EnergyType>().Length || SemanticIcons.ConditionFiles.Count != Enum.GetValues<StatusCondition>().Length
        || SemanticIcons.EnergyGlyphs.Values.Select(g => g.Letter).Distinct(StringComparer.Ordinal).Count() != SemanticIcons.EnergyGlyphs.Count)
        throw new InvalidOperationException("Semantic icon mapping is incomplete or ambiguous.");
    using var cache = new ArtworkCache();
    var icons = new WrapPanel { Width = 400 };
    foreach (var energy in Enum.GetValues<EnergyType>()) icons.Children.Add(SemanticIcons.Energy(energy, 56));
    foreach (var condition in Enum.GetValues<StatusCondition>()) icons.Children.Add(SemanticIcons.Condition(condition, 56, cache, () => true));
    var host = new Window { Width = 400, Height = 240, Content = icons }; host.Show(); Pump();
    if (icons.GetVisualDescendants().OfType<LeasedArtwork>().Any(icon => !icon.HasArtwork)) throw new InvalidOperationException("A condition icon failed to decode.");
    using (var frame = host.CaptureRenderedFrame()!) frame.Save("artifacts/semantic-icons.png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    host.Close(); Pump();
}

static void Check(string role, FontFamily family, FontWeight weight, string expectedFamily, string sample)
{
    if (!FontManager.Current.TryGetGlyphTypeface(new Typeface(family, FontStyle.Normal, weight), out var glyph))
        throw new InvalidOperationException("No bundled typeface for " + role);
    Console.WriteLine($"{role}: {glyph.FamilyName}");
    if (!glyph.FamilyName.Contains(expectedFamily, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Unexpected font fallback for " + role);
    if (glyph.Weight != weight || glyph.FontSimulations != FontSimulations.None)
        throw new InvalidOperationException("Unexpected font weight or synthetic style for " + role);
    foreach (var rune in sample.EnumerateRunes())
        if (!Rune.IsWhiteSpace(rune) && (!glyph.CharacterToGlyphMap.TryGetGlyph(rune.Value, out var index) || index == 0))
            throw new InvalidOperationException($"Missing U+{rune.Value:X4} in {role}");
}
