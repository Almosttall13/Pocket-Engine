using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.DeckCodes;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Deck codes in the app (Milestone 8 B5): every built-in deck is drawn as a code, saved as a picture and read again; a deck is read from a picture and from the camera (a
/// stand-in here), opens in the editor and is saved when it is left; and what cannot be read says why. In English at 1x and in Spanish at 1.5x on a 360 x 640 phone, and on
/// a wide window without a camera.
/// </summary>
public static class DeckCodeScreenChecks
{
    // The first says which Energy it has, the second leaves that out.
    private const string WithEnergy = "lugia-ex.jpg", WithoutEnergy = "venusaur-ex-exeggutor-ex.jpg";

    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        int decks = RoundTrips(scenes);
        var (scan, open, save) = (DeckCodeHost.Scan, DeckCodeHost.OpenPicture, DeckCodeHost.SavePicture);
        try
        {
            Check(scenes, spanish: false, scale: 1, 360, 640, camera: true, "deck-codes-en-360x640");
            Check(scenes, spanish: true, scale: 1.5, 360, 640, camera: true, "deck-codes-es-150-360x640");
            Check(scenes, spanish: false, scale: 1, 1366, 768, camera: false, "deck-codes-1366x768");
        }
        finally { (DeckCodeHost.Scan, DeckCodeHost.OpenPicture, DeckCodeHost.SavePicture) = (scan, open, save); }
        Console.WriteLine($"Deck codes in the app (M8 B5): {decks} built-in decks survive being shown and read again, at full size and shrunk; a deck is read from a picture and from the camera, edited and saved; a code that is no deck, a picture without one and a refused camera say so (EN 1x, ES 1.5x, desktop).");
    }

    private static int RoundTrips(PreparedScenes scenes)
    {
        var codes = SceneResources.DeckCodes(scenes.Catalog!);
        int decks = 0;
        foreach (var deck in scenes.Catalog!.Decks)
        {
            string text = codes.Write(scenes.Catalog.ContentsOf(deck.Id)!)?.ToText() ?? throw new InvalidOperationException(deck.Id + " has no code.");
            var modules = DeckCodeWriter.Modules(text);
            Require(modules.GetLength(0) == 53, deck.Id + "'s code is not of the game's size.");
            // Saved at 16 pixels a module, and as a chat app would shrink it.
            foreach (int scale in (int[])[16, 4])
            {
                using var file = new MemoryStream(DeckCodeWriter.Png(modules, scale));
                Require(DeckCodeHost.ReadAsync(file).GetAwaiter().GetResult() == text, $"{deck.Id}'s code does not read at {scale} pixels a module.");
            }
            decks++;
        }
        return decks;
    }

    private static void Check(PreparedScenes scenes, bool spanish, double scale, double width, double height, bool camera, string capture)
    {
        var session = new ClientSession(scenes.Catalog!, nextSeed: () => 900) { DeckFiles = SavedDeckFiles.InMemory() };
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        var host = new Window { Width = width, Height = height, Content = view }; host.Show(); Pump();
        Until(() => view.Stage?.MenuButton != null);
        string T(string key) => SceneText.T(spanish, key);
        DeckCodeScan next = new(null); string? late = null;
        DeckCodeHost.Scan = camera ? texts => { Require(texts.Hint == T("deck-scan-hint"), "The camera is not told what to say."); return Away(next); } : null;
        Func<Stream?> file = () => null;
        DeckCodeHost.OpenPicture = (_, _) => { var picture = file(); return camera ? Away(picture) : Task.FromResult(picture); };

        Tap("menu"); Until(() => Named<Button>("menu_decks") != null); Tap("menu_decks");
        Until(() => Named<Button>("deck_from_code") != null);
        var screen = view.Decks!;
        Save(host, capture + "-list");
        Tap("deck_from_code");
        var page = screen.Importing!;
        Require((Named<Button>("deck_scan") != null) == camera, "The camera is offered without one, or not offered.");
        Save(host, capture + "-import");

        // Nothing chosen, no picture, no code, and a code that is no deck.
        Tap("deck_picture"); Require(page.Status.Length == 0 && screen.Importing == page, "A dialog that was closed says something.");
        Picture(() => new MemoryStream("junk"u8.ToArray()), "deck-code-none");
        Picture(() => Drawn("https://example.com"), "deck-code-other");
        Picture(() => new MemoryStream(DeckCodeChecks.Png(30_000, 30_000)), "deck-picture-too-large");
        Save(host, capture + "-too-large");
        Picture(() => throw new IOException("the check's own failure"), "deck-code-failed");
        if (camera)
        {
            next = new(null, DeckCodeScanFailure.NotAllowed); Tap("deck_scan"); Require(page.Status == T("deck-scan-not-allowed"), "A refused camera does not say so.");
            Save(host, capture + "-refused");
            next = new(null, DeckCodeScanFailure.NoCamera); Tap("deck_scan"); Require(page.Status == T("deck-scan-no-camera"), "A camera that fails does not say so.");
            next = new(null); Tap("deck_scan"); Require(page.Status.Length == 0 && screen.Importing == page, "Coming back from the camera says something.");
        }
        Back(); Require(screen.Importing == null && view.Decks == screen, "Back from the code did not return to the decks.");

        // A picture of a deck whose Energy is not in the code: it opens on Details, unsaved, and asks for it.
        Tap("deck_from_code");
        file = () => File.OpenRead(Sample(WithoutEnergy)); Tap("deck_picture");
        Until(() => screen.Editing != null);
        var editor = screen.Editing!;
        Require(editor.DetailsShown && editor.Deck.Count == 20 && editor.Status.Contains(T("deck-no-energy"), StringComparison.Ordinal) && !session.Decks.Any(d => d.IsSaved), "A deck without Energy does not ask for it, or is saved before it is seen.");
        Require(Named<Button>("deck_share") is { IsEnabled: false }, "An unfinished deck can be shown as a code.");
        Save(host, capture + "-energy");
        Tap("deck_energy_grass");
        Require(session.Decks.Single(d => d.IsSaved).IsPlayableUnder(session.DefaultRulesetId) && Named<Button>("deck_share") is { IsEnabled: true }, "The deck with its Energy is not finished.");
        string id = session.Decks.Single(d => d.IsSaved).Id;
        // The app may not come back from the background: a name being typed is kept when it goes there.
        string given = editor.Deck.Contents.Name; var typed = Named<TextBox>("deck_rename")!;
        typed.Text = "Kept"; PocketEngine.Client.Avalonia.App.SetSurfaceActive(false);
        Require(session.Decks.Single(d => d.IsSaved).DisplayName == "Kept", "A name being typed is lost when the app goes to the background.");
        PocketEngine.Client.Avalonia.App.SetSurfaceActive(true); Pump(); typed.Text = given; PocketEngine.Client.Avalonia.App.SetSurfaceActive(false); PocketEngine.Client.Avalonia.App.SetSurfaceActive(true); Pump();
        Require(session.Decks.Single(d => d.IsSaved).DisplayName == given && screen.Editing == editor, "The editor did not stay open over the background.");

        // Shown as a code, and saved as a picture that reads as the same deck.
        Bring("deck_share"); Tap("deck_share");
        var shared = screen.Sharing!;
        Until(() => Named<DeckCodePicture>("deck_code_picture") is { Bounds.Width: > 0 });
        Save(host, capture + "-share");
        // As another device's camera would see this screen.
        using (var frame = host.CaptureRenderedFrame()!)
        {
            var (gray, w, h) = DeckCodeHost.Gray(frame);
            Require(DeckCodeReader.Read(gray, w, h).Text == shared.Code.ToText(), "The code on the screen does not read.");
        }
        byte[]? written = null; string? suggested = null;
        DeckCodeHost.SavePicture = (_, _, name) => { suggested = name; return Task.FromResult<Stream?>(new Kept(bytes => written = bytes)); };
        Tap("deck_code_save"); Until(() => written != null); Pump();
        Require(DeckCodeHost.ReadAsync(new MemoryStream(written!)).GetAwaiter().GetResult() == shared.Code.ToText() && Named<TextBlock>("deck_code_status")!.Text == T("deck-code-saved"), "The saved picture does not read as the deck, or nothing says it was saved.");
        File.WriteAllBytes("artifacts/" + capture + "-saved.png", written!);
        Require(suggested == T("deck-code-name") + ".png", "The picture is not named after the deck: " + suggested);
        DeckCodeHost.SavePicture = (_, _, _) => throw new UnauthorizedAccessException("the check's own failure");
        Tap("deck_code_save"); Require(Named<TextBlock>("deck_code_status")!.Text == T("deck-code-not-saved"), "A picture that could not be saved does not say so.");
        Back(); Require(screen.Editing?.Deck.Id == id && screen.Editing.DetailsShown, "Back from the code did not return to its deck.");
        Tap("deck_done");

        // A deck that is complete opens on its cards. Leaving saves it unchanged; the question to delete it is there before that.
        Tap("deck_from_code");
        if (camera)
        {
            using var picture = File.OpenRead(Sample(WithEnergy));
            next = new(DeckCodeHost.ReadAsync(picture).GetAwaiter().GetResult());
            Tap("deck_scan");
        }
        else { file = () => File.OpenRead(Sample(WithEnergy)); Tap("deck_picture"); }
        Until(() => screen.Editing != null);
        editor = screen.Editing!;
        Require(!editor.DetailsShown && editor.Deck.Problems.IsEmpty && session.Decks.Count(d => d.IsSaved) == 1, "A finished deck does not open on its cards, or is saved before it is seen.");
        Require(editor.Deck.Contents.Name != T("deck-code-name") && editor.Deck.Contents.Name.StartsWith(T("deck-code-name"), StringComparison.Ordinal), "Two scanned decks have one name.");
        Until(() => editor.Strip.Cards.Count > 0);
        Save(host, capture + "-scanned");
        Back(); Require(session.Decks.Count(d => d.IsSaved) == 2 && screen.Editing == null, "A scanned deck was lost on the way back to the list.");
        // And one that is not kept.
        Tap("deck_from_code"); file = () => File.OpenRead(Sample(WithEnergy)); Tap("deck_picture"); Until(() => screen.Editing != null && Named<Button>("deck_details") is { IsArrangeValid: true, Bounds.Width: > 0 }); Pump();
        Tap("deck_details"); Bring("deck_delete"); Tap("deck_delete"); Tap("deck_delete_confirm");
        Require(session.Decks.Count(d => d.IsSaved) == 2 && screen.Editing == null, "A scanned deck cannot be left out.");

        // A new deck that was never changed is still not saved, and a built-in deck has a code too.
        Tap("deck_new"); Back(); Back(); Require(session.Decks.Count(d => d.IsSaved) == 2, "An empty new deck was saved.");
        Bring("deck_row_honey-gather"); Tap("deck_row_honey-gather"); Tap("deck_share");
        Require(screen.Sharing != null, "A built-in deck has no code."); Back();
        Require(screen.Viewing != null, "Back from the code did not return to the built-in deck.");
        Require(late == null, late!);
        host.Close(); Pump();
        var closing = session.CloseAsync(); Until(() => closing.IsCompleted); closing.GetAwaiter().GetResult();

        // On a phone the camera and the picture dialog are screens of their own: the game is paused behind them, and hears the answer before it is back. The decks stay as they are.
        async Task<TAnswer> Away<TAnswer>(TAnswer answer)
        {
            var page0 = view.Decks!.Importing;
            PocketEngine.Client.Avalonia.App.SetSurfaceActive(false);
            Require(view.Decks!.IsAttachedToVisualTree() && page0 == view.Decks.Importing, "The decks are taken down behind the camera.");
            // Without a surface the phone's window is one pixel, and it can still be when the answer comes and the game is back.
            string TextHeights() => string.Join(" ", view.Decks!.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Bounds.Height.ToString("0")));
            string before = TextHeights();
            view.Width = view.Height = .5; host.UpdateLayout();
            Require(TextHeights() == before, "The decks are laid out for a window of one pixel.");
            await Task.Yield();
            Dispatcher.UIThread.Post(() => PocketEngine.Client.Avalonia.App.SetSurfaceActive(true), DispatcherPriority.Background);
            Dispatcher.UIThread.Post(() =>
            {
                host.UpdateLayout();
                // What was opened meanwhile is laid out for the screen as well.
                before = TextHeights();
                view.Width = view.Height = double.NaN; host.UpdateLayout();
                if (TextHeights() != before) late = "A page that was opened without a surface is not laid out for the screen: " + before + " became " + TextHeights();
            }, DispatcherPriority.Background);
            return answer;
        }
        void Picture(Func<Stream?> opened, string says)
        {
            file = opened; Tap("deck_picture");
            Until(() => page.Status.Length > 0 && page.Status != T("deck-code-reading"));
            Require(page.Status == T(says), "The picture's answer is '" + page.Status + "', not " + says + ".");
        }
        void Bring(string name) { Named<Button>(name)!.BringIntoView(); Pump(); Pump(); }
        void Back() { host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(); Pump(); }
        void Tap(string name)
        {
            var control = name == "menu" ? view.Stage!.MenuButton! : Named<Button>(name) ?? throw new InvalidOperationException("There is no " + name + ".");
            Until(() => control.IsEffectivelyEnabled);
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            var finger = host.TouchBegin(point); host.TouchEnd(finger, point); finger.Dispose();
            Pump(); Pump();
        }
        T? Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
    }

    private static MemoryStream Drawn(string text) => new(DeckCodeWriter.Png(DeckCodeWriter.Modules(text), 8));

    private static string Sample(string name) => Path.Combine(DeckCodeChecks.Folder(), name);

    /// <summary>A file that hands over what was written when it is closed.</summary>
    private sealed class Kept(Action<byte[]> closed) : MemoryStream
    {
        protected override void Dispose(bool disposing) { if (disposing) closed(ToArray()); base.Dispose(disposing); }
    }

    private static void Save(Window host, string name)
    {
        Pump();
        using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
        frame.Save("artifacts/" + name + ".png", PngBitmapEncoderOptions.Default);
    }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("The deck code check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
