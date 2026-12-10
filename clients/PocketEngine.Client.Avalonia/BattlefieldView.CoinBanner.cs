using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The two moments of a match start, each a banner over the board that never takes input and stays across redraws until its time is up.
/// The coin flip: when a new match is dealt, a banner says who goes first, from the engine's turn order
/// (<see cref="TurnPresentation.FirstPlayerId"/>), for <see cref="CoinBannerTime"/>, so you can start placing under it.
/// The reveal: when both players are Ready and the same match leaves setup, a banner says the boards are revealed, for
/// <see cref="RevealBannerTime"/>, as both opening boards turn face up.
/// </summary>
public sealed partial class BattlefieldView
{
    /// <summary>How long the first-player banner stays up after a match is dealt.</summary>
    public static TimeSpan CoinBannerTime { get; set; } = TimeSpan.FromMilliseconds(1800);
    /// <summary>How long the reveal banner stays up when setup ends.</summary>
    public static TimeSpan RevealBannerTime { get; set; } = TimeSpan.FromMilliseconds(1200);
    private SessionId? _coinSession, _setupSeen, _revealSession;
    private long _coinUntil, _revealUntil;
    private Border? _coinBanner, _revealBanner;
    /// <summary>Whether the first-player banner is on screen.</summary>
    public bool CoinBannerShown => _coinBanner is { Parent: not null, IsVisible: true };
    /// <summary>The banner's text while it is on screen.</summary>
    public string? CoinBannerText => CoinBannerShown ? (_coinBanner!.Child as TextBlock)?.Text : null;
    /// <summary>Whether the reveal banner is on screen.</summary>
    public bool RevealBannerShown => _revealBanner is { Parent: not null, IsVisible: true };
    /// <summary>The reveal banner's text while it is on screen.</summary>
    public string? RevealBannerText => RevealBannerShown ? (_revealBanner!.Child as TextBlock)?.Text : null;

    private void AddCoinBanner(Grid root, BattlefieldPresentation model)
    {
        _coinBanner = null; _revealBanner = null;
        long now = Environment.TickCount64;
        bool live = _session?.Started == true && !model.IsReadOnly;
        if (live && model.Turn.Status == MatchStatusView.Setup)
        {
            _setupSeen = model.SessionId;
            if (_coinSession != model.SessionId)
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
        }
        else if (live && _setupSeen == model.SessionId && _revealSession != model.SessionId)
        {
            // The same match just left setup: both boards turn face up now.
            _revealSession = model.SessionId; _revealUntil = now + (long)RevealBannerTime.TotalMilliseconds;
            _coinUntil = 0; // the reveal replaces a coin banner that is still up
            var shown = model.SessionId;
            DispatcherTimer.RunOnce(() =>
            {
                if (_revealSession != shown) return;
                _revealUntil = 0;
                if (_revealBanner is { Parent: Panel panel } banner) panel.Children.Remove(banner);
                _revealBanner = null;
            }, RevealBannerTime);
        }
        if (_coinSession == model.SessionId && now < _coinUntil)
        {
            bool you = model.Turn.FirstPlayerId == model.ViewerId;
            _coinBanner = Banner(root, "coin_banner", SceneText.T(_spanish, you ? "coin-you-first" : "coin-opponent-first"));
        }
        else if (_revealSession == model.SessionId && now < _revealUntil)
            _revealBanner = Banner(root, "reveal_banner", SceneText.T(_spanish, "boards-revealed"));
    }

    private Border Banner(Grid root, string name, string caption)
    {
        var text = SceneText.Name(caption, 20 * _textScale);
        text.Foreground = ClientTheme.Brush("primaryInk");
        // Large text wraps rather than cutting the words off.
        text.TextWrapping = global::Avalonia.Media.TextWrapping.Wrap; text.TextTrimming = global::Avalonia.Media.TextTrimming.None;
        text.TextAlignment = global::Avalonia.Media.TextAlignment.Center;
        var banner = new Border { Name = name, Child = text, Background = ClientTheme.Brush("primary"), BorderBrush = ClientTheme.Brush("primaryPressed"),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(24), Padding = new Thickness(24, 12), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 120) };
        global::Avalonia.Automation.AutomationProperties.SetLiveSetting(banner, global::Avalonia.Automation.AutomationLiveSetting.Assertive);
        Grid.SetRowSpan(banner, 2);
        int overlay = _overlay != null ? root.Children.IndexOf(_overlay) : -1;
        if (overlay >= 0) root.Children.Insert(overlay, banner); else root.Children.Add(banner);
        return banner;
    }
}
