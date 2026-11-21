using HandheldCompanion.Platforms;
using HandheldCompanion.Utils;
using HandheldCompanion.ViewModels;
using HandheldCompanion.Views.Pages.Library;
using iNKORE.UI.WPF.Modern.Controls;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Navigation;
using System.Windows.Threading;

using Control = System.Windows.Controls.Control;
using Page = System.Windows.Controls.Page;
using ScrollViewer = System.Windows.Controls.ScrollViewer;

namespace HandheldCompanion.Views.Pages;

public partial class LibraryPage : Page
{
    private LibraryPageViewModel? ViewModel => DataContext as LibraryPageViewModel;
    private ScrollViewer? hostScrollViewer;

    public LibraryPage()
    {
        Tag = "about";
        DataContext = new LibraryPageViewModel();
        InitializeComponent();

        Loaded += LibraryPage_Loaded;
        Unloaded += LibraryPage_Unloaded;

        if (ViewModel is { } vm)
        {
            vm.BackAvailabilityChanged += LibraryPageViewModel_BackAvailabilityChanged;
            vm.FocusedProfileReplacing += LibraryPageViewModel_FocusedProfileReplacing;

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
            vm.ClearFocusedProfile();

            if (vm is INotifyPropertyChanged inpc)
                inpc.PropertyChanged -= LibraryPageViewModel_PropertyChanged;
        }
    }

    private void LibraryPage_Loaded(object sender, RoutedEventArgs e)
    {
        ProfileSearchBox.DataContext = Window.GetWindow(this)?.DataContext;
        DetachHostScrollViewer();
        hostScrollViewer = WPFUtils.FindParent<ScrollViewer>(this);

        if (hostScrollViewer is null)
            return;

        hostScrollViewer.SizeChanged += HostScrollViewer_SizeChanged;
        UpdateViewportHeight();
    }

    private void LibraryPage_Unloaded(object sender, RoutedEventArgs e)
    {
        DetachHostScrollViewer();
    }

    private void HostScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateViewportHeight();
    }

    private void RecentGamesItems_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is not DependencyObject focusedElement)
            return;

        var container = System.Windows.Controls.ItemsControl.ContainerFromElement(RecentGamesItems, focusedElement);
        if (container is null)
            return;

        int index = RecentGamesItems.ItemContainerGenerator.IndexFromContainer(container);
        if (index >= 0 && RecentGamesPager.SelectedPageIndex != index)
            RecentGamesPager.SelectedPageIndex = index;
    }

    private void RecentGamesPager_SelectedIndexChanged(object sender, object e)
    {
        if (sender is not PipsPager pager || !pager.IsLoaded || pager.SelectedPageIndex < 0 ||
            pager.SelectedPageIndex >= RecentGamesItems.Items.Count)
            return;

        if (RecentGamesItems.ItemContainerGenerator.ContainerFromIndex(pager.SelectedPageIndex) is FrameworkElement container)
        {
            container.BringIntoView();
            if (!container.IsKeyboardFocusWithin)
                container.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    private void UpdateViewportHeight()
    {
        if (ViewModel is { } vm && hostScrollViewer is not null)
            vm.ViewportHeight = hostScrollViewer.ActualHeight;
    }

    private void DetachHostScrollViewer()
    {
        hostScrollViewer?.SizeChanged -= HostScrollViewer_SizeChanged;

        hostScrollViewer = null;
    }

    private void LibraryPageViewModel_FocusedProfileReplacing(ProfileViewModel removedProfile, ProfileViewModel? replacement)
    {
        FrameworkElement? removedContainer = RecentGamesItems.ItemContainerGenerator.ContainerFromItem(removedProfile) as FrameworkElement;
        if (removedContainer?.IsKeyboardFocusWithin != true)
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

            SortComboBox.Focus();
        }, DispatcherPriority.ApplicationIdle);
    }

    private void LibraryPageViewModel_BackAvailabilityChanged(bool canGoBack)
    {
    }

    private void LibraryPageViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryPageViewModel.SelectedNavigationItem) ||
            e.PropertyName == nameof(LibraryPageViewModel.NavigationViewSelectedItem))
        {
            NavigateToSelectedPage();
        }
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

    private void ProfileSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        Profile? selectedProfile = (sender.Template?.FindName("SuggestionsList", sender) as System.Windows.Controls.ListView)?.SelectedItem as Profile;
        Profile? profile = args.ChosenSuggestion as Profile ?? selectedProfile ?? sender.ItemsSource?.OfType<Profile>().FirstOrDefault();
        if (profile is null || Window.GetWindow(this) is not MainWindow mainWindow)
            return;

        MainWindow.profilesPage.viewModel.SelectProfileFromToast(profile);
        mainWindow.NavigateToPage("ProfilesPage");
        sender.Text = profile.Name;
        sender.IsSuggestionListOpen = false;
    }

    private void navView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not NavigationViewItem navItem || navItem.Tag is not string key)
            return;

        ViewModel?.SelectNavigationItemByKey(key);
    }

    public void UpdateFocusedProfile(ProfileViewModel profile, DependencyObject focusedElement)
    {
        if (System.Windows.Controls.ItemsControl.ContainerFromElement(RecentGamesItems, focusedElement) is not null)
            ViewModel?.UpdateFocusedProfile(profile);
        else
            ViewModel?.ClearFocusedProfile();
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
