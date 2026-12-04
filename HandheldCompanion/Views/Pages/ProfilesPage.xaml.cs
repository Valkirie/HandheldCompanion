using HandheldCompanion.Actions;
using HandheldCompanion.Helpers;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using HandheldCompanion.ViewModels;
using HandheldCompanion.Views.Pages.Profiles;
using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Page = System.Windows.Controls.Page;
using ScrollChangedEventArgs = System.Windows.Controls.ScrollChangedEventArgs;
using ScrollViewer = System.Windows.Controls.ScrollViewer;

namespace HandheldCompanion.Views.Pages;

/// <summary>
///     Interaction logic for Profiles.xaml
/// </summary>
public partial class ProfilesPage : Page
{
    private static ProfilesPage? instance;

    // Legacy property for backward compatibility - delegates to ViewModel
    public static Profile? selectedProfile => instance?.viewModel?.SelectedProfile;

    private readonly SettingsMode0 page0 = new("SettingsMode0");
    private readonly SettingsMode1 page1 = new("SettingsMode1");

    public ProfilesPageViewModel viewModel;
    private ScrollViewer? hostScrollViewer;
    private double expandedHeaderHeight;
    private bool useFocusForHero;

    public ProfilesPage(string Tag) : this()
    {
        this.Tag = Tag;
    }

    public ProfilesPage()
    {
        instance = this;
        viewModel = new ProfilesPageViewModel(this);
        DataContext = viewModel;
        InitializeComponent();
        viewModel.PropertyChanged += ProfilesPageViewModel_PropertyChanged;

        // monitors and refresh rates may have changed while the page was hidden
        Loaded += ProfilesPage_Loaded;
        Unloaded += ProfilesPage_Unloaded;
        GotKeyboardFocus += ProfilesPage_GotKeyboardFocus;
        PreviewMouseDown += ProfilesPage_PreviewPointerInput;
        PreviewMouseWheel += ProfilesPage_PreviewPointerInput;
        PreviewTouchDown += ProfilesPage_PreviewPointerInput;

        // Subscribe to ViewModel events for UI operations
        viewModel.RequestCreateProfile += (s, e) => b_CreateProfile_Click(null, null);
        viewModel.RequestDeleteProfile += (s, profile) => b_DeleteProfile_Click(null, null);
        viewModel.RequestRenameProfile += (s, profile) => b_ProfileRename_Click(null, null);
        viewModel.RequestCreateSubProfile += (s, e) => b_SubProfileCreate_Click(null, null);
        viewModel.RequestDeleteSubProfile += (s, profile) => b_SubProfileDelete_Click(null, null);
        viewModel.RequestRenameSubProfile += (s, profile) => b_SubProfileRename_Click(null, null);
        viewModel.RequestOpenControllerLayout += (s, template) =>
        {
            MainWindow.layoutPage.UpdateLayoutTemplate(template);
            MainWindow.NavView_Navigate(MainWindow.layoutPage);
        };
        viewModel.RequestOpenPowerProfile += (s, powerProfile) =>
        {
            if (MainWindow.performancePage is null)
                return;

            MainWindow.performancePage.SelectionChanged(powerProfile);
            MainWindow.GetCurrent().NavigateToPage("PerformancePage");
        };
        viewModel.RequestOpenAdditionalSettings += (s, e) => b_AdditionalSettings_Click(null, null);
        viewModel.RequestShowLibraryDialog += async (s, e) =>
        {
            if (IGGBDialog.Content is FrameworkElement content)
                content.DataContext = viewModel;
            try { await IGGBDialog.ShowAsync(); } catch { }
        };
    }

    public void Dispose()
    {
        DetachHostScrollViewer();
        viewModel.PropertyChanged -= ProfilesPageViewModel_PropertyChanged;
        viewModel.Close();
        page0.Dispose();
        page1.Dispose();
    }

