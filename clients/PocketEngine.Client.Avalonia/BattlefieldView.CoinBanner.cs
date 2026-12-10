using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The coin flip: when a new match is dealt, a banner over the board says who goes first, from the engine's turn order
/// (<see cref="TurnPresentation.FirstPlayerId"/>), for <see cref="CoinBannerTime"/>. It never takes input, so you can start placing
/// your opening board under it, and it stays across redraws until its time is up.
/// </summary>
public sealed partial class BattlefieldView
{
    /// <summary>How long the first-player banner stays up after a match is dealt.</summary>
    public static TimeSpan CoinBannerTime { get; set; } = TimeSpan.FromMilliseconds(1800);
    private SessionId? _coinSession;
    private long _coinUntil;
    private Border? _coinBanner;
    /// <summary>Whether the first-player banner is on screen.</summary>
    public bool CoinBannerShown => _coinBanner is { Parent: not null, IsVisible: true };
    /// <summary>The banner's text while it is on screen.</summary>
    public string? CoinBannerText => CoinBannerShown ? (_coinBanner!.Child as TextBlock)?.Text : null;

    private void AddCoinBanner(Grid root, BattlefieldPresentation model)
    {
        _coinBanner = null;
        long now = Environment.TickCount64;
        if (_session?.Started == true && !model.IsReadOnly && model.Turn.Status == MatchStatusView.Setup && _coinSession != model.SessionId)
        {
            _coinSession = model.SessionId; _coinUntil = now + (long)CoinBannerTime.TotalMilliseconds;
            var shown = model.SessionId;
            DispatcherTimer.RunOnce(() =>
            {
                if (_coinSession != shown) return; // a newer deal has its own banner and timer
                _coinUntil = 0;
                if (_coinBanner is { Parent: Panel panel } banner) panel.Children.Remove(banner);
                _coinBanner = null;
            }, CoinBannerTime);
        }
        if (_coinSession != model.SessionId || now >= _coinUntil) return;
        bool you = model.Turn.FirstPlayerId == model.ViewerId;
        var text = SceneText.Name(SceneText.T(_spanish, you ? "coin-you-first" : "coin-opponent-first"), 20 * _textScale);
        text.Foreground = ClientTheme.Brush("primaryInk");
        _coinBanner = new Border { Name = "coin_banner", Child = text, Background = ClientTheme.Brush("primary"), BorderBrush = ClientTheme.Brush("primaryPressed"),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(24), Padding = new Thickness(24, 12), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 120) };
        global::Avalonia.Automation.AutomationProperties.SetLiveSetting(_coinBanner, global::Avalonia.Automation.AutomationLiveSetting.Assertive);
        Grid.SetRowSpan(_coinBanner, 2);
        int overlay = _overlay != null ? root.Children.IndexOf(_overlay) : -1;
        if (overlay >= 0) root.Children.Insert(overlay, _coinBanner); else root.Children.Add(_coinBanner);
    }
}
