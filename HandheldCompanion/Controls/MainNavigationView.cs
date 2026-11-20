using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HandheldCompanion.Controls
{
    public sealed class MainNavigationView : NavigationView
    {
        private FrameworkElement? _root;
        private double _rootMaxWidth;

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            _root = GetTemplateChild("RootGrid") as FrameworkElement;
            _rootMaxWidth = _root?.MaxWidth ?? double.PositiveInfinity;

            if (GetTemplateChild("TopNavArea") is FrameworkElement area)
                area.HorizontalAlignment = HorizontalAlignment.Stretch;

            if (GetTemplateChild("TopNavBorder") is Border border)
            {
                border.HorizontalAlignment = HorizontalAlignment.Stretch;
                border.Padding = new Thickness(0, 48, 0, 0);
                border.Background = Brushes.Transparent;
            }

            if (GetTemplateChild("TopNavGrid") is Grid grid && grid.ColumnDefinitions.Count > 5)
            {
                grid.ColumnDefinitions[3].Width = new GridLength(1, GridUnitType.Star);
                grid.ColumnDefinitions[5].Width = GridLength.Auto;
                grid.ColumnDefinitions[5].MinWidth = 0;
            }

            if (GetTemplateChild("TopNavMenuItemsHost") is ItemsRepeater items)
            {
                items.HorizontalAlignment = HorizontalAlignment.Center;
                if (items.Layout is StackLayout layout)
                    layout.DisableVirtualization = true;

                for (DependencyObject? parent = items; parent is not null; parent = VisualTreeHelper.GetParent(parent))
                {
                    if (parent is ScrollViewer scroller)
                    {
                        scroller.SetCurrentValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
                        break;
                    }
                }
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            if (_root is null || PaneDisplayMode != NavigationViewPaneDisplayMode.Top)
            {
                if (_root is not null)
                    _root.MaxWidth = _rootMaxWidth;

                return base.MeasureOverride(availableSize);
            }

            // Keep every item in the primary list while constraining the actual header and page width.
            _root.MaxWidth = Math.Min(availableSize.Width, _rootMaxWidth);
            _root.InvalidateMeasure();
            return base.MeasureOverride(new Size(double.PositiveInfinity, availableSize.Height));
        }
    }
}
