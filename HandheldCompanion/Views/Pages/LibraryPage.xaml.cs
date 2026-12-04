using HandheldCompanion.Platforms;
using HandheldCompanion.Utils;
using HandheldCompanion.ViewModels;
using HandheldCompanion.Views.Classes;
using HandheldCompanion.Views.Pages.Library;
using iNKORE.UI.WPF.Modern.Controls;
using System.ComponentModel;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using System.Windows.Threading;

using Control = System.Windows.Controls.Control;
using Page = System.Windows.Controls.Page;
using ScrollChangedEventArgs = System.Windows.Controls.ScrollChangedEventArgs;
using ScrollViewer = System.Windows.Controls.ScrollViewer;
using TextBlock = System.Windows.Controls.TextBlock;

namespace HandheldCompanion.Views.Pages;

public partial class LibraryPage : Page
{
    private static readonly Duration HeroTransitionDuration = new(System.TimeSpan.FromMilliseconds(200));
    private LibraryPageViewModel? ViewModel => DataContext as LibraryPageViewModel;
    private ScrollViewer? hostScrollViewer;
    private bool updatingRecentPager;

    public LibraryPage()
    {
        Tag = "about";
        DataContext = new LibraryPageViewModel();
        InitializeComponent();

        Loaded += LibraryPage_Loaded;
        Unloaded += LibraryPage_Unloaded;
        GotKeyboardFocus += LibraryPage_GotKeyboardFocus;

        if (ViewModel is { } vm)
        {
            vm.BackAvailabilityChanged += LibraryPageViewModel_BackAvailabilityChanged;
            vm.FocusedProfileReplacing += LibraryPageViewModel_FocusedProfileReplacing;
            vm.RecentGames.CollectionChanged += RecentGames_CollectionChanged;

            if (vm is INotifyPropertyChanged inpc)
                inpc.PropertyChanged += LibraryPageViewModel_PropertyChanged;
        }

        navView.SelectedItem = ViewModel?.NavigationViewSelectedItem;
        NavigateToSelectedPage();
    }

    public LibraryPage(string Tag) : this()
    {
        this.Tag = Tag;
    }

    public void Dispose()
    {
        DetachHostScrollViewer();

        if (ViewModel is { } vm)
        {
            vm.BackAvailabilityChanged -= LibraryPageViewModel_BackAvailabilityChanged;
            vm.FocusedProfileReplacing -= LibraryPageViewModel_FocusedProfileReplacing;
            vm.RecentGames.CollectionChanged -= RecentGames_CollectionChanged;
            vm.ClearFocusedProfile();

            if (vm is INotifyPropertyChanged inpc)
                inpc.PropertyChanged -= LibraryPageViewModel_PropertyChanged;
        }
    }

    private void LibraryPage_Loaded(object sender, RoutedEventArgs e)
    {
        DetachHostScrollViewer();
        hostScrollViewer = WPFUtils.FindParent<ScrollViewer>(this);

        if (hostScrollViewer is null)
            return;

        hostScrollViewer.SizeChanged += HostScrollViewer_SizeChanged;
        UpdateViewportHeight();
        SynchronizeRecentPager();
        UpdateHeroForScrollPosition();
    }

    private void LibraryPage_Unloaded(object sender, RoutedEventArgs e)
    {
        GameHero.BeginAnimation(HeightProperty, null);
        HeroTitle.BeginAnimation(TextBlock.FontSizeProperty, null);
        HeroLogoImage.BeginAnimation(MaxHeightProperty, null);
        HeroDetails.BeginAnimation(MarginProperty, null);
        DetachHostScrollViewer();
    }

