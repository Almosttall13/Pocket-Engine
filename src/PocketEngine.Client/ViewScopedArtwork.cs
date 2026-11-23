using PocketEngine.App;

namespace PocketEngine.Client;

/// <summary>Borrows the process provider while binding completion checks to one form's viewer lifetime.</summary>
internal sealed class ViewScopedArtwork(ICardArtwork inner, ViewPublicationGate views) : ICardArtwork
{
    public ViewScope? Scope => views.Current;
    public bool IsCurrent(ViewScope? scope) => scope is { } value && views.IsCurrent(value);
    public string? Credit(string key) => inner.Credit(key);
    public Task<OwnedArtwork?> LoadAsync(string key, Size bounds, CancellationToken token) => inner.LoadAsync(key, bounds, token);
    public Task<OwnedArtwork?> LoadStatusAsync(string status, CancellationToken token) => inner.LoadStatusAsync(status, token);
    public void Dispose() { } // The composition root owns inner.
}

internal static class ArtworkScope
{
    internal static Func<bool> Capture(ICardArtwork? provider)
    {
        var scope = provider?.Scope;
        return () => provider?.IsCurrent(scope) ?? true;
    }
}
