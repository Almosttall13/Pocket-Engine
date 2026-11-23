using PocketEngine.App;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private sealed class HeldArtwork : ICardArtwork
    {
        internal Queue<TaskCompletionSource<OwnedArtwork?>> Pending { get; } = new();
        public string? Credit(string key) => null;
        public Task<OwnedArtwork?> LoadAsync(string key, Size size, CancellationToken cancellation)
        {
            var completion = new TaskCompletionSource<OwnedArtwork?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending.Enqueue(completion);
            return completion.Task; // Deliberately ignores cancellation: the apply guard must still release the result.
        }
        public Task<OwnedArtwork?> LoadStatusAsync(string status, CancellationToken cancellation) => LoadAsync(status, new(2, 2), cancellation);
        public void Dispose() { }
    }

    private static void CheckPublicationArtwork()
    {
        using var views = new ViewPublicationGate();
        views.Advance(new SessionId(100), "A");
        using var source = new HeldArtwork();
        using var scoped = new ViewScopedArtwork(source, views);
        using var owner = new Control(); owner.CreateControl();
        using var bitmap = new Bitmap(20, 20);
        using var graphics = Graphics.FromImage(bitmap);
        using var tiles = new TileArtwork { Provider = scoped };
        int released = 0;
        OwnedArtwork NewImage() => new(new Bitmap(4, 4), () => released++);
        tiles.Keep(["same-key"]);
        tiles.Draw(owner, graphics, "same-key", new(0, 0, 20, 20));
        Require(source.Pending.Count == 1, "the tile load is pending");
        views.Advance(new SessionId(100), "B");
        source.Pending.Dequeue().SetResult(NewImage());
        WaitFor(() => released == 1, "old-viewer tile completion to release its image");
        tiles.Keep(["same-key"]);
        tiles.Draw(owner, graphics, "same-key", new(0, 0, 20, 20));
        Require(source.Pending.Count == 1, "the new viewer can request the same artwork key");
        int applied = 0;
        owner.Invalidated += (_, _) => applied++;
        source.Pending.Dequeue().SetResult(NewImage());
        WaitFor(() => applied > 0, "current tile completion");
        views.Advance(new SessionId(101), "B");
        tiles.Keep(["same-key"]);
        WaitFor(() => released == 2, "same-key replacement to retire prior tiles");
        using var preview = new ArtworkPreview("GenerationPreview");
        var pending = preview.ShowAsync(token => scoped.LoadAsync("preview", new(4, 4), token), isCurrent: ArtworkScope.Capture(scoped));
        views.Advance(new SessionId(101), "B"); // Replay seek can change generation without changing session/viewer.
        source.Pending.Dequeue().SetResult(NewImage());
        WaitForTask(pending, "obsolete preview completion");
        Require(preview.Image == null && released == 3, "a pre-seek preview is discarded with caller ownership released");
        var closing = preview.ShowAsync(token => scoped.LoadAsync("preview", new(4, 4), token), isCurrent: ArtworkScope.Capture(scoped));
        views.Dispose();
        source.Pending.Dequeue().SetResult(NewImage());
        WaitForTask(closing, "completion after scope disposal");
        Require(preview.Image == null && released == 4, "scope disposal rejects and releases late artwork");
        Console.WriteLine("ok - SES-20 artwork completions reject retired viewers, same-key replacements, replay generations and disposal");
    }
}
