using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.App;
using PocketEngine.Client.DeckCodes;

namespace PocketEngine.Client.Avalonia;

/// <summary>A deck from a QR code (Milestone 8 B5): the camera, where the device has one the app can use, or a picture. What is read opens in the editor.</summary>
internal sealed class DeckImportPage : Grid
{
    private readonly TableContext _table;
    private readonly Action<DeckCode> _read;
    private readonly TextBlock _status;
    private readonly List<Button> _ways = [];

    /// <param name="read">Takes the deck that was read, also when the player has left this page meanwhile. A page that is off the screen has not been left:
    /// the phone's camera and picture dialog pause the game, and answer before it is back.</param>
    public DeckImportPage(TableContext table, Action<DeckCode> read, Action back)
    {
        _table = table; _read = read;
        double scale = table.TextScale;
        Name = "deck_import";
        RowDefinitions = new RowDefinitions("Auto,*"); RowSpacing = 6;
        var title = SceneText.Name(table.T("deck-import"), 16 * scale);
        title.TextWrapping = TextWrapping.Wrap; title.TextTrimming = TextTrimming.None; title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(4, 0);
        var leave = ScreenParts.Button("deck_import_back", table.T("back"), scale);
        leave.Click += (_, _) => back();
        SetColumn(leave, 1);
        Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { title, leave } });

        bool camera = DeckCodeHost.Scan != null;
        var body = new StackPanel { Spacing = 12, Margin = new Thickness(4, 0) };
        body.Children.Add(SceneText.Prose(table.T(camera ? "deck-import-about" : "deck-import-about-picture"), 14 * scale));
        if (camera) Way("deck_scan", "deck-scan", primary: true, ScanAsync);
        Way("deck_picture", "deck-picture", primary: !camera, OpenAsync);
        _status = SceneText.Prose("", 14 * scale); _status.Name = "deck_import_status"; _status.IsVisible = false;
        body.Children.Add(_status);
        var list = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SetRow(list, 1); Children.Add(list);

        void Way(string name, string key, bool primary, Func<Task> run)
        {
            var button = ScreenParts.Button(name, table.T(key), scale, primary);
            button.MinHeight = 52; button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Click += async (_, _) =>
            {
                // One at a time: a second press while the camera or a dialog opens would open it twice.
                _ways.ForEach(b => b.IsEnabled = false);
                Say("");
                try { await run(); }
                catch (InvalidDataException error) { Console.WriteLine(error.Message); Say(table.T("deck-picture-too-large")); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or OutOfMemoryException) { Console.WriteLine("The picture could not be opened: " + error.GetType().Name); Say(table.T("deck-code-failed")); }
                catch (Exception error) { ClientErrors.Report("deck code", error); Say(table.T("deck-code-failed")); }
                finally { _ways.ForEach(b => b.IsEnabled = true); }
            };
            _ways.Add(button); body.Children.Add(button);
        }
    }

    public string Status => _status.Text ?? "";

    private async Task ScanAsync()
    {
        var scan = await DeckCodeHost.Scan!(new(_table.T("deck-scan"), _table.T("deck-scan-hint"), _table.T("deck-code-other"), _table.T("back")));
        if (scan.Failure != DeckCodeScanFailure.None) Say(_table.T(scan.Failure == DeckCodeScanFailure.NotAllowed ? "deck-scan-not-allowed" : "deck-scan-no-camera"));
        else if (scan.Text != null) Take(scan.Text);
    }

    private async Task OpenAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } window) return;
        await using var picture = await DeckCodeHost.OpenPicture(window, _table.T("deck-picture"));
        if (picture == null) return;
        Say(_table.T("deck-code-reading"));
        string? text = await DeckCodeHost.ReadAsync(picture);
        if (text == null) Say(_table.T("deck-code-none")); else Take(text);
    }

    private void Take(string text)
    {
        if (DeckCode.Parse(text) is { } code) _read(code); else Say(_table.T("deck-code-other"));
    }

    private void Say(string text) { _status.Text = text; _status.IsVisible = text.Length > 0; }
}