    private void HostScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateViewportHeight();
        QueueFocusedGameReveal();
    }

    private void QueueFocusedGameReveal()
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (IsLoaded && Window.GetWindow(this) is GamepadWindow window)
                window.RevealFocusedControl(this);
        }, DispatcherPriority.Loaded);
    }

    private void LibraryPage_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is FrameworkElement element &&
            (element.Tag as ProfileViewModel ?? element.DataContext as ProfileViewModel) is { } profile)
            UpdateFocusedProfile(profile, element);
    }

    private void UpdateViewportHeight()
    {
        if (ViewModel is { } vm && hostScrollViewer is not null)
            vm.ViewportHeight = hostScrollViewer.ActualHeight;
    }

    private void LibraryScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, LibraryScrollViewer))
            UpdateHeroForScrollPosition();
    }

    private void UpdateHeroForScrollPosition()
    {
        if (!IsLoaded || ViewModel is not { } vm || LibraryScrollViewer.ViewportHeight <= 0)
            return;

        vm.IsCompactHero = ShouldUseCompactHero(vm.HasRecentGames, LibraryScrollViewer.VerticalOffset,
            LibraryScrollViewer.ViewportHeight, GameHero.ActualHeight, vm.ExpandedHeroHeight, RecentGamesSection.MaxHeight);
    }

    internal static bool ShouldUseCompactHero(bool hasRecentGames, double verticalOffset, double viewportHeight,
        double currentHeroHeight, double expandedHeroHeight, double recentMaxHeight)
    {
        // Use the expanded viewport so the hero animation cannot move its own scroll threshold.
        double expandedViewport = viewportHeight + currentHeroHeight - expandedHeroHeight;
        double recentHeight = System.Math.Min(recentMaxHeight, System.Math.Max(0, expandedViewport));
        return !hasRecentGames || (verticalOffset > 0 && verticalOffset >= recentHeight / 2);
    }

    private void DetachHostScrollViewer()
    {
        hostScrollViewer?.SizeChanged -= HostScrollViewer_SizeChanged;

        hostScrollViewer = null;
    }

    private void LibraryPageViewModel_FocusedProfileReplacing(ProfileViewModel removedProfile, ProfileViewModel? replacement)
    {
        FrameworkElement? removedContainer = RecentGamesItems.ItemContainerGenerator.ContainerFromItem(removedProfile) as FrameworkElement;
        bool focusedRemovedProfile = Keyboard.FocusedElement is FrameworkElement focusedElement &&
            ReferenceEquals(focusedElement.Tag as ProfileViewModel ?? focusedElement.DataContext as ProfileViewModel, removedProfile);
        if (removedContainer?.IsKeyboardFocusWithin != true && !focusedRemovedProfile)
            return;

        IInputElement? previousFocus = Keyboard.FocusedElement;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded || Window.GetWindow(this)?.IsActive != true)
                return;

            // Leave focus alone if another control gained it while removal and layout were settling.
            if (Keyboard.FocusedElement is Control currentControl && !ReferenceEquals(currentControl, previousFocus)
                && currentControl.Focusable && currentControl.IsVisible && currentControl.IsEnabled)
                return;

            if (replacement == null || ViewModel?.RecentGames.Contains(replacement) != true)
                replacement = ViewModel?.RecentGames.FirstOrDefault();

            if (replacement != null && RecentGamesItems.ItemContainerGenerator.ContainerFromItem(replacement) is FrameworkElement nextContainer)
            {
                nextContainer.BringIntoView();
                if (nextContainer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
                    return;
            }

            if (ViewModel?.FocusedProfile is not null && HeroPlayButton.Focus())
                return;

            SortComboBox.Focus();
        }, DispatcherPriority.ApplicationIdle);
    }

    private void LibraryPageViewModel_BackAvailabilityChanged(bool canGoBack)
    {
    }

    private void LibraryPageViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryPageViewModel.FocusedProfile))
            SynchronizeRecentPager();
        if (e.PropertyName == nameof(LibraryPageViewModel.HeroHeight) && IsLoaded && ViewModel is { } vm)
        {
            AnimateHeroTransition(GameHero, HeroTitle, HeroLogoImage, HeroDetails, vm.HeroHeight, vm.IsCompactHero);
        }

        if (e.PropertyName == nameof(LibraryPageViewModel.SelectedNavigationItem) ||
            e.PropertyName == nameof(LibraryPageViewModel.NavigationViewSelectedItem))
        {
            NavigateToSelectedPage();
        }
    }

    private void RecentGames_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            SynchronizeRecentPager();
            UpdateHeroForScrollPosition();
        }, DispatcherPriority.Loaded);
    }

    private void SynchronizeRecentPager()
    {
        if (ViewModel is not { } vm || vm.RecentGames.Count == 0)
            return;

        int index = vm.FocusedProfile is { } profile ? vm.RecentGames.IndexOf(profile) : -1;
        if (index < 0)
            index = System.Math.Clamp(RecentGamesPager.SelectedPageIndex, 0, vm.RecentGames.Count - 1);

        updatingRecentPager = true;
        try
        {
            RecentGamesPager.SelectedPageIndex = index;
        }
        finally
        {
            updatingRecentPager = false;
        }
    }

    private void RecentGamesPager_SelectedIndexChanged(object sender, object e)
    {
        if (updatingRecentPager || !IsLoaded || ViewModel is not { } vm ||
            RecentGamesPager.SelectedPageIndex < 0 || RecentGamesPager.SelectedPageIndex >= vm.RecentGames.Count)
            return;

        vm.UpdateFocusedProfile(vm.RecentGames[RecentGamesPager.SelectedPageIndex]);
        RevealRecentGame(RecentGamesPager.SelectedPageIndex);
    }

    private void RevealRecentGame(int index)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded || RecentGamesItems.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container)
                return;

            RevealRecentContainer(RecentGamesScrollViewer, container);
            LibraryScrollViewer.ScrollToTop();
        }, DispatcherPriority.Loaded);
    }

    internal static void RevealRecentContainer(ScrollViewer viewer, FrameworkElement container)
    {
        if (viewer.Content is not UIElement content || viewer.ViewportWidth <= 0)
            return;

        double left = container.TranslatePoint(new Point(), content).X;
        double right = left + container.ActualWidth;
        double offset = viewer.HorizontalOffset;
        double viewportRight = offset + viewer.ViewportWidth;

        if (left < offset && right > viewportRight)
            return;

        if (left < offset)
            viewer.ScrollToHorizontalOffset(left);
        else if (right > viewportRight)
            viewer.ScrollToHorizontalOffset(right - viewer.ViewportWidth);
    }

    private void RecentGames_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        e.Handled = true;
    }

    internal static void AnimateHeroTransition(FrameworkElement hero, TextBlock title, FrameworkElement logo,
        FrameworkElement details, double targetHeight, bool compact)
    {
        AnimateHeroValue(hero, HeightProperty, hero.ActualHeight, targetHeight);
        AnimateHeroValue(title, TextBlock.FontSizeProperty, title.FontSize, compact ? 22 : 42);
        AnimateHeroValue(logo, MaxHeightProperty, logo.MaxHeight, compact ? 120 : 220);
        Thickness targetMargin = compact ? new Thickness(0, 0, 16, 0) : new Thickness(0, 12, 16, 12);
        ThicknessAnimation animation = new(details.Margin, targetMargin, HeroTransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };
        details.BeginAnimation(MarginProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    internal static void AnimateHeroValue(FrameworkElement element, DependencyProperty property, double from, double target)
    {
        DoubleAnimation animation = new(from, target, HeroTransitionDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            FillBehavior = FillBehavior.Stop
        };
        element.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void NavigateToSelectedPage()
    {
        if (ViewModel?.SelectedNavigationItem is null)
            return;

        string targetKey = ViewModel.SelectedNavigationItem.Key;
        if (ContentFrame.Content is ILibraryRoutedPage currentPage && string.Equals(currentPage.NavigationKey, targetKey, System.StringComparison.Ordinal))
            return;

        Page nextPage = CreatePageForSelection(ViewModel.SelectedNavigationItem);
        ContentFrame.Navigate(nextPage);
    }

    public bool TryGoBack()
    {
        return ViewModel?.TryGoBack() ?? false;
    }

    public void NavView_Navigate(string navItemTag)
    {
        if (ViewModel?.SelectNavigationItemByKey(navItemTag) == true)
            NavigateToSelectedPage();
    }

    private void navView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not NavigationViewItem navItem || navItem.Tag is not string key)
            return;

        ViewModel?.SelectNavigationItemByKey(key);
    }

    public void UpdateFocusedProfile(ProfileViewModel profile, FrameworkElement source)
    {
        if (ViewModel is not { } vm)
            return;

        if (RecentGamesItems.IsAncestorOf(source))
        {
            int index = vm.RecentGames.IndexOf(profile);
            if (index >= 0 && source.IsKeyboardFocusWithin)
                RevealRecentGame(index);
        }
        else if (!ContentFrame.IsAncestorOf(source))
            return;

        vm.UpdateFocusedProfile(profile);
        SynchronizeRecentPager();
    }

    private void navView_Loaded(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            // The NavigationView may auto-select the first (disabled L2) item on load.
            // Restore the correct selection from the ViewModel.
            navView.SelectedItem = vm.NavigationViewSelectedItem;
        }

        NavigateToSelectedPage();
    }

    private Page CreatePageForSelection(LibraryNavigationItemViewModel selection)
    {
        return selection.Key switch
        {
            LibraryNavigationKeys.AllGames => new LibraryAllGamesPage(ViewModel!),
            LibraryNavigationKeys.Favorites => new LibraryFavoritesPage(ViewModel!),
            LibraryNavigationKeys.Collections => new LibraryCollectionsOverviewPage(ViewModel!),
            _ when selection.Kind == LibraryNavigationItemKind.Collection && selection.CollectionId.HasValue
                => new LibraryCollectionPage(ViewModel!, selection.CollectionId.Value),
            _ when selection.Kind == LibraryNavigationItemKind.Platform && selection.Platform is
                GamePlatform.BattleNet or
                GamePlatform.EADesktop or
                GamePlatform.Epic or
                GamePlatform.GOG or
                GamePlatform.MicrosoftStore or
                GamePlatform.Origin or
                GamePlatform.RiotGames or
                GamePlatform.Rockstar or
                GamePlatform.Steam or
                GamePlatform.UbisoftConnect
                => new LibraryPlatformPage(ViewModel!, selection.Platform),
            _ when selection.Kind == LibraryNavigationItemKind.Platform
                => new LibraryEmulatorPage(ViewModel!, selection.Platform),
            _ => new LibraryAllGamesPage(ViewModel!)
        };
    }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        if (e.Content is not ILibraryRoutedPage routedPage || ViewModel is null)
            return;

        ViewModel.SelectNavigationItemByKey(routedPage.NavigationKey);
    }
}
