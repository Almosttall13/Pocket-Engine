using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Embedding;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The control templates the client draws with, in place of the framework's Fluent theme (A5 cold start). Fluent builds the styles and resources of every
/// control the framework offers, about 0.66 s on the Moto G before the first frame; the client only ever shows windows, buttons, scroll viewers and tooltips,
/// and draws everything else itself. Each template here is Fluent's own for that control (Avalonia 12.2.1), with the same parts, sizes and colours in the light
/// and dark variants, so the screens look as they did. A control the client starts using must get its template here (the smoke checks fail a templated control
/// that has none).
/// </summary>
public static class ClientControls
{
    public static Styles Create()
    {
        var styles = new Styles();
        var resources = styles.Resources;
        resources.ThemeDictionaries[ThemeVariant.Default] = Variant(dark: false);
        resources.ThemeDictionaries[ThemeVariant.Dark] = Variant(dark: true);
        resources["ContentControlThemeFontFamily"] = new FontFamily("fonts:Inter#Inter, $Default");
        resources["ControlContentThemeFontSize"] = 14.0;
        resources["ButtonBorderThemeThickness"] = new Thickness(1);
        resources["ButtonPadding"] = new Thickness(8, 5, 8, 6);
        resources["ControlCornerRadius"] = new CornerRadius(3);
        resources["OverlayCornerRadius"] = new CornerRadius(5);
        resources["ScrollBarSize"] = 16.0;
        resources["ToolTipContentThemeFontSize"] = 12.0;
        resources["ToolTipBorderThemeThickness"] = new Thickness(1);
        resources["ToolTipBorderThemePadding"] = new Thickness(8, 5, 8, 7);
        resources["ToolTipContentMaxWidth"] = 320.0;
        resources["SystemControlFocusVisualMargin"] = new Thickness(0);
        resources["SystemControlFocusVisualPrimaryThickness"] = new Thickness(2);
        resources["SystemControlFocusVisualSecondaryThickness"] = new Thickness(1);
        resources[typeof(Window)] = WindowTheme();
        resources[typeof(EmbeddableControlRoot)] = EmbeddedRootTheme();
        resources[typeof(PopupRoot)] = PopupRootTheme();
        resources[typeof(OverlayPopupHost)] = OverlayPopupHostTheme();
        resources[typeof(AdornerLayer)] = AdornerLayerTheme();
        resources[typeof(ContentControl)] = ContentControlTheme<ContentControl>();
        resources[typeof(UserControl)] = ContentControlTheme<UserControl>();
        resources[typeof(Button)] = ButtonTheme();
        resources[typeof(ScrollViewer)] = ScrollViewerTheme();
        resources[typeof(ScrollBar)] = ScrollBarTheme();
        resources[typeof(ToolTip)] = ToolTipTheme();
        return styles;
    }

