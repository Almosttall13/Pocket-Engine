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
/// Your first turn: when it starts (after the reveal banner, if that is still up), a banner lists what the ruleset does not let you do
/// on it (<see cref="FirstTurnRules"/>: no Energy, no attack, no draw, no evolving), for <see cref="FirstTurnBannerTime"/>. A ruleset with
/// no first-turn limits for you shows none.
/// </summary>
public sealed partial class BattlefieldView
{
    /// <summary>How long the first-player banner stays up after a match is dealt.</summary>
    public static TimeSpan CoinBannerTime { get; set; } = TimeSpan.FromMilliseconds(1800);
    /// <summary>How long the reveal banner stays up when setup ends.</summary>
    public static TimeSpan RevealBannerTime { get; set; } = TimeSpan.FromMilliseconds(1200);
    /// <summary>How long the first-turn banner stays up.</summary>
    public static TimeSpan FirstTurnBannerTime { get; set; } = TimeSpan.FromMilliseconds(2600);
    private SessionId? _coinSession, _setupSeen, _revealSession, _firstTurnSession;
    private long _coinUntil, _revealUntil, _firstTurnUntil;
    private Border? _coinBanner, _revealBanner, _firstTurnBanner;
    private Grid? _bannerRoot;
    private (string Title, string Detail)? _firstTurnText;
    private BattlefieldPresentation? _firstTurnPending;
    /// <summary>Whether the first-player banner is on screen.</summary>
    public bool CoinBannerShown => _coinBanner is { Parent: not null, IsVisible: true };
    /// <summary>The banner's text while it is on screen.</summary>
    public string? CoinBannerText => CoinBannerShown ? (_coinBanner!.Child as TextBlock)?.Text : null;
    /// <summary>Whether the reveal banner is on screen.</summary>
    public bool RevealBannerShown => _revealBanner is { Parent: not null, IsVisible: true };
    /// <summary>The reveal banner's text while it is on screen.</summary>
    public string? RevealBannerText => RevealBannerShown ? (_revealBanner!.Child as TextBlock)?.Text : null;
    /// <summary>Whether the first-turn banner is on screen.</summary>
    public bool FirstTurnBannerShown => _firstTurnBanner is { Parent: not null, IsVisible: true };
    /// <summary>The first-turn banner's lines while it is on screen: the title, then the limits.</summary>
    public string? FirstTurnBannerText => FirstTurnBannerShown && _firstTurnText is { } text ? text.Title + "\n" + text.Detail : null;

    /// <summary>What the ruleset keeps you from doing on this, your own first turn; empty when it is not your first turn or nothing is limited.</summary>
    private List<string> FirstTurnLimits(BattlefieldPresentation model)
    {
        var limits = new List<string>();
        if (model.Table?.FirstTurn is not { } rules || model.Turn.Status != MatchStatusView.InProgress || model.Turn.ActivePlayerId != model.ViewerId) return limits;
        bool first = model.Turn.FirstPlayerId == model.ViewerId;
        if (model.Turn.Number != (first ? 1 : 2)) return limits;
        if (first && !rules.GeneratesEnergy) limits.Add(SceneText.T(_spanish, "first-turn.no-energy"));
        if (first && !rules.FirstPlayerDraws) limits.Add(SceneText.T(_spanish, "first-turn.no-draw"));
        if (first && !rules.FirstPlayerCanAttack) limits.Add(SceneText.T(_spanish, "first-turn.no-attack"));
        if (!rules.CanEvolve) limits.Add(SceneText.T(_spanish, "first-turn.no-evolve"));
        return limits;
    }

    private void StartFirstTurnBanner(BattlefieldPresentation model, List<string> limits)
    {
        _firstTurnSession = model.SessionId; _firstTurnPending = null;
        _firstTurnText = (SceneText.T(_spanish, "first-turn"), string.Join(" · ", limits));
        _firstTurnUntil = Environment.TickCount64 + (long)FirstTurnBannerTime.TotalMilliseconds;
        var shown = model.SessionId;
        DispatcherTimer.RunOnce(() =>
        {
            if (_firstTurnSession != shown) return;
            _firstTurnUntil = 0;
            if (_firstTurnBanner is { Parent: Panel panel } banner) panel.Children.Remove(banner);
            _firstTurnBanner = null;
        }, FirstTurnBannerTime);
    }

    private void AddCoinBanner(Grid root, BattlefieldPresentation model)
    {
        _coinBanner = null; _revealBanner = null; _firstTurnBanner = null; _bannerRoot = root;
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
                // Your first turn began under the reveal: its banner follows now, on the table as it is.
                if (_firstTurnPending is { } pending && pending.SessionId == shown && _attached && _bannerRoot != null
                    && Presentation is { } current && current.SessionId == shown && FirstTurnLimits(current) is { Count: > 0 } limits)
                {
                    StartFirstTurnBanner(current, limits);
                    _firstTurnBanner = Banner(_bannerRoot, "first_turn_banner", _firstTurnText!.Value.Title, _firstTurnText.Value.Detail);
                }
                _firstTurnPending = null;
            }, RevealBannerTime);
        }
        if (live && _setupSeen == model.SessionId && _firstTurnSession != model.SessionId && _firstTurnPending == null && FirstTurnLimits(model) is { Count: > 0 } firstLimits)
        {
            if (_revealSession == model.SessionId && now < _revealUntil) _firstTurnPending = model;
            else StartFirstTurnBanner(model, firstLimits);
        }
        if (_coinSession == model.SessionId && now < _coinUntil)
        {
            bool you = model.Turn.FirstPlayerId == model.ViewerId;
            _coinBanner = Banner(root, "coin_banner", SceneText.T(_spanish, you ? "coin-you-first" : "coin-opponent-first"));
        }
        else if (_revealSession == model.SessionId && now < _revealUntil)
            _revealBanner = Banner(root, "reveal_banner", SceneText.T(_spanish, "boards-revealed"));
        else if (_firstTurnSession == model.SessionId && now < _firstTurnUntil && _firstTurnText is { } first)
            _firstTurnBanner = Banner(root, "first_turn_banner", first.Title, first.Detail);
    }

    private Border Banner(Grid root, string name, string caption, string? detail = null)
    {
        var text = SceneText.Name(caption, 20 * _textScale);
        text.Foreground = ClientTheme.Brush("primaryInk");
        // Large text wraps rather than cutting the words off.
        text.TextWrapping = global::Avalonia.Media.TextWrapping.Wrap; text.TextTrimming = global::Avalonia.Media.TextTrimming.None;
        text.TextAlignment = global::Avalonia.Media.TextAlignment.Center;
        Control child = text;
        if (detail != null)
        {
            var line = SceneText.Prose(detail, 14 * _textScale);
            line.Foreground = ClientTheme.Brush("primaryInk"); line.TextAlignment = global::Avalonia.Media.TextAlignment.Center;
            line.HorizontalAlignment = HorizontalAlignment.Center;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            child = new StackPanel { Spacing = 4, Children = { text, line } };
        }
        var banner = new Border { Name = name, Child = child, Background = ClientTheme.Brush("primary"), BorderBrush = ClientTheme.Brush("primaryPressed"),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(24), Padding = new Thickness(24, 12), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 120) };
        global::Avalonia.Automation.AutomationProperties.SetLiveSetting(banner, global::Avalonia.Automation.AutomationLiveSetting.Assertive);
        Grid.SetRowSpan(banner, 2);
        int overlay = _overlay != null ? root.Children.IndexOf(_overlay) : -1;
        if (overlay >= 0) root.Children.Insert(overlay, banner); else root.Children.Add(banner);
        return banner;
    }
}
