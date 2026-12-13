using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The safe notice for an unexpected failure (LIF-4): a red pill at the top of the table that says something went wrong and gives
/// the reference <see cref="ClientErrors"/> recorded, never a stack trace or the exception's message. It stays across redraws until it
/// is tapped or <see cref="ErrorNoticeTime"/> has passed; a newer failure replaces it. It never blocks the table underneath.
/// </summary>
public sealed partial class BattlefieldView
{
    /// <summary>How long the failure notice stays up.</summary>
    public static TimeSpan ErrorNoticeTime { get; set; } = TimeSpan.FromSeconds(8);
    private Border? _errorNotice;
    private long _errorNoticeShown;
    /// <summary>The notice's text while it is on screen.</summary>
    public string? ErrorNoticeText => _errorNotice is { Parent: not null, IsVisible: true } ? (_errorNotice.Child as TextBlock)?.Text : null;

    internal void ShowErrorNotice(string reference)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!Scene.SurfaceToken.IsLive) return;
        HideErrorNotice();
        var text = SceneText.Name(string.Format(System.Globalization.CultureInfo.InvariantCulture, SceneText.T(_spanish, "error-notice"), reference), 14 * _textScale);
        text.Foreground = ClientTheme.Brush("primaryInk");
        text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None; text.TextAlignment = TextAlignment.Center;
        var notice = _errorNotice = new Border
        {
            Name = "error_notice", Child = text, Background = ClientTheme.Brush("danger"), CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16, 8), Margin = new Thickness(12, 12, 12, 0), MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
        };
        InputTargets.Set(notice, new InputTarget(TargetKind.Notice)); // a tap hides it
        long shown = ++_errorNoticeShown;
        if (_root != null) { Grid.SetRowSpan(notice, 2); _root.Children.Add(notice); }
        else if (Content is Panel panel) panel.Children.Add(notice);
        DispatcherTimer.RunOnce(() => { if (shown == _errorNoticeShown) HideErrorNotice(); }, ErrorNoticeTime);
    }

    private void HideErrorNotice()
    {
        if (_errorNotice == null) return;
        (_errorNotice.Parent as Panel)?.Children.Remove(_errorNotice);
        _errorNotice = null;
    }
}