    private void ProfilesPage_Loaded(object sender, RoutedEventArgs e)
    {
        viewModel.RefreshDisplayState();
        DetachHostScrollViewer();
        hostScrollViewer = WPFUtils.FindParent<ScrollViewer>(this);
        if (hostScrollViewer is not null)
        {
            hostScrollViewer.SizeChanged += HostScrollViewer_SizeChanged;
            viewModel.ViewportHeight = hostScrollViewer.ActualHeight;
        }
        if (!useFocusForHero)
            ApplyScrollPosition(viewModel, ProfileSettingsScrollViewer);
    }

    private void ProfilesPage_Unloaded(object sender, RoutedEventArgs e)
    {
        ProfileLogoImage.BeginAnimation(HeightProperty, null);
        DetachHostScrollViewer();
    }

    private void ProfilesPageViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ProfilesPageViewModel.IsCompactHero) &&
            e.PropertyName != nameof(ProfilesPageViewModel.ExpandedHeroHeight))
            return;

        UIHelper.TryBeginInvoke(() =>
        {
            if (!IsLoaded)
                return;

            double targetHeight = viewModel.IsCompactHero ? 72 : viewModel.ExpandedHeroHeight;
            LibraryPage.AnimateHeroValue(ProfileLogoImage, HeightProperty, ProfileLogoImage.ActualHeight, targetHeight);
        });
    }

    private void DetachHostScrollViewer()
    {
        if (hostScrollViewer is not null)
            hostScrollViewer.SizeChanged -= HostScrollViewer_SizeChanged;
        hostScrollViewer = null;
    }

    private void HostScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        viewModel.ViewportHeight = e.NewSize.Height;
    }

    private void ProfileSettingsScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (IsLoaded && !useFocusForHero && ReferenceEquals(e.OriginalSource, ProfileSettingsScrollViewer))
            ApplyScrollPosition(viewModel, ProfileSettingsScrollViewer);
    }

    private void ProfilesPage_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed || AreAnyTouchesOver)
            return;

        if (ProfileHeader.IsKeyboardFocusWithin)
        {
            useFocusForHero = true;
            viewModel.IsCompactHero = false;
        }
        else if (ProfileSettingsScrollViewer.IsKeyboardFocusWithin)
        {
            useFocusForHero = true;
            viewModel.IsCompactHero = true;
        }
    }

    private void ProfilesPage_PreviewPointerInput(object sender, InputEventArgs e)
    {
        useFocusForHero = false;
        if (e is MouseWheelEventArgs)
            ApplyScrollPosition(viewModel, ProfileSettingsScrollViewer);
    }

    internal static void ApplyScrollPosition(ProfilesPageViewModel vm, ScrollViewer settings)
    {
        vm.IsCompactHero = settings.VerticalOffset > 0;
    }

    private void ProfileHeader_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        viewModel.HeroHeight = e.NewSize.Height;
        if (!viewModel.IsCompactHero || viewModel.SelectedProfile?.Default == true)
            expandedHeaderHeight = e.NewSize.Height;

        // Preserve the scroll range when the header shrinks, including near the bottom.
        CompactHeaderSpacer.Height = Math.Max(0, expandedHeaderHeight - e.NewSize.Height);
    }

    private void FlipView_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
    }

    private void ArtworkFlipView_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FlipView flipView)
            return;

        flipView.ApplyTemplate();
        foreach (string part in new[] { "PART_BackButton", "PART_ForwardButton", "PART_UpButton", "PART_DownButton" })
        {
            if (flipView.Template.FindName(part, flipView) is System.Windows.Controls.Button button)
            {
                // FlipView resets Visibility on input, and its template ignores NavigationButtonStyle.
                button.Template = null;
                button.Focusable = false;
                button.IsTabStop = false;
                button.IsHitTestVisible = false;
            }
        }
    }

    private void ArtworkPrevious_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FlipView flipView })
            flipView.GoBack();
    }

    private void ArtworkNext_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FlipView flipView })
            flipView.GoForward();
    }

    private void LibrarySearchField_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        if (viewModel.RefreshLibrary.CanExecute(null))
            viewModel.RefreshLibrary.Execute(null);
    }

    // Navigation and dialog events that cannot be bound
    public async void b_CreateProfile_Click(object? sender, RoutedEventArgs? e)
    {
        try
        {
            string? path = string.Empty;
            string arguments = string.Empty;
            string name = string.Empty;

            FileUtils.CommonFileDialog(out path, out arguments, out name);
            if (string.IsNullOrEmpty(path))
                return;

            Profile profile = new Profile(path);
            profile.Arguments = arguments;
            if (!string.IsNullOrEmpty(arguments) && !string.IsNullOrWhiteSpace(name))
                profile.Name = name.Trim();

            bool exists = false;
            Profile parentProfile = ManagerFactory.profileManager.GetProfileFromPath(path, true, true);
            if (parentProfile is not null && !parentProfile.Default)
            {
                var dialogTask = new Dialog(MainWindow.GetCurrent())
                {
                    Title = string.Format(Properties.Resources.ProfilesPage_AreYouSureOverwrite1, parentProfile.Name),
                    Content = string.Format(Properties.Resources.ProfilesPage_AreYouSureOverwrite2, parentProfile.Name),
                    CloseButtonText = Properties.Resources.ProfilesPage_Cancel,
                    PrimaryButtonText = Properties.Resources.ProfilesPage_Yes,
                    SecondaryButtonText = Properties.Resources.ProfilesPage_AreYouSureOverwriteSecondary,
                    DefaultButton = ContentDialogButton.Close
                }.ShowAsync();

                await dialogTask;

                switch (dialogTask.Result)
                {
                    case ContentDialogResult.Primary:
                        // Overwrite the existing identity and file, preserving its subprofiles.
                        profile.Guid = parentProfile.Guid;
                        profile.FileName = parentProfile.FileName;
                        exists = false;
                        break;
                    case ContentDialogResult.Secondary:
                        {
                            Profile mainProfile = ManagerFactory.profileManager.GetProfileFromPath(path, true, true);
                            profile.IsSubProfile = true;
                            profile.ParentGuid = mainProfile.Guid;
                            exists = false;
                        }
                        break;
                    default:
                        exists = true;
                        break;
                }
            }

            if (!exists)
                ManagerFactory.profileManager.UpdateOrCreateProfile(profile, UpdateSource.Creation);
        }
        catch (Exception ex)
        {
            LogManager.LogError(ex.Message);
        }
    }

    public void b_AdditionalSettings_Click(object? sender, RoutedEventArgs? e)
    {
        if (viewModel.SelectedProfile is null)
            return;

        if (!viewModel.SelectedProfile.Layout.GyroLayout.TryGetValue(AxisLayoutFlags.Gyroscope, out IActions? currentAction))
            return;

        switch (((GyroActions)currentAction).MotionInput)
        {
            default:
                page0.SetProfile();
                MainWindow.NavView_Navigate(page0);
                break;
            case MotionInput.JoystickSteering:
                page1.SetProfile();
                MainWindow.NavView_Navigate(page1);
                break;
        }
    }

    public void PowerProfile_Selected(PowerProfile powerProfile, bool AC)
    {
        viewModel.PowerProfile_Selected(powerProfile, AC);
    }

    public async void b_DeleteProfile_Click(object? sender, RoutedEventArgs? e)
    {
        if (viewModel.SelectedProfile is null)
            return;

        var dialogTask = new Dialog(MainWindow.GetCurrent())
        {
            Title = string.Format(Properties.Resources.ProfilesPage_AreYouSureDelete1, viewModel.SelectedMainProfile.Name),
            Content = Properties.Resources.ProfilesPage_AreYouSureDelete2,
            CloseButtonText = Properties.Resources.ProfilesPage_Cancel,
            PrimaryButtonText = Properties.Resources.ProfilesPage_Delete,
            DefaultButton = ContentDialogButton.Primary
        }.ShowAsync();

        await dialogTask;

        switch (dialogTask.Result)
        {
            case ContentDialogResult.Primary:
                ManagerFactory.profileManager.DeleteProfile(viewModel.SelectedMainProfile);
                break;
        }
    }

    public void ControllerSettingsButton_Click(object? sender, RoutedEventArgs? e)
    {
        if (viewModel.SelectedProfile is null)
            return;

        var selectedTemplate = new LayoutTemplate(viewModel.SelectedProfile.Layout)
        {
            Name = viewModel.SelectedProfile.LayoutTitle,
            Description = Properties.Resources.ProfilesPage_Layout_Desc,
            Author = Environment.UserName,
            Executable = viewModel.SelectedProfile.Executable,
            Product = viewModel.SelectedProfile.Name,
        };

        MainWindow.layoutPage.UpdateLayoutTemplate(selectedTemplate);
        MainWindow.NavView_Navigate(MainWindow.layoutPage);
    }

    public void b_SubProfileCreate_Click(object? sender, RoutedEventArgs? e)
    {
        if (viewModel.SelectedMainProfile is null)
            return;

        Profile newSubProfile = (Profile)viewModel.SelectedMainProfile.Clone();
        newSubProfile.Name = Properties.Resources.ProfilesPage_NewSubProfile;
        newSubProfile.Guid = Guid.NewGuid();
        newSubProfile.IsSubProfile = true;
        newSubProfile.ParentGuid = viewModel.SelectedMainProfile.Guid;

        ManagerFactory.profileManager.UpdateOrCreateProfile(newSubProfile, UpdateSource.Creation);
    }

    public async void b_SubProfileDelete_Click(object? sender, RoutedEventArgs? e)
    {
        // Use ViewModel instead of direct control access
        if (viewModel.SelectedProfile == null || !viewModel.SelectedProfile.IsSubProfile)
            return;

        Profile subProfile = viewModel.SelectedProfile;

        var dialogTask = new Dialog(MainWindow.GetCurrent())
        {
            Title = string.Format(Properties.Resources.ProfilesPage_AreYouSureDelete1, subProfile.Name),
            Content = Properties.Resources.ProfilesPage_AreYouSureDelete2,
            CloseButtonText = Properties.Resources.ProfilesPage_Cancel,
            PrimaryButtonText = Properties.Resources.ProfilesPage_Delete,
            DefaultButton = ContentDialogButton.Primary
        }.ShowAsync();

        await dialogTask;

        switch (dialogTask.Result)
        {
            case ContentDialogResult.Primary:
                ManagerFactory.profileManager.DeleteProfile(subProfile);
                break;
        }
    }

    public async void b_SubProfileRename_Click(object? sender, RoutedEventArgs? e)
    {
        SubProfileNameTextBox.Text = viewModel.SelectedProfile?.Name ?? "";
        try { await SubProfileRenameDialog.ShowAsync(); } catch { }
    }

    private void SubProfileRenameDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (viewModel.SelectedProfile is null)
            return;

        string name = SubProfileNameTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            args.Cancel = true;
            return;
        }

        viewModel.SelectedProfile.Name = name;
        viewModel.SubmitProfile();
    }

    private void SubProfileRenameDialog_CloseButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        SubProfileNameTextBox.Text = viewModel.SelectedProfile?.Name ?? "";
    }

    private void ProfileRenameDialog_CloseButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ProfileNameTextBox.Text = viewModel.SelectedMainProfile?.Name ?? "";
    }

    private void ProfileRenameDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (viewModel.SelectedMainProfile is null)
            return;

        string name = ProfileNameTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            args.Cancel = true;
            return;
        }

        viewModel.SelectedMainProfile.Name = name;
        viewModel.SubmitProfile();
    }

    public async void b_ProfileRename_Click(object? sender, RoutedEventArgs? e)
    {
        ProfileNameTextBox.Text = viewModel.SelectedMainProfile?.Name ?? "";
        try { await ProfileRenameDialog.ShowAsync(); } catch { }
    }

    public static void SubmitProfile()
    {
        if (selectedProfile == null)
            return;

        ManagerFactory.profileManager.UpdateOrCreateProfile(selectedProfile, UpdateSource.ProfilesPage);
    }
}