    /// <summary>The colours that follow the light or dark system theme, under Fluent's names (the client's button styles override some per button).</summary>
    private static ResourceDictionary Variant(bool dark)
    {
        Color baseHigh = dark ? Colors.White : Colors.Black, altHigh = dark ? Colors.Black : Colors.White;
        Color Base(byte alpha) => Color.FromArgb(alpha, baseHigh.R, baseHigh.G, baseHigh.B);
        static SolidColorBrush B(Color color, double opacity = 1) => new(color, opacity);
        return new ResourceDictionary
        {
            ["SystemRegionBrush"] = B(dark ? Colors.Black : Colors.White),
            ["SystemControlForegroundBaseHighBrush"] = B(baseHigh),
            ["SystemControlBackgroundAltHighBrush"] = B(altHigh),
            ["SystemControlFocusVisualPrimaryBrush"] = B(baseHigh),
            ["SystemControlFocusVisualSecondaryBrush"] = B(Color.FromArgb(0x99, altHigh.R, altHigh.G, altHigh.B)),
            ["ButtonBackground"] = B(Base(0x33)),
            ["ButtonBackgroundPointerOver"] = B(baseHigh, 0.1),
            ["ButtonBackgroundPressed"] = B(Base(0x66)),
            ["ButtonBackgroundDisabled"] = B(Base(0x33)),
            ["ButtonForeground"] = B(baseHigh),
            ["ButtonForegroundPointerOver"] = B(baseHigh),
            ["ButtonForegroundPressed"] = B(baseHigh),
            ["ButtonForegroundDisabled"] = B(Base(0x66)),
            ["ButtonBorderBrush"] = Brushes.Transparent,
            ["ButtonBorderBrushPointerOver"] = Brushes.Transparent,
            ["ButtonBorderBrushPressed"] = Brushes.Transparent,
            ["ButtonBorderBrushDisabled"] = Brushes.Transparent,
            ["ScrollBarPanningThumbBackground"] = B(dark ? Color.FromUInt32(0xFF858585) : Color.FromUInt32(0xFF7A7A7A)),
            ["ScrollBarThumbBackgroundColor"] = B(Base(0x33)),
            ["ScrollBarThumbFillPointerOver"] = B(Base(0x66)),
            ["ScrollBarThumbFillPressed"] = B(Base(0x99)),
            ["ScrollBarButtonBackgroundPointerOver"] = B(Base(0x19)),
            ["ScrollBarButtonBackgroundPressed"] = B(Base(0x99)),
            ["ScrollBarTrackFill"] = B(dark ? Color.FromUInt32(0xFF1F1F1F) : Color.FromUInt32(0xFFE6E6E6), 0.9),
            ["ScrollViewerScrollBarsSeparatorBackground"] = B(dark ? Color.FromUInt32(0xFF1F1F1F) : Color.FromUInt32(0xFFE6E6E6), 0.9),
            ["ToolTipForeground"] = B(baseHigh),
            ["ToolTipBackground"] = B(dark ? Color.FromUInt32(0xFF2B2B2B) : Color.FromUInt32(0xFFF2F2F2)),
            ["ToolTipBorderBrush"] = B(Colors.Black, dark ? 0.36 : 0.14),
        };
    }

    private static DynamicResourceExtension Dynamic(string key) => new(key);

    private static ControlTheme Theme<T>(params SetterBase[] setters)
    {
        var theme = new ControlTheme(typeof(T));
        foreach (var setter in setters) theme.Setters.Add(setter);
        return theme;
    }

    private static Style Nested(Func<Selector?, Selector> selector, params SetterBase[] setters)
    {
        var style = new Style(selector);
        foreach (var setter in setters) style.Setters.Add(setter);
        return style;
    }

    private static T Named<T>(T control, string name, INameScope scope) where T : Control
    {
        control.Name = name;
        control.RegisterInNameScope(scope);
        return control;
    }

    private static T Bound<T>(T target, AvaloniaProperty property, AvaloniaProperty source, BindingMode mode = BindingMode.OneWay) where T : AvaloniaObject
    {
        target.Bind(property, new TemplateBinding(source) { Mode = mode });
        return target;
    }

    private static Setter Text(AvaloniaProperty property, string key) => new(property, Dynamic(key));

    // ---- Top levels: the window, the Android view's root, popups (tooltips) and the focus adorner.

