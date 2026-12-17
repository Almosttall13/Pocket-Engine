using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

public sealed record SceneTextMetrics(int Entries, long EstimatedBytes, long Hits, long Misses, long Uncached);

/// <summary>Plain scene text: bounded shaped-run reuse, with control-owned line layouts.</summary>
public sealed class SceneTextBlock : TextBlock
{
    private static readonly Dictionary<Key, Entry> Runs = [];
    private static readonly string FontRevision = typeof(ClientFonts).Assembly.ManifestModule.ModuleVersionId + "|" + ClientFonts.Identity;
    private static long _bytes, _clock, _hits, _misses, _uncached;
    private Entry? _entry;
    private TopLevel? _topLevel;
    private static readonly AttachedProperty<string> LocaleProperty = AvaloniaProperty.RegisterAttached<SceneTextBlock, Control, string>("SceneLocale", "en", inherits: true);
    private static readonly AttachedProperty<string> TierProperty = AvaloniaProperty.RegisterAttached<SceneTextBlock, Control, string>("SceneTier", "scene", inherits: true);
    protected override Type StyleKeyOverride => typeof(TextBlock);
    public static void SetLocale(Control control, string locale) => control.SetValue(LocaleProperty, locale);
    public static void SetTier(Control control, string tier) => control.SetValue(TierProperty, tier);
    public static SceneTextMetrics Metrics { get { Dispatcher.UIThread.VerifyAccess(); return new(Runs.Count, _bytes, _hits, _misses, _uncached); } }
    public static void ClearCache()
    {
        Dispatcher.UIThread.VerifyAccess();
        foreach (var entry in Runs.Values) { entry.Cached = false; entry.Cache.Dispose(); }
        Runs.Clear(); ResourceManager.Ledger.Release(ResourceOwner.TextCache, _bytes); _bytes = 0;
    }
    private static IDisposable? _reclaimer;
    /// <summary>
    /// Milestone 4 B5: every cached run is reserved in the process ledger (<see cref="ResourceManager"/>) under its 2 MiB text cap and the
    /// combined budget; a run that does not fit is shaped uncached. The other owners may ask for unused runs back (UI thread only).
    /// </summary>
    private static void Attach() => _reclaimer ??= ResourceManager.Ledger.RegisterReclaimer(ResourceOwner.TextCache, wanted =>
    {
        if (!Dispatcher.UIThread.CheckAccess()) return 0;
        long freed = 0;
        foreach (var old in Runs.Values.Where(e => e.Users == 0).OrderBy(e => e.Used).ToArray())
        {
            if (freed >= wanted) break;
            Evict(old); freed += old.Bytes;
        }
        return freed;
    });
    private static void Evict(Entry old)
    {
        Runs.Remove(old.Key); _bytes -= old.Bytes; old.Cached = false; old.Cache.Dispose();
        ResourceManager.Ledger.Release(ResourceOwner.TextCache, old.Bytes);
    }
    protected override TextLayout CreateTextLayout(string? text)
    {
        // Rich inlines or custom shaping properties retain Avalonia's own layout path.
        if (Inlines?.Count > 0 || FontFeatures?.Count > 0 || TextDecorations?.Count > 0 || LineSpacing != 0)
        { ReleaseEntry(); return base.CreateTextLayout(text); }
        var width = double.IsNaN(_constraint.Width) ? double.PositiveInfinity : _constraint.Width;
        var height = double.IsNaN(_constraint.Height) ? double.PositiveInfinity : _constraint.Height;
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch, FontVariations);
        var key = new Key(text ?? "", typeface, FontRevision, FontSize, width, height, GetValue(LocaleProperty), GetValue(TierProperty),
            TopLevel.GetTopLevel(this)?.RenderScaling ?? 1, Foreground?.ToString() ?? "", TextAlignment, TextWrapping,
            TextTrimming, FlowDirection, LineHeight, LetterSpacing, MaxLines);
        if (_entry == null || !_entry.Cached || _entry.Key != key)
        {
            ReleaseEntry();
            if (Runs.TryGetValue(key, out var existing)) { _entry = existing; _hits++; }
            else
            {
                _misses++;
                // Conservative estimated text/glyph/bidi payload; font/glyph-atlas/line-layout overhead is framework-owned.
                long cost = 512 + (long)key.Text.Length * 64;
                while ((Runs.Count >= 256 || _bytes + cost > 2 * 1024 * 1024)
                    && Runs.Values.Where(e => e.Users == 0).OrderBy(e => e.Used).FirstOrDefault() is { } old)
                {
                    Evict(old);
                }
                if (cost <= 2 * 1024 * 1024 && Runs.Count < 256 && _bytes + cost <= 2 * 1024 * 1024
                    && ResourceManager.Ledger.TryReserve(ResourceOwner.TextCache, cost))
                {
                    Attach();
                    _entry = new Entry(key, cost); Runs.Add(key, _entry); _bytes += cost;
                }
                else _uncached++;
            }
            if (_entry != null) _entry.Users++;
        }
        else _hits++;
        if (_entry != null) _entry.Used = ++_clock;
        return new TextLayout(text, typeface, FontSize, Foreground, TextAlignment, TextWrapping, TextTrimming,
            flowDirection: FlowDirection, maxWidth: width, maxHeight: height, lineHeight: LineHeight,
            letterSpacing: LetterSpacing, maxLines: MaxLines, textRunCache: _entry?.Cache);
    }
    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        // Draw only a laid-out block. Line layouts remain owned and disposed by TextBlock.
        if (IsMeasureValid && IsArrangeValid) base.RenderTextLayout(context, origin);
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel != null) _topLevel.ScalingChanged -= ScalingChanged;
        base.OnDetachedFromVisualTree(e); ReleaseEntry();
    }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel != null) _topLevel.ScalingChanged += ScalingChanged;
    }
    private void ScalingChanged(object? sender, EventArgs e) => InvalidateTextLayout();
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LocaleProperty || change.Property == TierProperty) InvalidateTextLayout();
    }
    private void ReleaseEntry() { if (_entry != null) { _entry.Users--; _entry = null; } }
    private sealed record Key(string Text, Typeface Typeface, string FontHash, double FontSize, double Width, double Height,
        string Locale, string Tier, double RenderScale, string Brush, TextAlignment Alignment, TextWrapping Wrapping,
        TextTrimming Trimming, FlowDirection Direction, double LineHeight, double LetterSpacing, int MaxLines);
    private sealed class Entry(Key key, long bytes)
    {
        public Key Key { get; } = key;
        public long Bytes { get; } = bytes;
        public TextRunCache Cache { get; } = new();
        public int Users { get; set; }
        public long Used { get; set; }
        public bool Cached { get; set; } = true;
    }
}
