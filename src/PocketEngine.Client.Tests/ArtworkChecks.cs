using System.Text.Json;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckShippedArtwork(CardDatabase cards)
    {
        string root = Path.Combine("data", "images");
        string manifestPath = Path.Combine(root, "artwork.json");
        if (!File.Exists(manifestPath)) return; // The client supports installs without the optional art pack.
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        using var artwork = new LocalCardArtwork(root);
        var keys = cards.All().Select(card => card.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var card in manifest.RootElement.EnumerateObject())
        {
            Require(keys.Contains(card.Name), $"the art manifest references a released card: {card.Name}");
            string artist = card.Value.GetProperty("artist").GetString()!;
            string source = card.Value.GetProperty("sourceUrl").GetString()!;
            Require(!string.IsNullOrWhiteSpace(artist) && Uri.TryCreate(source, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps && artwork.Credit(card.Name) == $"Illustration by {artist}",
                $"the art provider preserves the manifest credit and attribution for {card.Name}");
            foreach (var variant in card.Value.GetProperty("images").EnumerateObject())
            {
                // Art files are optional: PNG masters may be absent from a checkout and never enter the shipped build,
                // and a missing file draws the placeholder. clients/tools/Test-Artwork.ps1 checks the shipped WebP set; here, every file
                // that is present must decode.
                string path = Path.Combine(root, variant.Value.GetString()!);
                if (!File.Exists(path)) continue;
                if (variant.Name == "png")
                {
                    using var image = Image.FromFile(path);
                    Require(image.Width > 0 && image.Height > 0, $"the Windows client can decode the art for {card.Name}");
                }
            }
        }
    }

    private static void CheckArtwork(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        string root = Path.Combine(Path.GetTempPath(), $"pocket-engine-artwork-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "png"));
        Directory.CreateDirectory(Path.Combine(root, "png", "c1"));
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        try
        {
            using (var image = new Bitmap(200, 280))
            {
                image.Save(Path.Combine(root, "png", "combee.png"), System.Drawing.Imaging.ImageFormat.Png);
                image.Save(Path.Combine(root, "png", "c1", "combee.png"), System.Drawing.Imaging.ImageFormat.Png);
                image.Save(Path.Combine(root, "outside.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            using (var fallback = new Bitmap(200, 100))
                fallback.Save(Path.Combine(root, "assets", "asset-missing.png"), System.Drawing.Imaging.ImageFormat.Png);
            File.WriteAllText(Path.Combine(root, "png", "bad.png"), "not a PNG");
            var entries = new Dictionary<string, object>
            {
                ["A2:A2-017"] = new { images = new { png = "png/combee.png" }, credit = "Illustration by Yukiko Baba" },
                ["nested"] = new { images = new { png = "png/c1/combee.png" }, credit = "Nested credit" },
                ["bad"] = new { images = new { png = "png/bad.png" } },
            };
            string[] unsafePaths = ["png/../outside.png", "png/c1/../../outside.png", "png/.. /outside.png",
                "png/c1//combee.png", "png/c1\\combee.png", "C:/outside.png", "/png/combee.png", "png/combee.png:stream"];
            for (int i = 0; i < unsafePaths.Length; i++)
                entries["unsafe" + i] = new { images = new { png = unsafePaths[i] }, credit = "Rejected credit" };
            File.WriteAllText(Path.Combine(root, "artwork.json"), JsonSerializer.Serialize(entries));
            using var artwork = new LocalCardArtwork(root);
            Require(artwork.Credit("nested") == "Nested credit", "safe set folders retain artwork attribution");
            var nestedLoad = artwork.LoadAsync("nested", new Size(40, 56), CancellationToken.None);
            WaitForTask(nestedLoad, "loading artwork from a set folder");
            using (var nested = nestedLoad.Result)
                Require(nested?.Size == new Size(40, 56), "safe set-folder art decodes instead of using the fallback");
            for (int i = 0; i < unsafePaths.Length; i++)
                Require(artwork.Credit("unsafe" + i) == null, "unsafe artwork path is rejected: " + unsafePaths[i]);
            RunWindow(cards, rules, decks, form =>
            {
                OpenBattlefield(form);
                Find<CheckBox>(form, "ShowInspector").Checked = true;
                var hand = Find<HandControl>(form, "Hand");
                hand.SelectedItem = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == "Combee");
                var preview = Find<PictureBox>(form, "CardArtworkPreview");
                WaitFor(() => preview.Image != null, "Combee's preview");
                Require(preview.Image!.Size == new Size(96, 134), "the preview preserves the card's proportions");
                Require(Find<Label>(form, "ArtworkCredit").Text == "Illustration by Yukiko Baba", "inspection shows the manifest credit");
                Require(hand.MultiColumn && hand.DrawMode == DrawMode.OwnerDrawFixed
                    && Find<BoardCardList>(form, "PlayerBoardActive").DrawMode == DrawMode.OwnerDrawFixed
                    && Find<BoardCardList>(form, "PlayerBoardBench").MultiColumn,
                    "the live hand, Active, and Bench show artwork tiles");
                Require(Find<Label>(form, "SaveAvailability").Text.Contains("Save available"), "the decision is marked saveable");
                CheckFullArtwork(form, new Size(200, 280));
                foreach (string key in new[] { "bad", "unknown", "unsafe0" })
                {
                    var load = artwork.LoadAsync(key, new Size(40, 56), CancellationToken.None);
                    WaitForTask(load, "loading the fallback card frame");
                    using var fallback = load.Result;
                    Require(fallback?.Size == new Size(40, 20), "missing or malformed art uses the fallback frame");
                }
            }, artwork: artwork);
            using var unavailable = new LocalCardArtwork(Path.Combine(root, "uninstalled"));
            var missing = unavailable.LoadAsync("A2:A2-017", new Size(40, 56), CancellationToken.None);
            WaitForTask(missing, "an optional artwork library to be skipped");
            using var missingImage = missing.Result;
            Require(missingImage == null, "a missing artwork directory leaves the text fallback available");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void CheckFullArtwork(MatchForm form, Size? expectedSize, Action<Form>? inspectDialog = null)
    {
        Find<CheckBox>(form, "ShowInspector").Checked = true;
        Exception? failure = null;
        bool shown = false;
        using var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += (_, _) =>
        {
            var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(window => window.Name == "CardArtworkWindow");
            if (dialog == null) return;
            timer.Stop();
            try
            {
                var full = Find<PictureBox>(dialog, "FullCardArtwork");
                WaitFor(() => full.Image != null, "the enlarged card art");
                if (expectedSize is { } size)
                    Require(full.Image!.Size == size, "the full art view retains the source resolution");
                inspectDialog?.Invoke(dialog);
                shown = true;
            }
            catch (Exception error) { failure = error; }
            finally { dialog.Close(); }
        };
        timer.Start();
        Find<Button>(form, "EnlargeCardArtwork").PerformClick();
        if (failure != null) throw new InvalidOperationException("Full card inspection failed.", failure);
        Require(shown, "the full card window opened");
    }

    private static void CheckResponsivePresentation(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        using var artwork = new DelayedPreview();
        var controller = new MatchController(cards, rules, () => WorkflowSeed);
        RunWindow(cards, rules, decks, form =>
        {
            OpenBattlefield(form);
            Find<CheckBox>(form, "ShowInspector").Checked = true;
            var hand = Find<HandControl>(form, "Hand");
            var first = hand.Items.Cast<CardRow>().First();
            var second = hand.Items.Cast<CardRow>().First(row => row.Card!.ArtworkKey != first.Card!.ArtworkKey);
            hand.SelectedItem = first;
            Require(artwork.Pending, "the first preview is waiting");
            hand.SelectedItem = second;
            var preview = Find<PictureBox>(form, "CardArtworkPreview");
            Require(artwork.FirstToken.IsCancellationRequested && preview.Image?.Size == new Size(30, 20),
                "selecting another card cancels the old request and displays the new card");
            artwork.Release();
            WaitFor(() => !artwork.Pending, "the obsolete request to complete");
            Application.DoEvents();
            Require(preview.Image?.Size == new Size(30, 20), "a late image cannot replace the latest selection");

            var update = controller.Presentation!;
            using var cues = new MatchCues(artwork);
            var cueText = Find<Label>(cues, "MatchCue");
            cues.ShowMatch(update, animate: true);
            Require(cueText.Text.Length > 0, "the transition displays a cosmetic cue");
            var endTurn = Find<Button>(form, "EndTurn");
            Require(endTurn.Enabled, "a cosmetic cue does not block a legal response");
            Find<CheckBox>(form, "ReduceMotion").Checked = true;
            cues.ShowMatch(update, animate: false);
            Require(cueText.Text.Length == 0, "reduced motion clears the active cue");
            endTurn.PerformClick();
            WaitFor(() => !controller.Busy && ContainsRow(Find<ListBox>(form, "History"), "Player 1 ended their turn"),
                "the legal action to reach the session with reduced motion");
            Require(Find<Label>(form, "MatchCue").Text.Length == 0, "the live window stays quiet under reduced motion");
        }, controller: controller, artwork: artwork);
    }

    private sealed class DelayedPreview : ICardArtwork
    {
        private readonly TaskCompletionSource<OwnedArtwork?> _first = new();
        private bool _started;
        public bool Pending => _started && !_first.Task.IsCompleted;
        public CancellationToken FirstToken { get; private set; }

        public string? Credit(string artworkKey) => null;
        public Task<OwnedArtwork?> LoadStatusAsync(string status, CancellationToken cancellation) => Task.FromResult<OwnedArtwork?>(null);

        public Task<OwnedArtwork?> LoadAsync(string artworkKey, Size bounds, CancellationToken cancellation)
        {
            if (bounds != new Size(96, 136)) return Task.FromResult<OwnedArtwork?>(null);
            if (_started) return Task.FromResult<OwnedArtwork?>(new OwnedArtwork(new Bitmap(30, 20)));
            _started = true;
            FirstToken = cancellation;
            return _first.Task;
        }

        public void Release()
        {
            if (!Pending) return;
            var obsolete = new OwnedArtwork(new Bitmap(12, 8));
            if (!_first.TrySetResult(obsolete)) obsolete.Dispose();
        }

        public void Dispose() => Release();
    }
}
