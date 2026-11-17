using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HandheldCompanion.Controls
{
    /// <summary>
    /// Keeps top navigation items together, hiding their labels when the complete header does not fit.
    /// </summary>
    public class AdaptiveNavigationView : NavigationView
    {
        private static readonly DependencyPropertyKey IsIconOnlyPropertyKey =
            DependencyProperty.RegisterAttachedReadOnly(
                nameof(IsIconOnly), typeof(bool), typeof(AdaptiveNavigationView),
                new FrameworkPropertyMetadata(false,
                    FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty IsIconOnlyProperty = IsIconOnlyPropertyKey.DependencyProperty;

        public static readonly DependencyProperty TopNavItemsAlignmentProperty =
            DependencyProperty.Register(
                nameof(TopNavItemsAlignment), typeof(HorizontalAlignment), typeof(AdaptiveNavigationView),
                new FrameworkPropertyMetadata(HorizontalAlignment.Left, FrameworkPropertyMetadataOptions.AffectsMeasure,
                    OnTopNavItemsAlignmentChanged));

        public bool IsIconOnly => (bool)GetValue(IsIconOnlyProperty);

        public static bool GetIsIconOnly(DependencyObject element) => (bool)element.GetValue(IsIconOnlyProperty);

        public HorizontalAlignment TopNavItemsAlignment
        {
            get => (HorizontalAlignment)GetValue(TopNavItemsAlignmentProperty);
            set => SetValue(TopNavItemsAlignmentProperty, value);
        }

        private FrameworkElement? _root;
        private FrameworkElement? _topNavArea;
        private ItemsRepeater? _itemsHost;
        private SplitView? _splitView;
        private ScrollViewer? _itemsScroller;
        private double _rootMaxWidth;

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            _root = GetTemplateChild("RootGrid") as FrameworkElement;
            _rootMaxWidth = _root?.MaxWidth ?? double.PositiveInfinity;
            _topNavArea = GetTemplateChild("TopNavArea") as FrameworkElement;
            _itemsHost = GetTemplateChild("TopNavMenuItemsHost") as ItemsRepeater;
            _splitView = GetTemplateChild("RootSplitView") as SplitView;
            _itemsScroller = null;
            if (_itemsHost?.Layout is StackLayout layout)
                layout.DisableVirtualization = true;

            SetValue(IsIconOnlyPropertyKey, false);

            if (_topNavArea is not null)
                _topNavArea.HorizontalAlignment = HorizontalAlignment.Stretch;

            if (GetTemplateChild("TopNavBorder") is FrameworkElement border)
                border.HorizontalAlignment = HorizontalAlignment.Stretch;

            if (GetTemplateChild("TopNavGrid") is Grid grid && grid.ColumnDefinitions.Count > 3)
            {
                grid.ColumnDefinitions[3].Width = new GridLength(1, GridUnitType.Star);
                if (grid.ColumnDefinitions.Count > 5)
                {
                    // The default template reserves a second stretch slot for custom pane content.
                    grid.ColumnDefinitions[5].Width = GridLength.Auto;
                    grid.ColumnDefinitions[5].MinWidth = 0;
                }
            }

            ApplyItemsAlignment();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            // The unused left pane otherwise gives the default SplitView a 320-DIP width floor.
            _splitView?.SetCurrentValue(SplitView.OpenPaneLengthProperty,
                PaneDisplayMode == NavigationViewPaneDisplayMode.Top ? 0.0 : OpenPaneLength);

            if (_root is null || _topNavArea is null || PaneDisplayMode != NavigationViewPaneDisplayMode.Top)
            {
                SetValue(IsIconOnlyPropertyKey, false);
                if (_root is not null)
                    _root.MaxWidth = _rootMaxWidth;

                return base.MeasureOverride(availableSize);
            }

            double width = Math.Min(availableSize.Width, _rootMaxWidth);

            // Measure every label, including newly added or localized items, independently of compact mode.
            SetValue(IsIconOnlyPropertyKey, false);
            _root.MaxWidth = width;
            _root.InvalidateMeasure();
            // Synchronize the native primary list and realize new items before probing the header.
            base.MeasureOverride(new Size(double.PositiveInfinity, availableSize.Height));

            // Explicit resource lookup crosses the non-Control label's template boundary; implicit lookup does not.
            if (_itemsHost is not null)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(_itemsHost); i++)
                {
                    if (VisualTreeHelper.GetChild(_itemsHost, i) is NavigationViewItem item &&
                        item.Template.FindName("NavigationViewItemPresenter", item) is Control presenter &&
                        presenter.Template.FindName("ContentPresenter", presenter) is FrameworkElement label &&
                        label.ReadLocalValue(StyleProperty) == DependencyProperty.UnsetValue)
                    {
                        label.SetResourceReference(StyleProperty, "AdaptiveNavigationLabelStyle");
                    }
                }
            }

            for (DependencyObject? parent = _itemsHost; parent is UIElement element; parent = VisualTreeHelper.GetParent(parent))
            {
                element.InvalidateMeasure();
                if (ReferenceEquals(parent, _topNavArea))
                    break;
            }
            _topNavArea.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            SetValue(IsIconOnlyPropertyKey, _topNavArea.DesiredSize.Width > width);

            if (_itemsScroller is null)
            {
                for (DependencyObject? parent = _itemsHost; parent is not null; parent = VisualTreeHelper.GetParent(parent))
                {
                    if (parent is ScrollViewer scroller)
                    {
                        _itemsScroller = scroller;
                        break;
                    }
                }
            }
            _itemsScroller?.SetCurrentValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,
                IsIconOnly ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden);

            // NavigationView's infinite-width path keeps every item in the primary list.
            // Only its template root is constrained, so the content/frame still receives the real width.
            _root.MaxWidth = width;
            _root.InvalidateMeasure();
            return base.MeasureOverride(new Size(double.PositiveInfinity, availableSize.Height));
        }

        private static void OnTopNavItemsAlignmentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((AdaptiveNavigationView)d).ApplyItemsAlignment();
        }

        private void ApplyItemsAlignment()
        {
            if (_itemsHost is not null)
                _itemsHost.HorizontalAlignment = TopNavItemsAlignment;
        }
    }
}