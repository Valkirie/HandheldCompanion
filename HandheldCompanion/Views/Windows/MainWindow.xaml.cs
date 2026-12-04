using HandheldCompanion.Controllers;
using HandheldCompanion.Devices;
using HandheldCompanion.Helpers;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Notifications;
using HandheldCompanion.Shared;
using HandheldCompanion.UI;
using HandheldCompanion.Utils;
using HandheldCompanion.ViewModels;
using HandheldCompanion.Views.Classes;
using HandheldCompanion.Views.Pages;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;
using iNKORE.UI.WPF.Modern.Controls.Primitives;
using Nefarius.Utilities.DeviceManagement.PnP;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Shell;
using System.Windows.Threading;
using static HandheldCompanion.Managers.SystemManager;
using Control = System.Windows.Controls.Control;
using Page = System.Windows.Controls.Page;
using RadioButton = System.Windows.Controls.RadioButton;
using Timer = System.Timers.Timer;

namespace HandheldCompanion.Views;

/// <summary>
///     Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : GamepadWindow
{
    private const string LibraryKey = "LibraryPage";
    private const string ControllerKey = "ControllerPage";
    public override string HomePageKey => ManagerFactory.settingsManager.GetBoolean("LibraryPageEnabled") ? LibraryKey : ControllerKey;

    // devices vars
    private static IDevice CurrentDevice = null!;

    // page vars
    private static readonly Dictionary<string, Page> _pages = [];

    public static ControllerPage controllerPage = null!;
    public static DevicePage devicePage = null!;
    public static PerformancePage? performancePage;
    public static ProfilesPage profilesPage = null!;
    public static SettingsPage settingsPage = null!;
    public static AboutPage aboutPage = null!;
    public static OverlayPage overlayPage = null!;
    public static HotkeysPage hotkeysPage = null!;
    public static LayoutPage layoutPage = null!;
    public static NotificationsPage notificationsPage = null!;
    public static LibraryPage? libraryPage;
    public static LayoutItemPage layoutItemPage = null!;

    // overlay(s) vars
    private static MainWindow CurrentWindow;

    public static string CurrentPageName = string.Empty;

    private bool appClosing;
    private readonly NotifyIcon notifyIcon;
    private readonly ContextMenuStrip trayContextMenu;
    private bool NotifyInTaskbar;
    public string prevNavItemTag = string.Empty;
    private bool startupWindowReady;
    private bool startupStateApplied;
    private bool applyingStartupWindowState;
    private readonly WindowState startupWindowState;
    private WindowState? pendingWindowState;

    private Timer? shutdownTimer;
    private bool shutdownCompleted = false;

    // Track tray menu items for liked profiles
    private readonly Dictionary<Guid, ToolStripMenuItem> profileMenuItems = new();
    private ToolStripSeparator profileSeparator = null!;

    // Track tray menu items for pinned hotkeys
    private readonly Dictionary<ButtonFlags, ToolStripMenuItem> hotkeyMenuItems = new();
    private ToolStripSeparator hotkeySeparator = null!;

    private WindowState prevWindowState
    {
        get
        {
            return (WindowState)ManagerFactory.settingsManager.GetInt("MainWindowPrevState");
        }
        set
        {
            ManagerFactory.settingsManager.SetProperty("MainWindowPrevState", (int)value);
        }
    }

    private bool isFullscreen;
    private WindowState preFullscreenWindowState = WindowState.Normal;
    private WindowStyle preFullscreenWindowStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode preFullscreenResizeMode = ResizeMode.CanResize;
    private Rect preFullscreenBounds;
    private FullScreenExperienceMonitor fullScreenExperienceMonitor = null!;

    public static SplashScreenHost SplashScreen = null!;

    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_DISPLAYCHANGE = 0x007e;
    private const int WM_DEVICECHANGE = 0x0219;
    private const int TrayMenuMargin = 8;
    private const int TrayMenuCursorPadding = 20;

    private static bool StartMinimized => ManagerFactory.settingsManager.GetBoolean("StartMinimized");
    private static bool StartMaximized => ManagerFactory.settingsManager.GetBoolean("StartMaximized");

    public MainWindow(SplashScreenHost splashScreen, IDevice? currentDevice = null)
    {
        CurrentWindow = this;

        SplashScreen = splashScreen;
        DataContext = new MainWindowViewModel();

        UpdateSplashStatus("Loading interface...");

        // update theme
        ElementTheme currentTheme = (ElementTheme)ManagerFactory.settingsManager.GetInt("MainWindowTheme");
        ThemeManager.SetRequestedTheme(this, currentTheme);

        InitializeComponent();
        this.Tag = "MainWindow";

        // update Position and Size
        Height = (int)Math.Max(MinHeight, ManagerFactory.settingsManager.GetDouble("MainWindowHeight"));
        Width = (int)Math.Max(MinWidth, ManagerFactory.settingsManager.GetDouble("MainWindowWidth"));
        Left = Math.Min(SystemParameters.PrimaryScreenWidth - MinWidth, ManagerFactory.settingsManager.GetDouble("MainWindowLeft"));
        Top = Math.Min(SystemParameters.PrimaryScreenHeight - MinHeight, ManagerFactory.settingsManager.GetDouble("MainWindowTop"));

        WindowState savedState = (WindowState)ManagerFactory.settingsManager.GetInt("MainWindowState");
        if (!Enum.IsDefined(savedState))
            savedState = WindowState.Normal;
        startupWindowState = StartMinimized ? WindowState.Minimized : savedState;

        Visibility sideNavigationVisibility = navView.PaneDisplayMode == NavigationViewPaneDisplayMode.Top ? Visibility.Visible : Visibility.Collapsed;
        GamepadUINavigation.Visibility = navView.PaneDisplayMode != NavigationViewPaneDisplayMode.Top ? Visibility.Visible : Visibility.Collapsed;
        GamepadUILB.Visibility = sideNavigationVisibility;
        GamepadUIRB.Visibility = sideNavigationVisibility;
        navView.IsPaneOpen = false;

        ContentDialog.Closed += ContentDialog_Closed;
        ContentDialog.Opened += ContentDialog_Opened;

        // define current directory
        Directory.SetCurrentDirectory(App.CurrentPath);

        // initialize notifyIcon
        trayContextMenu = new ContextMenuStrip
        {
            ShowCheckMargin = false,
            ShowImageMargin = true,
            DropShadowEnabled = true
        };

        notifyIcon = new NotifyIcon
        {
            Text = Title,
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
            Visible = false
        };

        notifyIcon.DoubleClick += (sender, e) => { ToggleState(); };
        notifyIcon.MouseUp += NotifyIcon_MouseUp;

        // Build initial tray menu (will be updated when ProfileManager initializes)
        BuildTrayMenu();

        // HidHide registration can block up to 3 seconds on driver error - run off the UI thread
        Task.Run(() => HidHide.RegisterApplication(App.CurrentExe));

        // initialize device singleton synchronously: page constructors call IDevice.GetCurrent()
        // and rely on Capabilities/OEMChords that are set in the device's own constructor
        UpdateSplashStatus("Loading device information...");
        CurrentDevice = currentDevice ?? IDevice.GetCurrent();

        // FSE monitor
        fullScreenExperienceMonitor = new FullScreenExperienceMonitor();
        fullScreenExperienceMonitor.FseStateChanged += FullScreenExperienceMonitor_FseStateChanged;

        // initialize UI sounds board
        UISounds uiSounds = new UISounds();

        // load all pages BEFORE starting managers (architectural requirement)
        UpdateSplashStatus("Loading pages...");
        App.overlayquickTools.loadPages();
        loadPages();

        // raise events
        switch (ManagerFactory.settingsManager.Status)
        {
            default:
            case ManagerStatus.Initializing:
                ManagerFactory.settingsManager.Initialized += SettingsManager_Initialized;
                break;
            case ManagerStatus.Initialized:
                QuerySettings();
                break;
        }

        // raise events
        switch (ManagerFactory.profileManager.Status)
        {
            default:
            case ManagerStatus.Initializing:
                ManagerFactory.profileManager.Initialized += ProfileManager_Initialized;
                break;
            case ManagerStatus.Initialized:
                QueryProfile();
                break;
        }

        // raise events
        switch (ManagerFactory.hotkeysManager.Status)
        {
            default:
            case ManagerStatus.Initializing:
                ManagerFactory.hotkeysManager.Initialized += HotkeysManager_Initialized;
                break;
            case ManagerStatus.Initialized:
                QueryHotkeys();
                break;
        }

        // raise events
        switch (ManagerFactory.notificationManager.Status)
        {
            default:
            case ManagerStatus.Initializing:
                ManagerFactory.notificationManager.Initialized += NotificationManager_Initialized;
                break;
            case ManagerStatus.Initialized:
                QueryNotification();
                break;
        }

        // manage events
        SystemManager.Initialized += SystemManager_Initialized;
        ControllerManager.Initialized += ControllerManager_Initialized;
        ToastManager.CommandReceived += ToastManager_CommandReceived;

        // raise events
        if (SystemManager.IsInitialized)
            SystemManager_Initialized();
        if (ControllerManager.IsInitialized)
            ControllerManager_Initialized();

        // prepare toast manager
        ToastManager.Start();
        ToastManager.SendToast($"{Title} is starting", "Please wait a moment");

        shutdownTimer = new(10000) { AutoReset = false };
        shutdownTimer.Elapsed += ShutdownTimer_Elapsed;

        // load gamepad navigation manager
        gamepadFocusManager = new(this, ContentFrame, navView);
    }

    private void ControllerManager_Initialized()
    {
        // manage events
        ControllerManager.ControllerSelected += ControllerManager_ControllerSelected;

        // raise events
        if (ControllerManager.HasTargetController && ControllerManager.GetTarget() is IController controller)
            ControllerManager_ControllerSelected(controller);
    }

    private void SystemManager_Initialized()
    {
        // manage events
        SystemManager.SystemStatusChanged += SystemManager_SystemStatusChanged;
        SystemManager.SessionLockChanged += SystemManager_SessionLockChanged;

        SystemManager_SystemStatusChanged(SystemManager.currentSystemStatus, SystemStatus.SystemBooting);
    }

    private void QueryNotification()
    {
        // manage events
        ManagerFactory.notificationManager.Added += NotificationManagerUpdated;
        ManagerFactory.notificationManager.Discarded += NotificationManagerUpdated;

        // raise events
        if (ManagerFactory.notificationManager.Notifications.TryGetSnapshot(out Notification[] notifications, 2000))
            foreach (Notification notification in notifications)
                NotificationManagerUpdated(notification);
    }

    private void NotificationManager_Initialized()
    {
        QueryNotification();
    }

    public ContentDialog LaunchProfileContentDialog => FindName("LaunchProfileDialog") as ContentDialog
        ?? throw new InvalidOperationException("LaunchProfileDialog was not found.");

    private void SettingsManager_Initialized()
    {
        QuerySettings();
    }

    private void QuerySettings()
    {
        // manage events
        ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

        // raise events
        SettingsManager_SettingValueChanged("LibraryPageEnabled", ManagerFactory.settingsManager.GetString("LibraryPageEnabled"), false, true);
        SettingsManager_SettingValueChanged("PerformanceManagerEnabled", ManagerFactory.settingsManager.GetString("PerformanceManagerEnabled"), false, true);
    }

    private void QueryProfile()
    {
        // manage events
        ManagerFactory.profileManager.Updated += OnProfileUpdated;
        ManagerFactory.profileManager.Deleted += RemoveProfileFromTrayMenu;

        // raise events
        List<Profile> likedProfiles = ManagerFactory.profileManager?.GetProfiles(true)
            .Where(p => p.IsLiked && !p.Default)
            .OrderBy(p => p.Name)
            .ToList() ?? new List<Profile>();

        foreach (Profile profile in likedProfiles)
            AddProfileToTrayMenu(profile);
    }

    private void QueryHotkeys()
    {
        ManagerFactory.hotkeysManager.Updated += OnHotkeyUpdated;
        ManagerFactory.hotkeysManager.Deleted += RemoveHotkeyFromTrayMenu;

        foreach (Hotkey hotkey in ManagerFactory.hotkeysManager.GetHotkeys().Where(hotkey => hotkey.IsPinned && !hotkey.IsInternal))
            AddHotkeyToTrayMenu(hotkey);
    }

    private static void UpdateSplashStatus(string status)
    {
        SplashScreen?.SetStatus(status);
    }

    private void ProfileManager_Initialized()
    {
        QueryProfile();
    }

    private void HotkeysManager_Initialized()
    {
        QueryHotkeys();
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_DISPLAYCHANGE:
            case WM_DEVICECHANGE:
                ManagerFactory.deviceManager.RefreshDisplayAdapters();
                break;
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    private void ControllerManager_ControllerSelected(IController Controller)
    {
        // UI thread (async to prevent blocking event callers)
        UIHelper.TryBeginInvoke(() =>
        {
            // update glyph(s)
            GamepadUISelectIcon.Glyph = Controller.GetGlyph(ButtonFlags.B1);
            GamepadUIBackIcon.Glyph = Controller.GetGlyph(ButtonFlags.B2);
            GamepadUIToggleIcon.Glyph = Controller.GetGlyph(ButtonFlags.B4);
            GamepadUIMoreIcon.Glyph = Controller.GetGlyph(ButtonFlags.B3);
            GamepadUINavigationIcon.Glyph = Controller.GetGlyph(ButtonFlags.Start);
            GamepadUIOptionsIcon.Glyph = Controller.GetGlyph(ButtonFlags.Back);
            GamepadUILB.Glyph = Controller.GetGlyph(ButtonFlags.L1);
            GamepadUIRB.Glyph = Controller.GetGlyph(ButtonFlags.R1);

            // update color(s)
            Color? color1 = Controller.GetGlyphColor(ButtonFlags.B1);
            if (color1.HasValue)
                GamepadUISelectIcon.Foreground = new SolidColorBrush(color1.Value);
            else
                GamepadUISelectIcon.SetResourceReference(ForegroundProperty, "SystemControlForegroundBaseHighBrush");

            Color? color2 = Controller.GetGlyphColor(ButtonFlags.B2);
            if (color2.HasValue)
                GamepadUIBackIcon.Foreground = new SolidColorBrush(color2.Value);
            else
                GamepadUIBackIcon.SetResourceReference(ForegroundProperty, "SystemControlForegroundBaseHighBrush");

            Color? color3 = Controller.GetGlyphColor(ButtonFlags.B3);
            if (color3.HasValue)
                GamepadUIMoreIcon.Foreground = new SolidColorBrush(color3.Value);
            else
                GamepadUIMoreIcon.SetResourceReference(ForegroundProperty, "SystemControlForegroundBaseHighBrush");

            Color? color4 = Controller.GetGlyphColor(ButtonFlags.B4);
            if (color4.HasValue)
                GamepadUIToggleIcon.Foreground = new SolidColorBrush(color4.Value);
            else
                GamepadUIToggleIcon.SetResourceReference(ForegroundProperty, "SystemControlForegroundBaseHighBrush");

            Color? colorStart = Controller.GetGlyphColor(ButtonFlags.Start);
            if (colorStart.HasValue)
                GamepadUINavigationIcon.Foreground = new SolidColorBrush(colorStart.Value);
            else
                GamepadUINavigationIcon.SetResourceReference(ForegroundProperty, "SystemControlForegroundBaseHighBrush");

            Color? colorBack = Controller.GetGlyphColor(ButtonFlags.Back);
            if (colorBack.HasValue)
                GamepadUIOptionsIcon.Foreground = new SolidColorBrush(colorBack.Value);
            else
                GamepadUIOptionsIcon.SetResourceReference(ForegroundProperty, "SystemControlForegroundBaseHighBrush");
        });
    }

    private void GamepadFocusManagerOnFocused(Control control)
    {
        // UI thread
        UIHelper.TryBeginInvoke(() =>
        {
            GamepadUISelectDesc.Text = Properties.Resources.MainWindow_Select;
            GamepadUIOptions.Visibility = Visibility.Collapsed;

            bool canGoBack = gamepadFocusManager.CanGoBack;
            GamepadUIBack.Visibility = canGoBack ? Visibility.Visible : Visibility.Collapsed;
            GamepadUIBackDesc.Text = canGoBack ? Properties.Resources.MainWindow_Back : Properties.Resources.MainWindow_Close;

            // todo : localize me
            string controlType = control.GetType().Name;
            switch (controlType)
            {
                default:
                    {
                        GamepadUISelect.Visibility = Visibility.Visible;
                        GamepadUIToggle.Visibility = Visibility.Collapsed;
                        GamepadUIMore.Visibility = Visibility.Collapsed;
                    }
                    break;

                case "Button":
                    {
                        GamepadUISelect.Visibility = Visibility.Visible;
                        GamepadUIToggle.Visibility = Visibility.Collapsed;
                        GamepadUIMore.Visibility = Visibility.Collapsed;

                        // To get the first RadioButton in the list, if any
                        RadioButton? firstRadioButton = WPFUtils.FindChildren(control).FirstOrDefault(c => c is RadioButton) as RadioButton;
                        if (firstRadioButton is not null)
                        {
                            GamepadUIToggle.Visibility = Visibility.Visible;
                            GamepadUIToggleDesc.Text = Properties.Resources.MainWindow_Toggle;
                        }

                        if (control.Tag is ProfileViewModel profileViewModel)
                        {
                            Profile profile = profileViewModel.Profile;
                            if (!profile.ErrorCode.HasFlag(ProfileErrorCode.MissingExecutable))
                            {
                                GamepadUIToggle.Visibility = Visibility.Visible;
                                GamepadUIToggleDesc.Text = profileViewModel.IsRunning
                                    ? Properties.Resources.ProfilesPage_StopProcess
                                    : Properties.Resources.ProfilesPage_Play;

                                GamepadUIMore.Visibility = Visibility.Visible;
                                GamepadUIMoreDesc.Text = Properties.Resources.MainWindow_Layout;

                            }
                        }
                    }
                    break;

                case "Slider":
                    {
                        GamepadUISelect.Visibility = Visibility.Collapsed;
                        GamepadUIToggle.Visibility = Visibility.Collapsed;
                        GamepadUIMore.Visibility = Visibility.Collapsed;
                    }
                    break;

                case "NavigationViewItem":
                    {
                        GamepadUISelect.Visibility = Visibility.Visible;
                        GamepadUIToggle.Visibility = Visibility.Collapsed;
                        GamepadUIMore.Visibility = Visibility.Collapsed;

                        GamepadUISelectDesc.Text = Properties.Resources.MainWindow_Navigate;
                    }
                    break;
            }

            ProfileViewModel? focusedProfileViewModel = control.Tag as ProfileViewModel ?? control.DataContext as ProfileViewModel;
            if (focusedProfileViewModel is not null)
            {
                GamepadUIOptions.Visibility = Visibility.Visible;
                SetLibraryOptionsTarget(focusedProfileViewModel, control);

                if (ContentFrame.Content is LibraryPage currentLibraryPage)
                    currentLibraryPage.UpdateFocusedProfile(focusedProfileViewModel, control);
            }
            else if (control.Tag is CollectionGroupViewModel { CanDelete: true } collectionGroup)
            {
                GamepadUIOptions.Visibility = Visibility.Visible;
                SetLibraryOptionsTarget(collectionGroup, control);
            }
        });
    }

    private void AddNotifyIconItem(string name, object? tag = null)
    {
        tag ??= string.Concat(name.Where(c => !char.IsWhiteSpace(c)));

        var menuItemMainWindow = new ToolStripMenuItem(name)
        {
            Tag = tag
        };
        menuItemMainWindow.Click += MenuItem_Click;
        trayContextMenu.Items.Add(menuItemMainWindow);
    }

    private void AddNotifyIconSeparator()
    {
        trayContextMenu.Items.Add(new ToolStripSeparator());
    }

    /// <summary>
    /// Initializes the tray icon context menu with standard items.
    /// Called once during initialization.
    /// </summary>
    private void BuildTrayMenu()
    {
        UIHelper.TryBeginInvoke(() =>
        {
            trayContextMenu.Items.Clear();

            // Add separator placeholder (will be shown/hidden based on liked profiles)
            profileSeparator = new ToolStripSeparator();
            profileSeparator.Visible = false;
            trayContextMenu.Items.Add(profileSeparator);

            // Add separator placeholder (will be shown/hidden based on pinned hotkeys)
            hotkeySeparator = new ToolStripSeparator();
            hotkeySeparator.Visible = false;
            trayContextMenu.Items.Add(hotkeySeparator);

            // Add standard menu items
            AddNotifyIconItem(Properties.Resources.MainWindow_MainWindow, "MainWindow");
            AddNotifyIconItem(Properties.Resources.MainWindow_QuickTools, "QuickTools");
            AddNotifyIconSeparator();
            AddNotifyIconItem(Properties.Resources.MainWindow_Exit, "Exit");
        });
    }

    /// <summary>
    /// Adds a liked profile to the tray menu.
    /// </summary>
    private void AddProfileToTrayMenu(Profile profile)
    {
        if (profile == null || !profile.IsLiked || profile.Default || profileMenuItems.ContainsKey(profile.Guid))
            return;

        UIHelper.TryBeginInvoke(() =>
        {
            // Extract icon from executable
            System.Drawing.Icon? profileIcon = null;
            if (!string.IsNullOrEmpty(profile.Path) && File.Exists(profile.Path))
            {
                try
                {
                    profileIcon = System.Drawing.Icon.ExtractAssociatedIcon(profile.Path);
                }
                catch { }
            }

            var menuItem = new ToolStripMenuItem(profile.Name)
            {
                Tag = $"LaunchProfile:{profile.Guid}",
                Image = profileIcon?.ToBitmap()
            };
            menuItem.Click += MenuItem_Click;

            // Insert at the correct alphabetical position
            int insertIndex = 0;
            foreach (var existingGuid in profileMenuItems.Keys.OrderBy(g => profileMenuItems[g].Text))
            {
                if (string.Compare(profile.Name, profileMenuItems[existingGuid].Text, StringComparison.OrdinalIgnoreCase) > 0)
                    insertIndex++;
                else
                    break;
            }

            trayContextMenu.Items.Insert(insertIndex, menuItem);
            profileMenuItems[profile.Guid] = menuItem;

            // Show separator since we have at least one liked profile
            profileSeparator.Visible = true;
        });
    }

    /// <summary>
    /// Removes a profile from the tray menu.
    /// </summary>
    private void RemoveProfileFromTrayMenu(Profile profile)
    {
        if (profile == null || !profileMenuItems.ContainsKey(profile.Guid))
            return;

        UIHelper.TryBeginInvoke(() =>
        {
            if (profileMenuItems.TryGetValue(profile.Guid, out var menuItem))
            {
                trayContextMenu.Items.Remove(menuItem);
                profileMenuItems.Remove(profile.Guid);
                menuItem.Dispose();
            }

            // Hide separator if no liked profiles remain
            profileSeparator.Visible = profileMenuItems.Any();
        });
    }

    /// <summary>
    /// Handles profile updates - adds if newly liked, removes if unliked.
    /// </summary>
    private void OnProfileUpdated(Profile profile, UpdateSource source, bool isCurrent)
    {
        // Tray menu is rebuilt when ProfileManager fires Initialized; skip per-profile work during load.
        if (source == UpdateSource.Serializer)
            return;

        if (profile.IsLiked)
            AddProfileToTrayMenu(profile);
        else
            RemoveProfileFromTrayMenu(profile);
    }

    private void AddHotkeyToTrayMenu(Hotkey hotkey)
    {
        if (hotkey is null || !hotkey.IsPinned || hotkey.IsInternal)
            return;

        UIHelper.TryBeginInvoke(() =>
        {
            if (!ManagerFactory.hotkeysManager.hotkeys.TryGetValue(hotkey.ButtonFlags, out Hotkey? currentHotkey) ||
                !currentHotkey.IsPinned || currentHotkey.IsInternal)
                return;

            hotkey = currentHotkey;

            if (!hotkeyMenuItems.TryGetValue(hotkey.ButtonFlags, out ToolStripMenuItem? menuItem))
            {
                menuItem = new ToolStripMenuItem();
                menuItem.Click += MenuItem_Click;
                hotkeyMenuItems[hotkey.ButtonFlags] = menuItem;
            }
            else
            {
                trayContextMenu.Items.Remove(menuItem);
            }

            menuItem.Text = hotkey.Name;
            menuItem.Tag = $"ExecuteHotkey:{(int)hotkey.ButtonFlags}";
            UpdateHotkeyTrayItemState(menuItem, hotkey);

            int insertIndex = trayContextMenu.Items.IndexOf(profileSeparator) + 1;
            foreach (ButtonFlags existingButton in hotkeyMenuItems.Keys)
            {
                if (existingButton == hotkey.ButtonFlags || !ManagerFactory.hotkeysManager.hotkeys.TryGetValue(existingButton, out Hotkey? existingHotkey))
                    continue;

                if (existingHotkey.PinIndex < hotkey.PinIndex ||
                    existingHotkey.PinIndex == hotkey.PinIndex && (int)existingHotkey.ButtonFlags < (int)hotkey.ButtonFlags)
                    insertIndex++;
            }

            trayContextMenu.Items.Insert(insertIndex, menuItem);
            hotkeySeparator.Visible = true;
        });
    }

    private void RemoveHotkeyFromTrayMenu(Hotkey hotkey)
    {
        if (hotkey is null)
            return;

        UIHelper.TryBeginInvoke(() =>
        {
            if (hotkeyMenuItems.TryGetValue(hotkey.ButtonFlags, out ToolStripMenuItem? menuItem))
            {
                trayContextMenu.Items.Remove(menuItem);
                hotkeyMenuItems.Remove(hotkey.ButtonFlags);
                menuItem.Dispose();
            }

            hotkeySeparator.Visible = hotkeyMenuItems.Any();
        });
    }

    private void OnHotkeyUpdated(Hotkey hotkey)
    {
        if (hotkey.IsPinned && !hotkey.IsInternal)
            AddHotkeyToTrayMenu(hotkey);
        else
            RemoveHotkeyFromTrayMenu(hotkey);
    }

    private static void UpdateHotkeyTrayItemState(ToolStripMenuItem menuItem, Hotkey hotkey)
    {
        menuItem.Enabled = hotkey.command.IsEnabled;
        menuItem.Checked = hotkey.command.IsToggled;
    }

    public static MainWindow GetCurrent()
    {
        return CurrentWindow;
    }

    private BaseViewModel? libraryOptionsTarget;
    private FrameworkElement? libraryOptionsTargetControl;

    public void SetLibraryOptionsTarget(BaseViewModel viewModel, FrameworkElement control)
    {
        libraryOptionsTarget = viewModel;
        libraryOptionsTargetControl = control;
    }

    public void ShowLibraryOptions(FrameworkElement? control = null)
    {
        object? viewModel = control?.Tag;
        if (viewModel is not ProfileViewModel && viewModel is not CollectionGroupViewModel)
            viewModel = control?.DataContext;
        viewModel ??= libraryOptionsTarget;

        if (viewModel is not ProfileViewModel && viewModel is not CollectionGroupViewModel { CanDelete: true })
            return;

        FrameworkElement? target = control ?? libraryOptionsTargetControl;
        if (target is not Control targetControl || FlyoutBase.GetAttachedFlyout(target) is not MenuFlyout menuFlyout)
            return;

        menuFlyout.SetValue(DataContextProperty, viewModel);
        foreach (FrameworkElement menuItem in menuFlyout.Items.OfType<FrameworkElement>())
            menuItem.DataContext = viewModel;

        gamepadFocusManager.TrackFlyout(menuFlyout, targetControl);
        menuFlyout.ShowAt(target);
    }

    public void UpdateTaskbarState(TaskbarItemProgressState state)
    {
        // UI thread
        UIHelper.TryBeginInvoke(() =>
        {
            this.TaskbarItem.ProgressState = state;
        });
    }

    public void UpdateTaskbarProgress(double value)
    {
        if (value < 0 || value > 1) return;

        // UI thread
        UIHelper.TryBeginInvoke(() =>
        {
            this.TaskbarItem.ProgressValue = value;
        });
    }

    private void loadPages()
    {
        // always-created pages
        controllerPage = new ControllerPage("controller");
        devicePage = new DevicePage("device");
        profilesPage = new ProfilesPage("profiles");
        settingsPage = new SettingsPage("settings");
        overlayPage = new OverlayPage("overlay");
        hotkeysPage = new HotkeysPage("hotkeys");
        notificationsPage = new NotificationsPage("notifications");
        layoutPage = new LayoutPage("layout", navView);
        aboutPage = new AboutPage();
        layoutItemPage = new LayoutItemPage("layoutitem", navView);

        layoutPage.Initialize();
        layoutItemPage.Initialize();

        // conditionally-created pages
        if (ManagerFactory.settingsManager.GetBoolean("LibraryPageEnabled"))
        {
            libraryPage = new LibraryPage("library");
            _pages.Add("LibraryPage", libraryPage);
        }

        if (ManagerFactory.settingsManager.GetBoolean("PerformanceManagerEnabled"))
        {
            performancePage = new PerformancePage();
            _pages.Add("PerformancePage", performancePage);
        }

        // store pages
        _pages.Add("ControllerPage", controllerPage);
        _pages.Add("DevicePage", devicePage);
        _pages.Add("ProfilesPage", profilesPage);
        _pages.Add("OverlayPage", overlayPage);
        _pages.Add("SettingsPage", settingsPage);
        _pages.Add("HotkeysPage", hotkeysPage);
        _pages.Add("NotificationsPage", notificationsPage);
        _pages.Add("LayoutPage", layoutPage);
        _pages.Add("AboutPage", aboutPage);
        _pages.Add("LayoutItemPage", layoutItemPage);
    }

    private void GenericDeviceUpdated(PnPDevice device, Guid IntefaceGuid)
    {
    }

    private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "LibraryPageEnabled":
                if (Convert.ToBoolean(value))
                    UIHelper.TryBeginInvoke(EnsureLibraryPage);
                break;
            case "PerformanceManagerEnabled":
                if (Convert.ToBoolean(value))
                    UIHelper.TryBeginInvoke(EnsurePerformancePage);
                break;
        }
    }

    private void EnsureLibraryPage()
    {
        if (libraryPage is not null)
            return;

        libraryPage = new LibraryPage("library");
        _pages["LibraryPage"] = libraryPage;
    }

    private void EnsurePerformancePage()
    {
        if (performancePage is not null)
            return;

        performancePage = new PerformancePage();
        _pages["PerformancePage"] = performancePage;
    }

    private void MenuItem_Click(object? sender, EventArgs e)
    {
        if (sender is ToolStripMenuItem toolStripMenuItem)
        {
            string tag = toolStripMenuItem.Tag?.ToString() ?? string.Empty;

            // Handle profile launch commands
            if (tag.StartsWith("LaunchProfile:"))
            {
                string guidStr = tag.Substring("LaunchProfile:".Length);
                if (Guid.TryParse(guidStr, out Guid profileGuid))
                {
                    Profile profile = ManagerFactory.profileManager.GetProfileFromGuid(profileGuid);
                    if (profile != null)
                    {
                        try
                        {
                            profile.Launch();
                        }
                        catch (Exception ex)
                        {
                            LogManager.LogError("Failed to launch profile {0}: {1}", profile.Name, ex.Message);
                        }
                    }
                }

                return;
            }

            // Handle hotkey execution commands
            if (tag.StartsWith("ExecuteHotkey:"))
            {
                string buttonFlagString = tag.Substring("ExecuteHotkey:".Length);
                if (int.TryParse(buttonFlagString, out int buttonFlagValue) &&
                    ManagerFactory.hotkeysManager.hotkeys.TryGetValue((ButtonFlags)buttonFlagValue, out Hotkey? hotkey))
                {
                    try
                    {
                        hotkey.Execute(hotkey.command.OnKeyDown, hotkey.command.OnKeyUp, false);
                    }
                    catch (Exception ex)
                    {
                        LogManager.LogError("Failed to execute hotkey {0}: {1}", hotkey.Name, ex.Message);
                    }
                }

                return;
            }

            // Handle standard menu items
            switch (tag)
            {
                case "MainWindow":
                    ToggleState();
                    break;
                case "QuickTools":
                    App.overlayquickTools.ToggleVisibility();
                    break;
                case "Exit":
                    RequestClose();
                    break;
            }
        }
    }

    public void RequestClose()
    {
        UIHelper.TryInvoke(() =>
        {
            appClosing = true;
            Close();
        }, DispatcherPriority.Normal);
    }

    private void NotifyIcon_MouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
            return;

        ShowTrayMenu();
    }

    private void ShowTrayMenu()
    {
        UIHelper.TryBeginInvoke(() =>
        {
            foreach ((ButtonFlags buttonFlags, ToolStripMenuItem menuItem) in hotkeyMenuItems)
            {
                if (ManagerFactory.hotkeysManager.hotkeys.TryGetValue(buttonFlags, out Hotkey? hotkey))
                    UpdateHotkeyTrayItemState(menuItem, hotkey);
            }

            if (!trayContextMenu.Items.OfType<ToolStripItem>().Any(item => item.Available))
                return;

            if (trayContextMenu.Visible)
                trayContextMenu.Close();

            var location = GetTrayMenuLocation(trayContextMenu);
            trayContextMenu.Show(location.X, location.Y);
        });
    }

    private static System.Drawing.Point GetTrayMenuLocation(ContextMenuStrip contextMenuStrip)
    {
        System.Drawing.Point cursorPosition = System.Windows.Forms.Cursor.Position;
        Screen screen = Screen.FromPoint(cursorPosition);
        System.Drawing.Rectangle workingArea = screen.WorkingArea;
        System.Drawing.Size preferredSize = contextMenuStrip.GetPreferredSize(System.Drawing.Size.Empty);

        int maxX = Math.Max(workingArea.Left + TrayMenuMargin, workingArea.Right - preferredSize.Width - TrayMenuMargin);
        int maxY = Math.Max(workingArea.Top + TrayMenuMargin, workingArea.Bottom - preferredSize.Height - TrayMenuMargin);

        return GetTaskbarEdge(screen) switch
        {
            TaskbarEdge.Top => new System.Drawing.Point(
                Math.Clamp(cursorPosition.X - preferredSize.Width + TrayMenuCursorPadding, workingArea.Left + TrayMenuMargin, maxX),
                workingArea.Top + TrayMenuMargin),
            TaskbarEdge.Left => new System.Drawing.Point(
                workingArea.Left + TrayMenuMargin,
                Math.Clamp(cursorPosition.Y - TrayMenuCursorPadding, workingArea.Top + TrayMenuMargin, maxY)),
            TaskbarEdge.Right => new System.Drawing.Point(
                workingArea.Right - preferredSize.Width - TrayMenuMargin,
                Math.Clamp(cursorPosition.Y - TrayMenuCursorPadding, workingArea.Top + TrayMenuMargin, maxY)),
            _ => new System.Drawing.Point(
                Math.Clamp(cursorPosition.X - preferredSize.Width + TrayMenuCursorPadding, workingArea.Left + TrayMenuMargin, maxX),
                workingArea.Bottom - preferredSize.Height - TrayMenuMargin),
        };
    }

    private static TaskbarEdge GetTaskbarEdge(Screen screen)
    {
        System.Drawing.Rectangle bounds = screen.Bounds;
        System.Drawing.Rectangle workingArea = screen.WorkingArea;

        if (workingArea.Top > bounds.Top)
            return TaskbarEdge.Top;

        if (workingArea.Left > bounds.Left)
            return TaskbarEdge.Left;

        if (workingArea.Right < bounds.Right)
            return TaskbarEdge.Right;

        return TaskbarEdge.Bottom;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (startupWindowReady)
            return;

        if (_pages.TryGetValue(HomePageKey, out var homePage))
        {
            // The ProgressRing covers the content area while the page renders,
            // so navigate directly — no need for the hidden-frame pre-render step.
            var loadTask = WaitForPageLoadedAsync(homePage);
            NavigateToPage(HomePageKey);
            await loadTask;

            // Also wait until the home page's ViewModel has finished initializing
            // (e.g. LibraryPageViewModel loading profiles) before dismissing the splash screen.
            if (homePage.DataContext is ViewModels.LibraryPageViewModel libraryVm)
                await WaitForViewModelInitializedAsync(libraryVm);
        }

        if (appClosing)
            return;

        // load gamepad navigation manager
        gamepadFocusManager.Loaded();

        // hook focus changes from all input types (mouse, touch, keyboard, gamepad)
        AddHandler(FocusManager.GotFocusEvent, new RoutedEventHandler(GamepadWindow_PreviewGotFocus));

        HwndSource source = (HwndSource)PresentationSource.FromVisual(this);
        source?.AddHook(WndProc); // Hook into the window's message loop

        // hide the startup overlay — home page is rendered and ready
        ((MainWindowViewModel)DataContext).IsInitializing = false;
        startupWindowReady = true;
        fullScreenExperienceMonitor.Start();
        ApplyStartupWindowVisibility();
        SplashScreen?.Close();
    }

    private void NotificationManagerUpdated(Notification notification)
    {
        // UI thread (async)
        UIHelper.TryBeginInvoke(() =>
        {
            HasNotifications.Visibility = ManagerFactory.notificationManager.Any ? Visibility.Visible : Visibility.Collapsed;
            HasNotifications.Value = ManagerFactory.notificationManager.Count;
        });
    }

    private DateTime pendingTime = DateTime.Now;
    private DateTime resumeTime = DateTime.Now;

    private async void SystemManager_SystemStatusChanged(SystemManager.SystemStatus status, SystemManager.SystemStatus prevStatus)
    {
        if (status == prevStatus)
            return;

        switch (status)
        {
            case SystemManager.SystemStatus.SystemReady:
                {
                    if (prevStatus == SystemManager.SystemStatus.SystemPending)
                    {
                        // when device resumes from sleep
                        resumeTime = DateTime.Now;

                        // wait a bit more if device went to sleep for at least 30 minutes (arbitrary)
                        TimeSpan sleepDuration = resumeTime - pendingTime;
                        if (sleepDuration.TotalMinutes >= 30)
                            await Task.Delay(3000); // Captures synchronization context

                        // resume manager(s)
                        TimerManager.Start();
                        PerformanceManager.Resume(true);

                        ManagerFactory.Resume();
                        await VirtualManager.SetSystemSleepState(false);
                        ControllerManager.Resume(true);
                        SensorsManager.Resume(true);
                        ManagerFactory.deviceManager.Resume();

                        // Restore input before slow LibreHardwareMonitor hardware enumeration.
                        PlatformManager.LibreHardware.Start();
                    }

                    // open device, when ready
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            // wait for the current device to be ready (for 10 seconds)
                            Task timeout = Task.Delay(TimeSpan.FromSeconds(10));
                            while (!timeout.IsCompleted && !CurrentDevice.IsReady())
                                await Task.Delay(250);

                            if (!CurrentDevice.IsReady())
                                LogManager.LogCritical("Failed to initialize {0} from {1}", CurrentDevice.ProductName, CurrentDevice.ManufacturerName);

                            // open current device (threaded to avoid device to hang)
                            if (CurrentDevice.Open())
                                CurrentDevice.OpenEvents();
                        }
                        catch (Exception ex)
                        {
                            LogManager.LogError("Failed to open current device: {0}", ex.Message);
                        }
                    });
                }
                break;

            case SystemManager.SystemStatus.SystemPending:
                {
                    if (prevStatus == SystemManager.SystemStatus.SystemReady)
                    {
                        SystemManager.SetThreadExecutionState(SystemManager.ES_CONTINUOUS | SystemManager.ES_SYSTEM_REQUIRED);
                        LogManager.LogInformation("System is about to suspend. Performing tasks.");

                        // when device goes to sleep
                        pendingTime = DateTime.Now;

                        // hide subwindow(s)
                        App.overlayModel.SetVisibility(Visibility.Collapsed);
                        App.overlayTrackpad.SetVisibility(Visibility.Collapsed);
                        App.overlayquickTools.SetVisibility(Visibility.Collapsed);

                        ManagerFactory.deviceManager.Suspend();

                        // suspend manager(s)
                        ManagerFactory.Suspend();

                        await VirtualManager.SetSystemSleepState(true);
                        ControllerManager.Suspend(true);
                        TimerManager.Stop();
                        SensorsManager.Suspend(true);

                        // suspend platform(s)
                        PlatformManager.LibreHardware.Stop();

                        // close current device
                        CurrentDevice.Close();

                        // Allow system to sleep
                        SystemManager.SetThreadExecutionState(SystemManager.ES_CONTINUOUS);
                        LogManager.LogInformation("Tasks completed. System can now suspend.");
                    }
                }
                break;
        }
    }

    private void SystemManager_SessionLockChanged(bool isLocked)
    {
        if (isLocked)
            InputsManager.Stop(false);
        else
            InputsManager.Start();

        ApplyStartupWindowVisibility();
    }

    private void ApplyStartupWindowVisibility()
    {
        if (!startupWindowReady || startupStateApplied || appClosing)
            return;

        if (!SystemManager.IsSessionInteractive())
        {
            notifyIcon.Visible = true;
            ShowInTaskbar = false;

            try { Hide(true); } catch { }

            return;
        }

        applyingStartupWindowState = true;
        try
        {
            WindowState targetState = pendingWindowState ?? startupWindowState;
            pendingWindowState = null;
            ShowActivated = true;
            startupStateApplied = true;

            if (fullScreenExperienceMonitor.IsActive)
            {
                preFseWindowState = targetState == WindowState.Minimized ? prevWindowState : targetState;
                preFseResizeMode = ResizeMode;
                preFseCloseButtonAvailability = TitleBar.GetCloseButtonAvailability(this);
                isFseActive = true;
                TitleBar.SetCloseButtonAvailability(this, TitleBarButtonAvailability.Collapsed);
                ResizeMode = ResizeMode.NoResize;
            }

            if (isFseActive)
                SetState(WindowState.Maximized);
            else if (targetState == WindowState.Minimized)
                TryHide();
            else if (!StartMinimized && StartMaximized)
                EnterFullscreen(targetState);
            else
                SetState(targetState);
        }
        finally
        {
            applyingStartupWindowState = false;
        }
    }

    #region UI

    private void ProfileSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        Profile? selectedProfile = (sender.Template?.FindName("SuggestionsList", sender) as System.Windows.Controls.ListView)?.SelectedItem as Profile;
        Profile? profile = args.ChosenSuggestion as Profile ?? selectedProfile ?? sender.ItemsSource?.OfType<Profile>().FirstOrDefault();
        if (profile is null)
            return;

        profilesPage.viewModel.SelectProfileFromToast(profile);
        NavigateToPage("ProfilesPage");
        sender.Text = profile.Name;
        sender.IsSuggestionListOpen = false;
    }

    private void navView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not null)
        {
            NavigationViewItem navItem = (NavigationViewItem)args.InvokedItemContainer;
            string navItemTag = (string)navItem.Tag;

            NavView_Navigate(navItemTag, true);
        }
    }

    private void NavView_Navigate(string navItemTag, bool focusNavigationItem)
    {
        NavigationViewItem? selectedItem = navView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item => item.Tag?.ToString() == navItemTag);

        // is it a footer item ?
        if (selectedItem is null)
            selectedItem = navView.FooterMenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item => item.Tag?.ToString() == navItemTag);

        // Find and select the matching menu item
        navView.SelectedItem = selectedItem;

        if (focusNavigationItem)
            gamepadFocusManager.Focus(selectedItem);

        // Debounce: update visual selection immediately, defer actual page load
        _pendingNavTag = navItemTag;
        _navDebounceTimer.Stop();
        _navDebounceTimer.Start();
    }

    protected override void ApplyPendingNavigation(string navItemTag)
    {
        KeyValuePair<string, Page> item = _pages.FirstOrDefault(p => p.Key.Equals(navItemTag));
        Page? _page = item.Value;

        // Get the page type before navigation so you can prevent duplicate
        // entries in the backstack.
        Type preNavPageType = ContentFrame.CurrentSourcePageType;

        // Only navigate if the selected page isn't currently loaded.
        if (!(_page is null) && !Equals(preNavPageType, _page))
            NavView_Navigate(_page);
    }

    public override void NavigateToPage(string navItemTag)
    {
        if (prevNavItemTag == navItemTag)
            return;

        // Navigate to the specified page
        NavView_Navigate(navItemTag, false);
    }

    public static void NavView_Navigate(Page _page)
    {
        CurrentWindow.ContentFrame.Navigate(_page);
        CurrentWindow.scrollViewer.ScrollToTop();
    }

    private void navView_BackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
    {
        TryGoBack();
    }

    private void ToastManager_CommandReceived(string command, IReadOnlyDictionary<string, string> args)
    {
        string? page = command switch
        {
            "OpenControllerPage" => "ControllerPage",
            "OpenLayoutPage" => "LayoutPage",
            "OpenPerformancePage" => "PerformancePage",
            "OpenProfilesPage" => "ProfilesPage",
            "OpenUpdateSettings" => "SettingsPage",
            _ => null
        };

        if (page is null)
            return;

        UIHelper.TryInvoke(() =>
        {
            switch (page)
            {
                case "LayoutPage":
                    {
                        if (args.TryGetValue("layoutMode", out string? layoutModeValue) && int.TryParse(layoutModeValue, out int layoutMode) && (LayoutModes)layoutMode == LayoutModes.Desktop)
                        {
                            Layout? desktopLayout = ManagerFactory.layoutManager.GetDesktop();
                            if (desktopLayout is not null)
                            {
                                LayoutTemplate desktopTemplate = new(desktopLayout)
                                {
                                    Name = LayoutTemplate.DesktopLayout.Name,
                                    Description = LayoutTemplate.DesktopLayout.Description,
                                    Author = Environment.UserName,
                                    Executable = string.Empty,
                                    Product = string.Empty
                                };
                                layoutPage.UpdateLayoutTemplate(desktopTemplate);
                            }
                        }
                        else if (args.TryGetValue("profileId", out string? layoutProfileId) && Guid.TryParse(layoutProfileId, out Guid layoutProfileGuid) && ManagerFactory.profileManager.profiles.TryGetValue(layoutProfileGuid, out Profile? layoutProfile))
                        {
                            LayoutTemplate layoutTemplate = new(layoutProfile.Layout)
                            {
                                Name = layoutProfile.LayoutTitle,
                                Description = layoutProfile.LayoutDescription,
                                Author = layoutProfile.LayoutAuthor,
                                Product = layoutProfile.Name
                            };
                            layoutPage.UpdateLayoutTemplate(layoutTemplate);
                        }
                    }
                    break;

                case "ProfilesPage":
                    {
                        if (args.TryGetValue("profileId", out string? profileId) && Guid.TryParse(profileId, out Guid profileGuid) && ManagerFactory.profileManager.profiles.TryGetValue(profileGuid, out Profile? profile))
                        {
                            profilesPage.viewModel.SelectProfileFromToast(profile);
                        }
                    }
                    break;
            }

            NavView_Navigate(page, false);
            SetState(WindowState.Normal);
        });
    }

    private void ShutdownTimer_Elapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        LogManager.LogWarning("Application shutdown exceeded 10 seconds; forcing process exit");
        Environment.Exit(0);
    }

    private async void Window_Closed(object sender, EventArgs e)
    {
        ToastManager.SendToast($"{Title} is closing", "Please wait a moment");

        // start shutdown watchdog
        shutdownTimer?.Start();

        try
        {
            fullScreenExperienceMonitor.FseStateChanged -= FullScreenExperienceMonitor_FseStateChanged;
            fullScreenExperienceMonitor.Dispose();

            await Task.Run(QuickSleep.Stop).ConfigureAwait(false);

            // wait until all managers have initialized
            if (ManagerFactory.Managers.Any(manager => manager.Status.HasFlag(ManagerStatus.Initializing)))
            {
                LogManager.LogWarning("Waiting for all managers to be fully initialized before halting them");

                while (ManagerFactory.Managers.Any(manager => manager.Status.HasFlag(ManagerStatus.Initializing)))
                    await Task.Delay(250).ConfigureAwait(false);
            }

            // suspend platform(s)
            ManagerFactory.platformManager.Stop();

            CurrentDevice.Close();

            // Clean up tray menu items - must be done on UI thread
            UIHelper.TryInvoke(() =>
            {
                foreach (var menuItem in profileMenuItems.Values)
                    menuItem.Dispose();
                profileMenuItems.Clear();

                foreach (var menuItem in hotkeyMenuItems.Values)
                    menuItem.Dispose();
                hotkeyMenuItems.Clear();

                trayContextMenu.Dispose();
                notifyIcon.Visible = false;
                notifyIcon.Dispose();
            });

            // manage events
            SystemManager.Initialized -= SystemManager_Initialized;
            SystemManager.SystemStatusChanged -= SystemManager_SystemStatusChanged;
            SystemManager.SessionLockChanged -= SystemManager_SessionLockChanged;
            ToastManager.CommandReceived -= ToastManager_CommandReceived;

            ManagerFactory.notificationManager.Initialized -= NotificationManager_Initialized;
            ManagerFactory.notificationManager.Added -= NotificationManagerUpdated;
            ManagerFactory.notificationManager.Discarded -= NotificationManagerUpdated;

            ControllerManager.Initialized -= ControllerManager_Initialized;
            ControllerManager.ControllerSelected -= ControllerManager_ControllerSelected;

            ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
            ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;

            ManagerFactory.hotkeysManager.Initialized -= HotkeysManager_Initialized;
            ManagerFactory.hotkeysManager.Updated -= OnHotkeyUpdated;
            ManagerFactory.hotkeysManager.Deleted -= RemoveHotkeyFromTrayMenu;

            // UI thread
            UIHelper.TryInvoke(() =>
            {
                // stop windows
                App.overlayModel.Close(true);
                App.overlayTrackpad.Close();
                App.overlayquickTools.Close(true);

                // stop pages
                controllerPage.Dispose();
                devicePage.Dispose();
                profilesPage.Dispose();
                settingsPage.Dispose();
                overlayPage.Dispose();
                performancePage?.Dispose();
                hotkeysPage.Dispose();
                layoutPage.Dispose();
                notificationsPage.Dispose();
                libraryPage?.Dispose();
            });

            // remove all automation event handlers
            ProcessUtils.TaskWithTimeout(() => Automation.RemoveAllEventHandlers(), TimeSpan.FromSeconds(3));

            // stop managers
            await VirtualManager.Stop().ConfigureAwait(false);

            // put back the display modes and clean up profile graphics off the UI thread:
            // a mode change broadcasts WM_DISPLAYCHANGE and display handlers may marshal to the UI thread
            // started after VirtualManager (its stop waits while a mode change runs) and awaited before exit
            long displayRestoreStart = Environment.TickCount64;
            Task displayRestore = Task.WhenAll(
                Task.Run(() => ManagerFactory.multimediaManager.Stop()),
                Task.Run(() => ManagerFactory.gpuManager.Stop()));

            MotionManager.Stop();
            SensorsManager.Stop();
            ControllerManager.Stop();
            InputsManager.Stop(true);
            TimerManager.Stop();
            OSDManager.Stop();
            SystemManager.Stop();
            DynamicLightingManager.Stop();
            ToastManager.Stop();
            TaskManager.Stop();
            PerformanceManager.Stop();
            UpdateManager.Stop();

            try
            {
                long remaining = Math.Max(0, 3000 - (Environment.TickCount64 - displayRestoreStart));
                await displayRestore.WaitAsync(TimeSpan.FromMilliseconds(remaining)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogManager.LogWarning("Failed to restore profile settings before shutdown: {0}", ex.Message);
            }

            // mark shutdown as completed
            shutdownCompleted = true;

            Environment.Exit(0);
        }
        finally
        {
            if (shutdownCompleted)
            {
                shutdownTimer?.Dispose();
                shutdownTimer = null;
            }
        }
    }

    private async void Window_Closing(object sender, CancelEventArgs e)
    {
        // position and size settings
        switch (WindowState)
        {
            case WindowState.Normal:
                ManagerFactory.settingsManager.SetProperty("MainWindowLeft", Left);
                ManagerFactory.settingsManager.SetProperty("MainWindowTop", Top);
                ManagerFactory.settingsManager.SetProperty("MainWindowWidth", ActualWidth);
                ManagerFactory.settingsManager.SetProperty("MainWindowHeight", ActualHeight);
                break;
            case WindowState.Maximized:
                ManagerFactory.settingsManager.SetProperty("MainWindowLeft", 0);
                ManagerFactory.settingsManager.SetProperty("MainWindowTop", 0);
                break;
        }

        // FSE has no tray, so a close request must exit instead of hiding HC.
        if (ManagerFactory.settingsManager.GetBoolean("CloseMinimises") && !appClosing && !isFseActive)
        {
            e.Cancel = true;
            _isClosingToMinimize = true;
            SetState(WindowState.Minimized);
            return;
        }

        appClosing = true;
    }

    private bool isFseActive;
    private WindowState preFseWindowState = WindowState.Normal;
    private ResizeMode preFseResizeMode = ResizeMode.CanResize;
    private TitleBarButtonAvailability preFseCloseButtonAvailability = TitleBarButtonAvailability.Auto;


    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        // ALT+ENTER toggles fullscreen (classic Windows behavior)
        if (!isFseActive && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && (e.Key == Key.Enter || e.SystemKey == Key.Enter))
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void ToggleFullscreen()
    {
        if (isFullscreen)
            ExitFullscreen();
        else
            EnterFullscreen();
    }

    private void EnterFullscreen(WindowState? restoreState = null)
    {
        // UI thread
        UIHelper.TryInvoke(() =>
        {
            if (isFullscreen || isFseActive)
                return;

            // capture current state
            preFullscreenWindowState = restoreState ?? ((WindowState == WindowState.Minimized) ? prevWindowState : WindowState);
            preFullscreenWindowStyle = WindowStyle;
            preFullscreenResizeMode = ResizeMode;
            preFullscreenBounds = restoreState.HasValue ? new Rect(Left, Top, Width, Height) : RestoreBounds;

            // apply borderless fullscreen
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;

            // Windows keeps an already maximized window sized to the work area after the
            // border is removed, so the taskbar stays visible. Leave the maximized state
            // first so the borderless window is maximized again over the whole monitor.
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;

            SetState(WindowState.Maximized);
            Topmost = false;

            isFullscreen = true;
        });
    }

    private void ExitFullscreen()
    {
        // UI thread
        UIHelper.TryInvoke(() =>
        {
            if (!isFullscreen || isFseActive)
                return;

            // restore chrome
            WindowStyle = preFullscreenWindowStyle;
            ResizeMode = preFullscreenResizeMode;

            // restore window state/bounds
            WindowState = preFullscreenWindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;

            if (WindowState == WindowState.Normal)
            {
                Left = preFullscreenBounds.Left;
                Top = preFullscreenBounds.Top;
                Width = preFullscreenBounds.Width;
                Height = preFullscreenBounds.Height;
            }

            isFullscreen = false;
        });
    }

    private void FullScreenExperienceMonitor_FseStateChanged(object? sender, FullScreenExperienceMonitor.FseStateChangedEventArgs e)
    {
        UIHelper.TryInvoke(() =>
        {
            if (!startupStateApplied || appClosing || e.IsActive == isFseActive)
                return;

            if (e.IsActive)
            {
                preFseWindowState = (WindowState == WindowState.Minimized) ? prevWindowState : WindowState;
                preFseResizeMode = ResizeMode;
                preFseCloseButtonAvailability = TitleBar.GetCloseButtonAvailability(this);
                isFseActive = true;

                TitleBar.SetCloseButtonAvailability(this, TitleBarButtonAvailability.Collapsed);
                ResizeMode = ResizeMode.NoResize;
                SetState(WindowState.Maximized);
            }
            else
            {
                isFseActive = false;
                TitleBar.SetCloseButtonAvailability(this, preFseCloseButtonAvailability);
                ResizeMode = preFseResizeMode;
                SetState(preFseWindowState);
            }
        });
    }

    public void ToggleState()
    {
        // UI thread
        UIHelper.TryInvoke(() =>
        {
            if (appClosing || isFseActive)
                return;

            if (!startupStateApplied)
            {
                WindowState restoreState = startupWindowState == WindowState.Minimized ? prevWindowState : startupWindowState;
                if (restoreState == WindowState.Minimized)
                    restoreState = WindowState.Normal;
                SetState(restoreState);
                return;
            }

            switch (WindowState)
            {
                case WindowState.Normal:
                case WindowState.Maximized:
                    SetState(WindowState.Minimized);
                    break;
                case WindowState.Minimized:
                    if (prevWindowState != WindowState.Minimized)
                        SetState(prevWindowState);
                    else
                        SetState(WindowState.Normal);
                    break;
            }
        }, DispatcherPriority.Normal);
    }

    public void SetState(WindowState windowState)
    {
        UIHelper.TryInvoke(() =>
        {
            if (appClosing || (isFseActive && windowState != WindowState.Maximized))
                return;

            if (!startupStateApplied)
            {
                pendingWindowState = windowState;
                ApplyStartupWindowVisibility();
                return;
            }

            if (isFseActive)
            {
                // FSE requires restoring the state before showing the window.
                WindowState = WindowState.Maximized;

                // WPF can skip StateChanged while hidden.
                notifyIcon.Visible = false;
                ShowInTaskbar = true;
                Show();
            }
            else
            {
                // Show first so StateChanged updates the tray/taskbar and activates the window.
                if (windowState != WindowState.Minimized)
                    Show();

                WindowState = windowState;

                if (windowState == WindowState.Minimized)
                    Hide(true);
            }
        });
    }

    private bool _pendingHide;
    private bool _dialogOpen;
    private bool _isClosingToMinimize;

    private void ContentDialog_Opened(object? sender, ContentDialogOpenedEventArgs e)
    {
        _dialogOpen = true;
    }

    private void ContentDialog_Closed(object? sender, ContentDialogClosedEventArgs e)
    {
        if (_pendingHide)
        {
            _pendingHide = false;
            TryHide();
        }

        _dialogOpen = false;
    }

    private void TryHide()
    {
        if (appClosing)
            return;

        if (isFseActive)
        {
            SetState(WindowState.Maximized);
            return;
        }

        Dialog.Reset(this);

        try { Hide(true); } catch { }

        notifyIcon.Visible = true;
        ShowInTaskbar = false;

        if (!NotifyInTaskbar)
        {
            if (ToastManager.SendToast($"{Title} is running in the background"))
                NotifyInTaskbar = true;
        }
    }

    protected override void Window_StateChanged(object? sender, EventArgs e)
    {
        if (!startupWindowReady || !startupStateApplied || appClosing)
            return;

        // Shell actions can bypass SetState; FSE still owns the window state.
        if (isFseActive && WindowState != WindowState.Maximized)
        {
            SetState(WindowState.Maximized);
            return;
        }

        switch (WindowState)
        {
            case WindowState.Minimized:
                {
                    var openDialog = iNKORE.UI.WPF.Modern.Controls.ContentDialog.GetOpenDialog(this);
                    if (openDialog is not null)
                    {
                        if (openDialog == ContentDialog && _dialogOpen)
                        {
                            // Managed dialog: defer window hide until ContentDialog_Closed fires.
                            _pendingHide = true;
                            try { ContentDialog.Hide(); } catch { _pendingHide = false; }
                            return;
                        }
                        else
                        {
                            // Fire-and-forget dialog: close it immediately and clear stuck state.
                            try { openDialog.Hide(); } catch { }
                            Dialog.Reset(this);
                        }
                    }

                    if (ContentFrame.Content is Page currentPage && currentPage.DataContext is BaseViewModel currentViewModel)
                    {
                        if (currentViewModel is OverlayPageViewModel overlayViewModel)
                            overlayViewModel.OnPageUnloaded();
                        else if (currentViewModel is PerformancePageViewModel performanceViewModel)
                            performanceViewModel.OnPageUnloaded();
                    }

                    TryHide();

                    // Don't save state when minimizing due to CloseMinimises setting
                    if (!_isClosingToMinimize && !isFseActive && !applyingStartupWindowState)
                    {
                        prevWindowState = WindowState;
                        ManagerFactory.settingsManager.SetProperty("MainWindowState", (int)WindowState);
                    }
                }
                break;

            case WindowState.Normal:
            case WindowState.Maximized:
                {
                    notifyIcon.Visible = false;
                    ShowInTaskbar = true;

                    try
                    {
                        Show();
                        Activate();
                        Topmost = true;  // important
                        Topmost = false; // important
                        Focus();
                    }
                    catch { }

                    if (ContentFrame.Content is Page currentPage && currentPage.DataContext is BaseViewModel currentViewModel)
                    {
                        if (currentViewModel is OverlayPageViewModel overlayViewModel)
                            overlayViewModel.OnPageLoaded();
                        else if (currentViewModel is PerformancePageViewModel performanceViewModel)
                            performanceViewModel.OnPageLoaded();
                    }

                    if (!isFseActive && !applyingStartupWindowState)
                    {
                        prevWindowState = WindowState;
                        ManagerFactory.settingsManager.SetProperty("MainWindowState", (int)WindowState);
                    }

                    // Clear the flag when window is restored from CloseMinimises
                    _isClosingToMinimize = false;
                }
                break;
        }

        base.Window_StateChanged(sender, e);
    }

    private enum TaskbarEdge
    {
        Left,
        Top,
        Right,
        Bottom
    }

    private async void navView_Loaded(object sender, RoutedEventArgs e)
    {
        ContentFrame.Navigated += On_Navigated;
    }

    private static Task WaitForViewModelInitializedAsync(ViewModels.LibraryPageViewModel viewModel)
    {
        if (!viewModel.IsInitializing)
            return Task.CompletedTask;

        var tcs = new TaskCompletionSource<object?>();
        System.ComponentModel.PropertyChangedEventHandler? handler = null;
        handler = (s, e) =>
        {
            if (e.PropertyName == nameof(ViewModels.LibraryPageViewModel.IsInitializing) && !viewModel.IsInitializing)
            {
                viewModel.PropertyChanged -= handler;
                tcs.TrySetResult(null);
            }
        };
        viewModel.PropertyChanged += handler;

        // Double-check after subscribing to avoid missing the event
        if (!viewModel.IsInitializing)
        {
            viewModel.PropertyChanged -= handler;
            tcs.TrySetResult(null);
        }

        return tcs.Task;
    }

    private static Task WaitForPageLoadedAsync(Page page)
    {
        if (page.IsLoaded)
            return Task.CompletedTask;

        var tcs = new TaskCompletionSource<object?>();
        RoutedEventHandler? onLoaded = null;
        onLoaded = (s, e) =>
        {
            page.Loaded -= onLoaded;
            tcs.TrySetResult(null);
        };
        page.Loaded += onLoaded;
        return tcs.Task;
    }

    private void GamepadWindow_PreviewGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject dependencyObject)
            return;

        Control? control = dependencyObject as Control ?? WPFUtils.FindParent<Control>(dependencyObject);
        if (control is null || !WPFUtils.CanTarget(control, this, includeContentRules: true))
            return;

        gamepadFocusManager.TrackFocusedControl(control);
        GamepadFocusManagerOnFocused(control);
    }

    private void GamepadWindow_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // do something
    }

    public bool TryGoBack()
    {
        // Don't go back if the nav pane is overlayed.
        if (navView.IsPaneOpen &&
            (navView.DisplayMode == NavigationViewDisplayMode.Compact ||
             navView.DisplayMode == NavigationViewDisplayMode.Minimal))
            return false;

        if (ContentFrame.Content is LibraryPage currentLibraryPage && currentLibraryPage.TryGoBack())
            return true;

        if (ContentFrame.Content is LayoutPage currentLayoutPage && currentLayoutPage.TryGoBack())
            return true;

        if (!ContentFrame.CanGoBack)
            return false;

        ContentFrame.GoBack();
        return true;
    }

    private void GamepadUIMore_Click(object sender, RoutedEventArgs e)
    {
        UIHelper.TryInvoke(() => gamepadFocusManager.TryMore());
    }

    private void GamepadUINavigation_Click(object sender, RoutedEventArgs e)
    {
        navView.IsPaneOpen = !navView.IsPaneOpen;
    }

    private void GamepadUISelect_Click(object sender, RoutedEventArgs e)
    {
        UIHelper.TryInvoke(() => gamepadFocusManager.TrySelect());
    }

    private void GamepadUIBack_Click(object sender, RoutedEventArgs e)
    {
        UIHelper.TryInvoke(() => gamepadFocusManager.TryGoBack());
    }

    private void GamepadUIToggle_Click(object sender, RoutedEventArgs e)
    {
        UIHelper.TryInvoke(() => gamepadFocusManager.TryToggle());
    }

    private void GamepadUIOptions_Click(object sender, RoutedEventArgs e)
    {
        ShowLibraryOptions();
    }

    private void On_Navigated(object sender, NavigationEventArgs e)
    {
        PageArtwork.Content = e.Content is LibraryPage or ProfilesPage ? ((Page)e.Content).DataContext : null;

        if (ContentFrame.SourcePageType is not null)
        {
            CurrentPageName = ContentFrame.CurrentSourcePageType.Name;

            // Update previous navigation item
            prevNavItemTag = CurrentPageName;

            var NavViewItem = navView.MenuItems.OfType<NavigationViewItem>()
                .Concat(navView.FooterMenuItems.OfType<NavigationViewItem>())
                .FirstOrDefault(n => n.Tag is not null && n.Tag.Equals(CurrentPageName));

            if (!(NavViewItem is null))
                navView.SelectedItem = NavViewItem;

            navView.Header = new TextBlock() { Text = ((Page)e.Content).Title };
        }
    }

    #endregion
}