    private static ControlTheme WindowTheme() => Theme<Window>(
        Text(TemplatedControl.BackgroundProperty, "SystemRegionBrush"),
        Text(TopLevel.TransparencyBackgroundFallbackProperty, "SystemControlBackgroundAltHighBrush"),
        Text(TopLevel.SystemBarColorProperty, "SystemControlBackgroundAltHighBrush"),
        Text(TemplatedControl.ForegroundProperty, "SystemControlForegroundBaseHighBrush"),
        Text(TemplatedControl.FontSizeProperty, "ControlContentThemeFontSize"),
        Text(TemplatedControl.FontFamilyProperty, "ContentControlThemeFontFamily"),
        new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Window>((_, scope) => new Panel
        {
            Children =
            {
                Named(new Border { IsHitTestVisible = false }, "PART_TransparencyFallback", scope),
                Bound(new Border { IsHitTestVisible = false }, Border.BackgroundProperty, TemplatedControl.BackgroundProperty),
                Bound(new Panel { Background = Brushes.Transparent }, Layoutable.MarginProperty, Window.WindowDecorationMarginProperty),
                Named(new VisualLayerManager { Child = RootPresenter(scope, alignContent: true) }, "PART_VisualLayerManager", scope),
            },
        })));

    private static ControlTheme EmbeddedRootTheme() => Theme<EmbeddableControlRoot>(
        Text(TemplatedControl.ForegroundProperty, "SystemControlForegroundBaseHighBrush"),
        Text(TemplatedControl.BackgroundProperty, "SystemRegionBrush"),
        Text(TopLevel.SystemBarColorProperty, "SystemControlBackgroundAltHighBrush"),
        Text(TemplatedControl.FontSizeProperty, "ControlContentThemeFontSize"),
        Text(TemplatedControl.FontFamilyProperty, "ContentControlThemeFontFamily"),
        new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<EmbeddableControlRoot>((_, scope) => new Panel
        {
            Children =
            {
                Named(new Border { IsHitTestVisible = false }, "PART_TransparencyFallback", scope),
                Bound(new Border { Child = Named(new VisualLayerManager { Child = RootPresenter(scope, alignContent: false) }, "PART_VisualLayerManager", scope) },
                    Border.BackgroundProperty, TemplatedControl.BackgroundProperty),
            },
        })));

    private static ContentPresenter RootPresenter(INameScope scope, bool alignContent)
    {
        var presenter = Named(new ContentPresenter(), "PART_ContentPresenter", scope);
        Bound(presenter, ContentPresenter.ContentTemplateProperty, ContentControl.ContentTemplateProperty);
        Bound(presenter, ContentPresenter.ContentProperty, ContentControl.ContentProperty);
        Bound(presenter, Layoutable.MarginProperty, TemplatedControl.PaddingProperty);
        if (alignContent)
        {
            Bound(presenter, ContentPresenter.HorizontalContentAlignmentProperty, ContentControl.HorizontalContentAlignmentProperty);
            Bound(presenter, ContentPresenter.VerticalContentAlignmentProperty, ContentControl.VerticalContentAlignmentProperty);
        }
        return presenter;
    }

    private static SetterBase[] PopupText() =>
    [
        Text(TemplatedControl.ForegroundProperty, "SystemControlForegroundBaseHighBrush"),
        Text(TemplatedControl.FontSizeProperty, "ControlContentThemeFontSize"),
        Text(TemplatedControl.FontFamilyProperty, "ContentControlThemeFontFamily"),
        new Setter(TemplatedControl.FontWeightProperty, FontWeight.Normal),
        new Setter(TemplatedControl.FontStyleProperty, FontStyle.Normal),
        new Setter(Inline.TextDecorationsProperty, new TextDecorationCollection()),
    ];

    private static ContentPresenter PopupPresenter(INameScope scope)
    {
        var presenter = Named(new ContentPresenter(), "PART_ContentPresenter", scope);
        Bound(presenter, ContentPresenter.BackgroundProperty, TemplatedControl.BackgroundProperty);
        Bound(presenter, ContentPresenter.ContentTemplateProperty, ContentControl.ContentTemplateProperty);
        Bound(presenter, ContentPresenter.ContentProperty, ContentControl.ContentProperty);
        Bound(presenter, ContentPresenter.PaddingProperty, TemplatedControl.PaddingProperty);
        return presenter;
    }

    private static ControlTheme PopupRootTheme() => Theme<PopupRoot>([
        new Setter(TemplatedControl.BackgroundProperty, null),
        new Setter(TopLevel.TransparencyLevelHintProperty, new[] { WindowTransparencyLevel.Transparent }),
        .. PopupText(),
        new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<PopupRoot>((_, scope) =>
            Bound(new LayoutTransformControl
            {
                Child = new Panel
                {
                    Children =
                    {
                        Named(new Border { IsHitTestVisible = false }, "PART_TransparencyFallback", scope),
                        Named(new VisualLayerManager { Child = PopupPresenter(scope) }, "PART_VisualLayerManager", scope),
                    },
                },
            }, LayoutTransformControl.LayoutTransformProperty, PopupRoot.TransformProperty))),
    ]);

    private static ControlTheme OverlayPopupHostTheme() => Theme<OverlayPopupHost>([
        .. PopupText(),
        new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<OverlayPopupHost>((_, scope) =>
            Bound(new LayoutTransformControl { Child = Named(new VisualLayerManager { Child = PopupPresenter(scope) }, "PART_VisualLayerManager", scope) },
                LayoutTransformControl.LayoutTransformProperty, OverlayPopupHost.TransformProperty))),
    ]);

    private static ControlTheme AdornerLayerTheme() => Theme<AdornerLayer>(
        new Setter(AdornerLayer.DefaultFocusAdornerProperty, new FuncTemplate<Control>(() =>
        {
            var outer = new Border();
            outer.Bind(Border.BorderThicknessProperty, outer.GetResourceObservable("SystemControlFocusVisualPrimaryThickness"));
            outer.Bind(Border.BorderBrushProperty, outer.GetResourceObservable("SystemControlFocusVisualPrimaryBrush"));
            outer.Bind(Layoutable.MarginProperty, outer.GetResourceObservable("SystemControlFocusVisualMargin"));
            var inner = new Border();
            inner.Bind(Border.BorderThicknessProperty, inner.GetResourceObservable("SystemControlFocusVisualSecondaryThickness"));
            inner.Bind(Border.BorderBrushProperty, inner.GetResourceObservable("SystemControlFocusVisualSecondaryBrush"));
            outer.Child = inner;
            return outer;
        })));

    // ---- Content: a plain content control, the button, the scroll viewer and its scroll bars, the tooltip.

    private static ControlTheme ContentControlTheme<T>() where T : ContentControl => Theme<T>(
        new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<T>((_, scope) =>
        {
            var presenter = Named(new ContentPresenter(), "PART_ContentPresenter", scope);
            Bound(presenter, ContentPresenter.BackgroundProperty, TemplatedControl.BackgroundProperty);
            Bound(presenter, ContentPresenter.BorderBrushProperty, TemplatedControl.BorderBrushProperty);
            Bound(presenter, ContentPresenter.BorderThicknessProperty, TemplatedControl.BorderThicknessProperty);
            Bound(presenter, ContentPresenter.CornerRadiusProperty, TemplatedControl.CornerRadiusProperty);
            Bound(presenter, ContentPresenter.ContentTemplateProperty, ContentControl.ContentTemplateProperty);
            Bound(presenter, ContentPresenter.ContentProperty, ContentControl.ContentProperty);
            Bound(presenter, ContentPresenter.PaddingProperty, TemplatedControl.PaddingProperty);
            Bound(presenter, ContentPresenter.VerticalContentAlignmentProperty, ContentControl.VerticalContentAlignmentProperty);
            Bound(presenter, ContentPresenter.HorizontalContentAlignmentProperty, ContentControl.HorizontalContentAlignmentProperty);
            return presenter;
        })));

    private static ControlTheme ButtonTheme()
    {
        var theme = Theme<Button>(
            Text(TemplatedControl.BackgroundProperty, "ButtonBackground"),
            Text(TemplatedControl.ForegroundProperty, "ButtonForeground"),
            Text(TemplatedControl.BorderBrushProperty, "ButtonBorderBrush"),
            Text(TemplatedControl.BorderThicknessProperty, "ButtonBorderThemeThickness"),
            Text(TemplatedControl.CornerRadiusProperty, "ControlCornerRadius"),
            Text(TemplatedControl.PaddingProperty, "ButtonPadding"),
            new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Left),
            new Setter(Layoutable.VerticalAlignmentProperty, VerticalAlignment.Center),
            new Setter(Visual.RenderTransformProperty, TransformOperations.Identity),
            new Setter(Animatable.TransitionsProperty, new Transitions { new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromSeconds(.075) } }),
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((_, scope) =>
            {
                var presenter = Named(new ContentPresenter(), "PART_ContentPresenter", scope);
                Bound(presenter, ContentPresenter.BackgroundProperty, TemplatedControl.BackgroundProperty);
                Bound(presenter, ContentPresenter.BorderBrushProperty, TemplatedControl.BorderBrushProperty);
                Bound(presenter, ContentPresenter.BorderThicknessProperty, TemplatedControl.BorderThicknessProperty);
                Bound(presenter, ContentPresenter.CornerRadiusProperty, TemplatedControl.CornerRadiusProperty);
                Bound(presenter, ContentPresenter.ContentProperty, ContentControl.ContentProperty);
                Bound(presenter, ContentPresenter.ContentTemplateProperty, ContentControl.ContentTemplateProperty);
                Bound(presenter, ContentPresenter.PaddingProperty, TemplatedControl.PaddingProperty);
                Bound(presenter, ContentPresenter.HorizontalContentAlignmentProperty, ContentControl.HorizontalContentAlignmentProperty);
                Bound(presenter, ContentPresenter.VerticalContentAlignmentProperty, ContentControl.VerticalContentAlignmentProperty);
                return presenter;
            })));
        static Selector Part(Selector? state) => state!.Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
        theme.Children.Add(Nested(x => Part(x.Nesting()), new Setter(ContentPresenter.RecognizesAccessKeyProperty, true)));
        theme.Children.Add(Nested(x => Part(x.Nesting().Class(":pointerover")),
            Text(ContentPresenter.BackgroundProperty, "ButtonBackgroundPointerOver"),
            Text(ContentPresenter.BorderBrushProperty, "ButtonBorderBrushPointerOver"),
            Text(ContentPresenter.ForegroundProperty, "ButtonForegroundPointerOver")));
        theme.Children.Add(Nested(x => x.Nesting().Class(":pressed"), new Setter(Visual.RenderTransformProperty, TransformOperations.Parse("scale(0.98)"))));
        theme.Children.Add(Nested(x => Part(x.Nesting().Class(":pressed")),
            Text(ContentPresenter.BackgroundProperty, "ButtonBackgroundPressed"),
            Text(ContentPresenter.BorderBrushProperty, "ButtonBorderBrushPressed"),
            Text(ContentPresenter.ForegroundProperty, "ButtonForegroundPressed")));
        theme.Children.Add(Nested(x => Part(x.Nesting().Class(":disabled")),
            Text(ContentPresenter.BackgroundProperty, "ButtonBackgroundDisabled"),
            Text(ContentPresenter.BorderBrushProperty, "ButtonBorderBrushDisabled"),
            Text(ContentPresenter.ForegroundProperty, "ButtonForegroundDisabled")));
        return theme;
    }

    private static ControlTheme ScrollViewerTheme()
    {
        var theme = Theme<ScrollViewer>(
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ScrollViewer>((_, scope) =>
            {
                var presenter = Named(new ScrollContentPresenter(), "PART_ContentPresenter", scope);
                Bound(presenter, ScrollContentPresenter.BackgroundProperty, TemplatedControl.BackgroundProperty);
                Bound(presenter, ScrollContentPresenter.HorizontalSnapPointsTypeProperty, ScrollViewer.HorizontalSnapPointsTypeProperty);
                Bound(presenter, ScrollContentPresenter.VerticalSnapPointsTypeProperty, ScrollViewer.VerticalSnapPointsTypeProperty);
                Bound(presenter, ScrollContentPresenter.HorizontalSnapPointsAlignmentProperty, ScrollViewer.HorizontalSnapPointsAlignmentProperty);
                Bound(presenter, ScrollContentPresenter.VerticalSnapPointsAlignmentProperty, ScrollViewer.VerticalSnapPointsAlignmentProperty);
                Bound(presenter, ScrollContentPresenter.PaddingProperty, TemplatedControl.PaddingProperty);
                Bound(presenter, ScrollViewer.IsScrollInertiaEnabledProperty, ScrollViewer.IsScrollInertiaEnabledProperty);
                // Touch scrolling (the hand, the drawers) comes from this recognizer, which follows the presenter's own scroll state.
                var gestures = new ScrollGestureRecognizer();
                void Follow()
                {
                    gestures.CanHorizontallyScroll = presenter.CanHorizontallyScroll;
                    gestures.CanVerticallyScroll = presenter.CanVerticallyScroll;
                    gestures.IsScrollInertiaEnabled = presenter.GetValue(ScrollViewer.IsScrollInertiaEnabledProperty);
                    gestures.SetValue(ScrollGestureRecognizer.OffsetProperty, (Vector?)presenter.Offset);
                    gestures.SetValue(ScrollGestureRecognizer.ViewportProperty, (Size?)presenter.Viewport);
                    gestures.SetValue(ScrollGestureRecognizer.ExtentProperty, (Size?)presenter.Extent);
                }
                presenter.PropertyChanged += (_, e) =>
                {
                    if (e.Property == ScrollContentPresenter.CanHorizontallyScrollProperty || e.Property == ScrollContentPresenter.CanVerticallyScrollProperty
                        || e.Property == ScrollViewer.IsScrollInertiaEnabledProperty || e.Property == ScrollContentPresenter.OffsetProperty
                        || e.Property == ScrollContentPresenter.ViewportProperty || e.Property == ScrollContentPresenter.ExtentProperty) Follow();
                };
                Follow();
                presenter.GestureRecognizers.Add(gestures);
                var horizontal = Named(new ScrollBar { Orientation = Orientation.Horizontal }, "PART_HorizontalScrollBar", scope);
                Grid.SetRow(horizontal, 1);
                var vertical = Named(new ScrollBar { Orientation = Orientation.Vertical }, "PART_VerticalScrollBar", scope);
                Grid.SetColumn(vertical, 1);
                var separator = Named(new Panel { Opacity = 0, Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(.1) }] },
                    "PART_ScrollBarsSeparator", scope);
                separator.Bind(Panel.BackgroundProperty, separator.GetResourceObservable("ScrollViewerScrollBarsSeparatorBackground"));
                Grid.SetRow(separator, 1); Grid.SetColumn(separator, 1);
                return new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("*,Auto"), Children = { presenter, horizontal, vertical, separator } };
            })));
        theme.Children.Add(Nested(x => x.Nesting().PropertyEquals(ScrollViewer.IsExpandedProperty, true).Template().OfType<Panel>().Name("PART_ScrollBarsSeparator"),
            new Setter(Visual.OpacityProperty, 1.0)));
        theme.Children.Add(Nested(x => x.Nesting().PropertyEquals(ScrollViewer.AllowAutoHideProperty, true).Template().OfType<ScrollContentPresenter>().Name("PART_ContentPresenter"),
            new Setter(Grid.ColumnSpanProperty, 2), new Setter(Grid.RowSpanProperty, 2)));
        return theme;
    }

    /// <summary>
    /// Fluent's scroll bar: a thin panning line that widens into a full bar, with its line buttons, while the pointer is over it. Its right-click menu is left out.
    /// </summary>
    private static ControlTheme ScrollBarTheme()
    {
        var theme = Theme<ScrollBar>(
            Text(Layoutable.MinWidthProperty, "ScrollBarSize"),
            Text(Layoutable.MinHeightProperty, "ScrollBarSize"),
            new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            new Setter(TemplatedControl.ForegroundProperty, Brushes.Transparent),
            new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent));
        theme.Children.Add(Nested(x => x.Nesting().Class(":vertical"), new Setter(TemplatedControl.TemplateProperty, ScrollBarTemplate(Orientation.Vertical))));
        theme.Children.Add(Nested(x => x.Nesting().Class(":horizontal"), new Setter(TemplatedControl.TemplateProperty, ScrollBarTemplate(Orientation.Horizontal))));
        var expanded = Nested(x => x.Nesting().PropertyEquals(ScrollBar.IsExpandedProperty, true));
        expanded.Children.Add(Nested(x => x.Nesting().Template().OfType<Rectangle>().Name("TrackRect"), new Setter(Visual.OpacityProperty, 1.0)));
        expanded.Children.Add(Nested(x => x.Nesting().Template().OfType<Thumb>(),
            Text(TemplatedControl.BackgroundProperty, "ScrollBarThumbBackgroundColor"),
            new Setter(Visual.RenderTransformProperty, TransformOperations.Identity)));
        expanded.Children.Add(Nested(x => x.Nesting().Template().OfType<RepeatButton>(), new Setter(Visual.OpacityProperty, 1.0)));
        theme.Children.Add(expanded);
        return theme;
    }

    private static FuncControlTemplate<ScrollBar> ScrollBarTemplate(Orientation orientation) => new((_, scope) =>
    {
        bool vertical = orientation == Orientation.Vertical;
        var track = new Track { Orientation = orientation, IsDirectionReversed = vertical };
        Bound(track, RangeBase.MinimumProperty, RangeBase.MinimumProperty);
        Bound(track, RangeBase.MaximumProperty, RangeBase.MaximumProperty);
        Bound(track, RangeBase.ValueProperty, RangeBase.ValueProperty, BindingMode.TwoWay);
        Bound(track, Track.DeferThumbDragProperty, ScrollViewer.IsDeferredScrollingEnabledProperty);
        Bound(track, Track.ViewportSizeProperty, ScrollBar.ViewportSizeProperty);
        track.DecreaseButton = Named(PageButton(), "PART_PageUpButton", scope);
        track.IncreaseButton = Named(PageButton(), "PART_PageDownButton", scope);
        var thumb = new Thumb
        {
            Theme = ThumbTheme,
            RenderTransform = TransformOperations.Parse(vertical ? "scaleX(0.125) translateX(-2px)" : "scaleY(0.125) translateY(-2px)"),
            RenderTransformOrigin = vertical ? new RelativePoint(1, .5, RelativeUnit.Relative) : new RelativePoint(.5, 1, RelativeUnit.Relative),
        };
        thumb.Bind(vertical ? Layoutable.WidthProperty : Layoutable.HeightProperty, thumb.GetResourceObservable("ScrollBarSize"));
        thumb.Bind(vertical ? Layoutable.MinHeightProperty : Layoutable.MinWidthProperty, thumb.GetResourceObservable("ScrollBarSize"));
        track.Thumb = thumb;
        var trackRect = Named(new Rectangle { Opacity = 0, StrokeThickness = 0, Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(.1) }] },
            "TrackRect", scope);
        trackRect.Bind(Shape.FillProperty, trackRect.GetResourceObservable("ScrollBarTrackFill"));
        // The line buttons sit at both ends of the track, hidden until the bar widens; they take their room even hidden, which sets where the thumb runs.
        var up = Named(LineButton(vertical ? "M 19.091797 14.970703 L 10 5.888672 L 0.908203 14.970703 L 0.029297 14.091797 L 10 4.111328 L 19.970703 14.091797 Z"
            : "M 14.091797 19.970703 L 4.111328 10 L 14.091797 0.029297 L 14.970703 0.908203 L 5.888672 10 L 14.970703 19.091797 Z", vertical), "PART_LineUpButton", scope);
        var down = Named(LineButton(vertical ? "M 18.935547 4.560547 L 19.814453 5.439453 L 10 15.253906 L 0.185547 5.439453 L 1.064453 4.560547 L 10 13.496094 Z"
            : "M 5.029297 19.091797 L 14.111328 10 L 5.029297 0.908203 L 5.908203 0.029297 L 15.888672 10 L 5.908203 19.970703 Z", vertical), "PART_LineDownButton", scope);
        var grid = vertical ? new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") } : new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        if (vertical) { Grid.SetRowSpan(trackRect, 3); Grid.SetRow(track, 1); Grid.SetRow(down, 2); }
        else { Grid.SetColumnSpan(trackRect, 3); Grid.SetColumn(track, 1); Grid.SetColumn(down, 2); }
        grid.Children.Add(trackRect); grid.Children.Add(up); grid.Children.Add(track); grid.Children.Add(down);
        var root = Bound(Bound(new Border { Child = grid }, Border.BackgroundProperty, TemplatedControl.BackgroundProperty),
            Border.BorderBrushProperty, TemplatedControl.BorderBrushProperty);
        return Named(new Grid { Children = { root } }, "Root", scope);
    });

    private static RepeatButton LineButton(string arrow, bool vertical)
    {
        var icon = new global::Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(arrow), Width = 8, Height = 8, Stretch = Stretch.Uniform };
        icon.Bind(Shape.FillProperty, icon.GetObservable(TextElement.ForegroundProperty));
        var button = new RepeatButton { Theme = LineButtonTheme, Focusable = false, Content = icon };
        if (vertical)
        {
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.Bind(Layoutable.MinWidthProperty, button.GetResourceObservable("ScrollBarSize"));
            button.Bind(Layoutable.HeightProperty, button.GetResourceObservable("ScrollBarSize"));
        }
        else
        {
            button.VerticalAlignment = VerticalAlignment.Center;
            button.Bind(Layoutable.MinHeightProperty, button.GetResourceObservable("ScrollBarSize"));
            button.Bind(Layoutable.WidthProperty, button.GetResourceObservable("ScrollBarSize"));
        }
        return button;
    }

    private static readonly ControlTheme LineButtonTheme = CreateLineButtonTheme();

    private static ControlTheme CreateLineButtonTheme()
    {
        var theme = Theme<RepeatButton>(
            new Setter(Visual.OpacityProperty, 0.0),
            Text(TextElement.ForegroundProperty, "SystemControlForegroundBaseHighBrush"),
            new Setter(Animatable.TransitionsProperty, new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(.1) } }),
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<RepeatButton>((_, scope) =>
            {
                var presenter = Named(new ContentPresenter { Background = Brushes.Transparent }, "PART_ContentPresenter", scope);
                Bound(presenter, ContentPresenter.ContentProperty, ContentControl.ContentProperty);
                return presenter;
            })));
        theme.Children.Add(Nested(x => x.Nesting().Class(":pointerover").Template().OfType<ContentPresenter>(), Text(ContentPresenter.BackgroundProperty, "ScrollBarButtonBackgroundPointerOver")));
        theme.Children.Add(Nested(x => x.Nesting().Class(":pressed").Template().OfType<ContentPresenter>(), Text(ContentPresenter.BackgroundProperty, "ScrollBarButtonBackgroundPressed")));
        return theme;
    }

    private static RepeatButton PageButton() => new()
    {
        Theme = PageButtonTheme, Focusable = false, Classes = { "largeIncrease" },
    };

    private static readonly ControlTheme PageButtonTheme = Theme<RepeatButton>(
        new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
        new Setter(Layoutable.VerticalAlignmentProperty, VerticalAlignment.Stretch),
        new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
        new Setter(Visual.OpacityProperty, 0.0),
        new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<RepeatButton>((_, _) =>
            Bound(new Border(), Border.BackgroundProperty, TemplatedControl.BackgroundProperty))));

    private static readonly ControlTheme ThumbTheme = CreateThumbTheme();

    private static ControlTheme CreateThumbTheme()
    {
        var theme = Theme<Thumb>(
            Text(TemplatedControl.BackgroundProperty, "ScrollBarPanningThumbBackground"),
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Thumb>((_, _) =>
                Bound(Bound(new Border(), Border.BackgroundProperty, TemplatedControl.BackgroundProperty), Border.CornerRadiusProperty, TemplatedControl.CornerRadiusProperty))),
            new Setter(Animatable.TransitionsProperty, new Transitions
            {
                new CornerRadiusTransition { Property = TemplatedControl.CornerRadiusProperty, Duration = TimeSpan.FromSeconds(.1) },
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromSeconds(.1) },
            }));
        theme.Children.Add(Nested(x => x.Nesting().Class(":pointerover").Template().OfType<Border>(), Text(Border.BackgroundProperty, "ScrollBarThumbFillPointerOver")));
        theme.Children.Add(Nested(x => x.Nesting().Class(":pressed").Template().OfType<Border>(), Text(Border.BackgroundProperty, "ScrollBarThumbFillPressed")));
        theme.Children.Add(Nested(x => x.Nesting().Class(":disabled").Template().OfType<Border>(), new Setter(Border.BackgroundProperty, Brushes.Transparent)));
        return theme;
    }

    private static ControlTheme ToolTipTheme()
    {
        var theme = Theme<ToolTip>(
            Text(TemplatedControl.ForegroundProperty, "ToolTipForeground"),
            Text(TemplatedControl.BackgroundProperty, "ToolTipBackground"),
            Text(TemplatedControl.BorderBrushProperty, "ToolTipBorderBrush"),
            Text(TemplatedControl.BorderThicknessProperty, "ToolTipBorderThemeThickness"),
            Text(TemplatedControl.FontSizeProperty, "ToolTipContentThemeFontSize"),
            Text(TemplatedControl.PaddingProperty, "ToolTipBorderThemePadding"),
            Text(Layoutable.MaxWidthProperty, "ToolTipContentMaxWidth"),
            Text(TemplatedControl.CornerRadiusProperty, "OverlayCornerRadius"),
            new Setter(Visual.OpacityProperty, 0.0),
            new Setter(Animatable.TransitionsProperty, new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromSeconds(.15) } }),
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ToolTip>((_, scope) =>
            {
                var presenter = Named(new ContentPresenter(), "PART_ContentPresenter", scope);
                Bound(presenter, Layoutable.MaxWidthProperty, Layoutable.MaxWidthProperty);
                Bound(presenter, ContentPresenter.ContentProperty, ContentControl.ContentProperty);
                Bound(presenter, ContentPresenter.ContentTemplateProperty, ContentControl.ContentTemplateProperty);
                Bound(presenter, TextBlock.LetterSpacingProperty, TemplatedControl.LetterSpacingProperty);
                TextBlock.SetTextWrapping(presenter, TextWrapping.Wrap);
                var border = Named(new Border { Child = presenter }, "PART_LayoutRoot", scope);
                Bound(border, Border.BorderThicknessProperty, TemplatedControl.BorderThicknessProperty);
                Bound(border, Border.BackgroundProperty, TemplatedControl.BackgroundProperty);
                Bound(border, Border.BorderBrushProperty, TemplatedControl.BorderBrushProperty);
                Bound(border, Decorator.PaddingProperty, TemplatedControl.PaddingProperty);
                Bound(border, Border.CornerRadiusProperty, TemplatedControl.CornerRadiusProperty);
                return border;
            })));
        theme.Children.Add(Nested(x => x.Nesting().Class(":open"), new Setter(Visual.OpacityProperty, 1.0)));
        return theme;
    }
}