/// <summary>A finished deck as a QR code, to be scanned from this screen or saved as a picture.</summary>
internal sealed class DeckCodePage : Grid
{
    // 976 pixels a side: large enough for any chat app to shrink.
    private const int PictureScale = 16;

    public DeckCodePage(TableContext table, DeckOption deck, DeckCode code, Action back)
    {
        double scale = table.TextScale;
        Name = "deck_code"; Code = code;
        RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"); RowSpacing = 8;
        var name = SceneText.Name(deck.DisplayName, 16 * scale);
        name.Name = "deck_name"; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(4, 0); ToolTip.SetTip(name, deck.DisplayName);
        var leave = ScreenParts.Button("deck_code_back", table.T("back"), scale);
        leave.Click += (_, _) => back();
        SetColumn(leave, 1);
        Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { name, leave } });

        var modules = DeckCodeWriter.Modules(code.ToText());
        var image = new DeckCodePicture(modules) { Name = "deck_code_picture", MaxWidth = 560, MaxHeight = 560 };
        global::Avalonia.Automation.AutomationProperties.SetName(image, table.T("deck-share"));
        SetRow(image, 1); Children.Add(image);

        var note = SceneText.Prose(table.T("deck-code-about"), 14 * scale); note.Name = "deck_code_status"; note.Margin = new Thickness(4, 0); note.TextAlignment = TextAlignment.Center;
        SetRow(note, 2); Children.Add(note);
        var save = ScreenParts.Button("deck_code_save", table.T("deck-code-save"), scale, primary: true);
        save.MinHeight = 52; save.HorizontalAlignment = HorizontalAlignment.Stretch;
        save.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } window) return;
            save.IsEnabled = false;
            try
            {
                await using var file = await DeckCodeHost.SavePicture(window, table.T("deck-code-save"), FileName(deck.DisplayName));
                if (file == null) return;
                await file.WriteAsync(DeckCodeWriter.Png(modules, PictureScale));
                note.Text = table.T("deck-code-saved");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
            { Console.WriteLine("The deck code was not saved: " + error.GetType().Name); note.Text = table.T("deck-code-not-saved"); }
            finally { save.IsEnabled = true; }
        };
        SetRow(save, 3); Children.Add(save);
    }

    public DeckCode Code { get; }

    /// <summary>The deck's name as a file's name on every platform.</summary>
    private static string FileName(string name)
    {
        string plain = new([.. name.Select(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c, StringComparison.Ordinal) ? ' ' : c)]);
        plain = string.Join(' ', plain.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');
        return (plain.Length == 0 ? "deck" : plain) + ".png";
    }
}

/// <summary>A code drawn as shapes, black on white with its quiet zone, as large as its room allows.</summary>
internal sealed class DeckCodePicture(bool[,] modules) : Control
{
    private readonly int _side = modules.GetLength(0) + 2 * DeckCodeWriter.QuietZone;

    protected override Size MeasureOverride(Size available)
    {
        double side = Math.Min(available.Width, available.Height);
        return double.IsFinite(side) ? new(side, side) : new(_side, _side);
    }

    public override void Render(DrawingContext context)
    {
        double side = Math.Min(Bounds.Width, Bounds.Height), left = (Bounds.Width - side) / 2, top = (Bounds.Height - side) / 2;
        context.FillRectangle(Brushes.White, new Rect(left, top, side, side));
        // Edges on whole screen pixels, so that no light line shows between two dark modules.
        double pixels = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        double At(double start, int module) => Math.Round((start + (module + DeckCodeWriter.QuietZone) * side / _side) * pixels) / pixels;
        for (int y = 0; y < modules.GetLength(0); y++)
            for (int x = 0; x < modules.GetLength(1); x++)
            {
                if (!modules[y, x]) continue;
                int first = x;
                while (x + 1 < modules.GetLength(1) && modules[y, x + 1]) x++;
                context.FillRectangle(Brushes.Black, new Rect(new Point(At(left, first), At(top, y)), new Point(At(left, x + 1), At(top, y + 1))));
            }
    }
}
