using HandheldCompanion.Controllers;
using HandheldCompanion.Helpers;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Managers.Desktop;
using HandheldCompanion.Misc;
using HandheldCompanion.ViewModels;
using HandheldCompanion.Views.Classes;
using HandheldCompanion.Views.QuickPages;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;
using iNKORE.UI.WPF.Modern.Helpers.Styles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Navigation;
using System.Windows.Threading;
using Windows.System.Power;
using WpfScreenHelper;
using WpfScreenHelper.Enum;
using static HandheldCompanion.WinAPI;
using ModernWindowHelper = iNKORE.UI.WPF.Modern.Controls.Helpers.WindowHelper;
using Page = System.Windows.Controls.Page;
using PowerLineStatus = System.Windows.Forms.PowerLineStatus;
using Screen = WpfScreenHelper.Screen;
using SystemInformation = System.Windows.Forms.SystemInformation;
using SystemManager = HandheldCompanion.Managers.SystemManager;
using SystemPowerManager = Windows.System.Power.PowerManager;

namespace HandheldCompanion.Views.Windows;

/// <summary>
///     Interaction logic for QuickTools.xaml
/// </summary>
public partial class OverlayQuickTools : GamepadWindow
{
    public override string HomePageKey => "QuickHomePage";

    // animation state
    private double _targetTop;   // on-screen Y

    private int QuickToolsLocation = 0;
    private bool HasAnimation = false;

    // page vars
    private readonly Dictionary<string, Page> _pages = [];

    private bool AutoHide;
    private bool isClosing;

    private readonly DispatcherTimer clockUpdateTimer;
    private string? _lastTimeString;

    private bool _pendingBackdropRefresh;

    public QuickHomePage homePage = null!;
    public QuickDevicePage devicePage = null!;
    public QuickPerformancePage performancePage = null!;
    public QuickProfilesPage profilesPage = null!;
    public QuickOverlayPage overlayPage = null!;
    public QuickApplicationsPage applicationsPage = null!;
    public QuickKeyboardPage keyboardPage = null!;

    private static OverlayQuickTools CurrentWindow = null!;
    public string prevNavItemTag = string.Empty;

    public OverlayQuickTools()
    {
        CurrentWindow = this;

        DataContext = new OverlayQuickToolsViewModel(this);
        InitializeComponent();

        // used by gamepad navigation
        Tag = "QuickTools";

        ThemeManager.AddActualThemeChangedHandler(this, Window_ActualThemeChanged);

        _MaxHeight = MaxHeight;
        _MaxWidth = MaxWidth;

        ContentDialog.Closed += ContentDialog_Closed;
        ContentDialog.Opened += ContentDialog_Opened;

        Width = (int)Math.Max(MinWidth, ManagerFactory.settingsManager.GetDouble("QuickToolsWidth"));
        Height = (int)Math.Max(MinHeight, ManagerFactory.settingsManager.GetDouble("QuickToolsHeight"));

        clockUpdateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        clockUpdateTimer.Tick += UpdateTime;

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
        switch (ManagerFactory.multimediaManager.Status)
        {
            default:
            case ManagerStatus.Initializing:
                ManagerFactory.multimediaManager.Initialized += MultimediaManager_Initialized;
                break;
            case ManagerStatus.Initialized:
                QueryMultimedia();
                break;
        }

        // raise events
        switch (ManagerFactory.processManager.Status)
        {
            default:
            case ManagerStatus.Initializing:
                ManagerFactory.processManager.Initialized += ProcessManager_Initialized;
                break;
            case ManagerStatus.Initialized:
                QueryForeground();
                break;
        }

        // manage events
        ControllerManager.Initialized += ControllerManager_Initialized;
        SystemManager.Initialized += SystemManager_Initialized;

        // raise events
        if (ControllerManager.IsInitialized)
            ControllerManager_Initialized();
        if (SystemManager.IsInitialized)
            SystemManager_Initialized();

        // load gamepad navigation manager
        gamepadFocusManager = new(this, ContentFrame, navView);
    }

    public ContentDialog LaunchProfileContentDialog => FindName("LaunchProfileDialog") as ContentDialog
        ?? throw new InvalidOperationException("LaunchProfileDialog was not found.");

    protected virtual void QuerySettings()
    {
        // manage events
        ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

        // raise events
        SettingsManager_SettingValueChanged("QuickToolsLocation", ManagerFactory.settingsManager.GetString("QuickToolsLocation"), false, true);
        SettingsManager_SettingValueChanged("QuickToolsAutoHide", ManagerFactory.settingsManager.GetString("QuickToolsAutoHide"), false, true);
        SettingsManager_SettingValueChanged("QuickToolsDevicePath", ManagerFactory.settingsManager.GetString("QuickToolsDevicePath"), false, true);
        SettingsManager_SettingValueChanged("QuickToolsSlideAnimation", ManagerFactory.settingsManager.GetString("QuickToolsSlideAnimation"), false, true);
    }

    protected virtual void SettingsManager_Initialized()
    {
        QuerySettings();
    }

    private void QueryMultimedia()
    {
        // manage events
        ManagerFactory.multimediaManager.DisplaySettingsChanged += MultimediaManager_DisplaySettingsChanged;

        // raise events
        if (ManagerFactory.multimediaManager.PrimaryDesktop is not null)
            MultimediaManager_DisplaySettingsChanged(ManagerFactory.multimediaManager.PrimaryDesktop, ManagerFactory.multimediaManager.PrimaryDesktop.GetResolution());
    }

    private void MultimediaManager_Initialized()
    {
        QueryMultimedia();
    }

    private void ProcessManager_Initialized()
    {
        QueryForeground();
    }

    private void QueryForeground()
    {
        // manage events
        ManagerFactory.processManager.RawForeground += ProcessManager_RawForeground;

        // raise events
        ProcessManager_RawForeground(GetForegroundWindow());
    }

    private void ProcessManager_RawForeground(nint hWnd)
    {
        if (hWnd != hwndSource.Handle && AutoHide && !isClosing)
        {
            // Use async dispatch to avoid deadlock during shutdown
            UIHelper.TryBeginInvoke(() =>
            {
                HideInstant();
            });
        }
    }

    private void ControllerManager_Initialized()
    {
        // manage events
        ControllerManager.ControllerSelected += ControllerManager_ControllerSelected;
        ControllerManager.ControllerUnplugged += ControllerManager_ControllerUnplugged;

        // raise events
        if (ControllerManager.HasTargetController && ControllerManager.GetTarget() is IController controller)
            ControllerManager_ControllerSelected(controller);
    }

    private void SystemManager_Initialized()
    {
        // manage events
        SystemManager.PowerStatusChanged += PowerManager_PowerStatusChanged;

        // raise events
        PowerManager_PowerStatusChanged(SystemInformation.PowerStatus);
    }

    public void loadPages()
    {
        // create pages
        homePage = new("quickhome");
        devicePage = new("quickdevice");
        profilesPage = new("quickprofiles");
        overlayPage = new QuickOverlayPage();
        performancePage = new QuickPerformancePage();
        applicationsPage = new("quickapplications");
        keyboardPage = new("quickkeyboard");

        _pages.Add("QuickHomePage", homePage);
        _pages.Add("QuickDevicePage", devicePage);
        _pages.Add("QuickProfilesPage", profilesPage);
        _pages.Add("QuickOverlayPage", overlayPage);
        _pages.Add("QuickPerformancePage", performancePage);
        _pages.Add("QuickApplicationsPage", applicationsPage);
        _pages.Add("QuickKeyboardPage", keyboardPage);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        int exStyle = WinAPI.GetWindowLong(hwndSource.Handle, GWL_EXSTYLE);
        WinAPI.SetWindowLong(hwndSource.Handle, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE);
        WinAPI.SetWindowPos(hwndSource.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        UpdateLocation();
        Top = _targetTop;   // otherwise start at the resting Y

        if (_pendingBackdropRefresh && IsVisible)
            RefreshBackdrop();
    }

    public static OverlayQuickTools GetCurrent()
    {
        return CurrentWindow;
    }

    private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        // UI thread
        UIHelper.TryBeginInvoke(() =>
        {
            switch (name)
            {
                case "QuickToolsLocation":
                    UpdateLocation();
                    break;
                case "QuickToolsAutoHide":
                    AutoHide = Convert.ToBoolean(value);
                    break;
                case "QuickToolsDevicePath":
                    UpdateLocation();
                    break;
                case "QuickToolsSlideAnimation":
                    HasAnimation = Convert.ToBoolean(value);
                    break;
            }
        });
    }

    private void ControllerManager_ControllerSelected(IController Controller)
    {
        // UI thread
        UIHelper.TryBeginInvoke(() =>
        {
            QTLB.Glyph = Controller.GetGlyph(ButtonFlags.L1);
            QTRB.Glyph = Controller.GetGlyph(ButtonFlags.R1);
            UpdateControllerBattery();
        });
    }

    private void ControllerManager_ControllerUnplugged(IController controller, bool isPowerCycling, bool wasTarget)
    {
        if (wasTarget)
            UIHelper.TryBeginInvoke(UpdateControllerBattery);
    }

    private void UpdateControllerBattery()
    {
        IController? controller = ControllerManager.GetTarget();
        var batteries = controller?.GetBatteries() ?? Array.Empty<ControllerBattery>();
        if (batteries.Count != 0)
        {
            var entries = batteries.Select(battery =>
            {
                string levelText = "—";
                string glyph = "\uE897";
                string status;
                if (battery.IsConnected == false)
                {
                    glyph = "\uE711";
                    status = Properties.Resources.Enum_HIDstatus_Disconnected;
                }
                else
                {
                    if (battery.Percent is >= 0 and <= 100)
                    {
                        levelText = $"{battery.Percent}%";
                        string key = $"Battery{(battery.IsCharging == true ? "Charging" : string.Empty)}{battery.Percent / 10}";
                        SystemManager.PowerStatusIcon.TryGetValue(key, out glyph);
                    }
                    else if (battery.Level.HasValue)
                    {
                        levelText = battery.Level.Value.ToString();
                        string iconLevel = battery.Level.Value switch
                        {
                            ControllerBatteryLevel.Empty => "0",
                            ControllerBatteryLevel.Low => "2",
                            ControllerBatteryLevel.Medium => "5",
                            ControllerBatteryLevel.Full => "10",
                            _ => "Unknown"
                        };
                        string key = $"Battery{(battery.IsCharging == true ? "Charging" : string.Empty)}{iconLevel}";
                        SystemManager.PowerStatusIcon.TryGetValue(key, out glyph);
                    }
                    else if (battery.IsCharging == true)
                    {
                        glyph = "\uE945";
                    }

                    if (battery.IsCharging == true)
                        status = "Charging";
                    else if (battery.IsCharging == false)
                        status = "Not charging";
                    else
                        status = "Charging status unknown";

                    if (battery.IsDocked == true)
                        status += ", docked";
                    else if (battery.IsDocked == false && battery.IsConnected == true)
                        status += ", wireless";
                }

                string text = $"{battery.Label} {levelText}".Trim();
                return new { Text = text, Glyph = glyph, Description = $"{controller} {text}: {status}" };
            }).ToArray();
            ControllerBatteryEntries.ItemsSource = entries;
            ControllerBatteryIndicator.Visibility = Visibility.Visible;
        }
        else
        {
            ControllerBatteryIndicator.Visibility = Visibility.Collapsed;
            ControllerBatteryEntries.ItemsSource = null;
        }
    }

    private void MultimediaManager_DisplaySettingsChanged(DesktopScreen desktopScreen, ScreenResolution resolution)
    {
        UpdateLocation();
    }

    private readonly double _MaxHeight;
    private readonly double _MaxWidth;
    private double _Top = 0;
    private double _Left = 0;

    private void UpdateLocation()
    {
        // pull quicktools settings
        QuickToolsLocation = ManagerFactory.settingsManager.GetInt("QuickToolsLocation");
        string DevicePath = ManagerFactory.settingsManager.GetString("QuickToolsDevicePath");
        string DeviceName = ManagerFactory.settingsManager.GetString("QuickToolsDeviceName");

        // Use a thread-safe enumeration to find the screen with the specified friendly name
        DesktopScreen? friendlyScreen = null;
        foreach (KeyValuePair<string, DesktopScreen> screen in ManagerFactory.multimediaManager.AllScreens)
        {
            if (screen.Value.DevicePath.Equals(DevicePath) || screen.Value.FriendlyName.Equals(DeviceName))
            {
                friendlyScreen = screen.Value;
                break;
            }
        }

        // Default to PrimaryDesktop if no matching screen is found
        friendlyScreen ??= ManagerFactory.multimediaManager.PrimaryDesktop;

        if (friendlyScreen is null)
            return;

        // Find the corresponding Screen object
        Screen? targetScreen = Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName.Equals(friendlyScreen.screen.DeviceName));
        if (targetScreen is null)
            return;

        // UI thread
        UIHelper.TryInvoke(() =>
        {
            // Common settings across cases 0 and 1
            MaxWidth = (int)Math.Min(_MaxWidth, targetScreen.WpfBounds.Width);
            Width = 540; // (int)Math.Max(MinWidth, ManagerFactory.settingsManager.GetDouble("QuickToolsWidth"));
            MaxHeight = Math.Min(targetScreen.WpfBounds.Height - (Margin.Top + Margin.Bottom), _MaxHeight);
            Height = MinHeight = MaxHeight;
            WindowStyle = WindowStyle.ToolWindow; // default style

            switch (QuickToolsLocation)
            {
                case 2: // Maximized
                    MaxWidth = double.PositiveInfinity;
                    MaxHeight = double.PositiveInfinity;
                    WindowStyle = WindowStyle.None;
                    break;
            }

            switch (QuickToolsLocation)
            {
                case 0: // TopLeft
                    this.SetWindowPosition(WindowPositions.TopLeft, targetScreen);
                    break;

                case 1: // TopRight
                    this.SetWindowPosition(WindowPositions.TopRight, targetScreen);
                    break;

                case 2: // Maximized
                    this.SetWindowPosition(WindowPositions.Maximize, targetScreen);
                    break;

                case 3: // BottomLeft
                    this.SetWindowPosition(WindowPositions.BottomLeft, targetScreen);
                    break;

                case 4: // BottomRight
                    this.SetWindowPosition(WindowPositions.BottomRight, targetScreen);
                    break;

                case 5: // BottomCenter
                    this.SetWindowPosition(WindowPositions.Bottom, targetScreen);
                    Width = 640;
                    break;
            }

            switch (QuickToolsLocation)
            {
                case 0: // TopLeft
                    Top += Margin.Top;
                    Left += Margin.Left;
                    break;

                case 1: // TopRight
                    Top += Margin.Top;
                    Left -= Margin.Right;
                    break;

                case 3: // BottomLeft
                    Top -= Margin.Bottom;
                    Left += Margin.Left;
                    break;

                case 4: // BottomRight
                    Top -= Margin.Bottom;
                    Left -= Margin.Right;
                    break;

                case 5: // BottomCenter
                    Top -= Margin.Bottom;
                    Left = (targetScreen.WpfBounds.Width / 2) - (Width / 2);
                    break;
            }

            // used by SlideIn/SlideOut
            _Top = Top;
            _Left = Left;
        });

        // WpfBounds "bottom" = Top + Height
        double workTop = targetScreen.WpfBounds.Top;
        double workHeight = targetScreen.WpfBounds.Height;
        double workBottom = workTop + workHeight;

        // when sliding, we want to end at _Top and start just below the work area (to avoid flicker)
        _targetTop = _Top;

        UpdateStyle();
    }

    private bool _pendingHide;
    private bool _dialogOpen;

    private void ContentDialog_Opened(object? sender, ContentDialogOpenedEventArgs e)
    {
        _dialogOpen = true;
    }

    private void ContentDialog_Closed(object? sender, ContentDialogClosedEventArgs e)
    {
        if (_pendingHide)
        {
            _pendingHide = false;
            Dialog.Reset(this);

            // use your existing safe hide
            try { Hide(true); } catch { }
            Top = _targetTop;
        }

        _dialogOpen = false;
    }

    private void ShowInstant()
    {
        UpdateLocation();
        Left = _Left;
        Top = _targetTop;

        try { Show(); } catch { }
        // Re-assert topmost without activating — avoids triggering WinEvent foreground-change
        WinAPI.SetWindowPos(hwndSource.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void HideInstant()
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

        try { Hide(true); } catch { }
        Top = _targetTop;
    }

    private void PowerManager_PowerStatusChanged(PowerStatus status)
    {
        // UI thread
        UIHelper.TryInvoke(() =>
        {
            var BatteryLifePercent = (int)Math.Truncate(status.BatteryLifePercent * 100.0f);
            BatteryIndicatorPercentage.Text = $"{BatteryLifePercent}%";

            // get status key
            var KeyStatus = string.Empty;
            switch (status.PowerLineStatus)
            {
                case PowerLineStatus.Online:
                    KeyStatus = "Charging";
                    break;
                default:
                    {
                        var energy = SystemPowerManager.EnergySaverStatus;
                        switch (energy)
                        {
                            case EnergySaverStatus.On:
                                KeyStatus = "Saver";
                                break;
                        }
                    }
                    break;
            }

            // get battery key
            var KeyValue = (int)Math.Truncate(status.BatteryLifePercent * 10);

            // set key
            var Key = $"Battery{KeyStatus}{KeyValue}";

            if (SystemManager.PowerStatusIcon.TryGetValue(Key, out var glyph))
                BatteryIndicatorIcon.Glyph = glyph;

            if (status.BatteryLifeRemaining > 0)
            {
                var time = TimeSpan.FromSeconds(status.BatteryLifeRemaining);

                string remaining;
                if (status.BatteryLifeRemaining >= 3600)
                    remaining = $"{time.Hours}h {time.Minutes}min";
                else
                    remaining = $"{time.Minutes}min";

                BatteryIndicatorLifeRemaining.Text = $"({remaining} remaining)";
                BatteryIndicatorLifeRemaining.Visibility = Visibility.Visible;
            }
            else
            {
                BatteryIndicatorLifeRemaining.Text = string.Empty;
                BatteryIndicatorLifeRemaining.Visibility = Visibility.Collapsed;
            }
        });
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        gamepadFocusManager.Loaded();
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // prevent activation on mouse click
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }

        switch (msg)
        {
            case WM_INPUTLANGCHANGE:
                break;

            case WM_SYSCOMMAND:
                {
                    int command = wParam.ToInt32() & 0xfff0;
                    if (command == SC_MOVE)
                        handled = true;
                }
                break;

            case WM_ACTIVATE:
                {
                    handled = true;
                    UpdateStyle();
                }
                break;
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    public void SetVisibility(Visibility visibility)
    {
        // UI thread
        UIHelper.TryInvoke(() =>
        {
            this.Visibility = visibility;
        });
    }

    public void ToggleVisibility()
    {
        UIHelper.TryInvoke(() =>
        {
            if (!IsVisible || Visibility != Visibility.Visible)
            {
                IsHitTestVisible = true;
                ShowInstant();
            }
            else
            {
                HideInstant();
                IsHitTestVisible = false;
            }
        }, DispatcherPriority.Normal);
    }

    protected override void Window_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        switch (Visibility)
        {
            case Visibility.Collapsed:
            case Visibility.Hidden:
                if (ContentFrame.Content is Page hiddenPage && hiddenPage.DataContext is BaseViewModel hiddenViewModel)
                {
                    if (hiddenViewModel is OverlayPageViewModel overlayViewModel)
                        overlayViewModel.OnPageUnloaded();
                    else if (hiddenViewModel is PerformancePageViewModel performanceViewModel)
                        performanceViewModel.OnPageUnloaded();
                }

                InvokeLostGamepadWindowFocus();
                clockUpdateTimer.Stop();
                break;

            case Visibility.Visible:
                if (ContentFrame.Content is Page visiblePage && visiblePage.DataContext is BaseViewModel visibleViewModel)
                {
                    if (visibleViewModel is OverlayPageViewModel overlayViewModel)
                        overlayViewModel.OnPageLoaded();
                    else if (visibleViewModel is PerformancePageViewModel performanceViewModel)
                        performanceViewModel.OnPageLoaded();
                }

                if (_pendingBackdropRefresh)
                    RefreshBackdrop();

                UpdateStyle();
                UpdateTime(null, EventArgs.Empty);

                InvokeGotGamepadWindowFocus();
                clockUpdateTimer.Start();
                break;
        }

        base.Window_VisibleChanged(sender, e);
    }

    public void UpdateStyle()
    {
        if (hwndSource is null)
            return;

        WinAPI.SendMessage(hwndSource.Handle, WM_NCACTIVATE, (IntPtr)WM_NCACTIVATE, IntPtr.Zero);
    }

    private void Window_ActualThemeChanged(object sender, RoutedEventArgs e)
    {
        _pendingBackdropRefresh = true;

        if (IsVisible)
            RefreshBackdrop();
    }

    private void RefreshBackdrop()
    {
        if (hwndSource is null)
            return;

        _pendingBackdropRefresh = false;

        // Non-activating windows need an explicit frame refresh for DWM to pick up the new tint.
        if (ThemeManager.GetActualTheme(this) == ElementTheme.Dark)
            this.ApplyDarkMode();
        else
            this.RemoveDarkMode();

        BackdropHelper.Apply(this, ModernWindowHelper.GetSystemBackdropType(this));
        WinAPI.SetWindowPos(hwndSource.Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        // position and size settings
        ManagerFactory.settingsManager.SetProperty("QuickToolsWidth", ActualWidth);

        e.Cancel = !isClosing;

        if (!isClosing)
            ToggleVisibility();
        else
        {
            ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
            ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
            ManagerFactory.multimediaManager.Initialized -= MultimediaManager_Initialized;
            ManagerFactory.multimediaManager.DisplaySettingsChanged -= MultimediaManager_DisplaySettingsChanged;
            ManagerFactory.processManager.Initialized -= ProcessManager_Initialized;
            ManagerFactory.processManager.RawForeground -= ProcessManager_RawForeground;
            ControllerManager.Initialized -= ControllerManager_Initialized;
            ControllerManager.ControllerSelected -= ControllerManager_ControllerSelected;
            ControllerManager.ControllerUnplugged -= ControllerManager_ControllerUnplugged;
            SystemManager.Initialized -= SystemManager_Initialized;
            SystemManager.PowerStatusChanged -= PowerManager_PowerStatusChanged;
            ThemeManager.RemoveActualThemeChangedHandler(this, Window_ActualThemeChanged);
            clockUpdateTimer.Stop();
            clockUpdateTimer.Tick -= UpdateTime;
            devicePage.Dispose();
            overlayPage.Dispose();
            performancePage.Dispose();
            keyboardPage.Dispose();
            homePage.Dispose();
            profilesPage.Dispose();
        }
    }

    public void Close(bool v)
    {
        isClosing = v;
        Close();

        // Page cleanup is now handled by Unloaded events
        applicationsPage.Close();
    }

    #region navView

    private void navView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not null)
        {
            NavigationViewItem navItem = (NavigationViewItem)args.InvokedItemContainer;
            string navItemTag = (string)navItem.Tag;

            // navigate
            NavView_Navigate(navItemTag, true);
        }
    }

    private void NavView_Navigate(string navItemTag, bool focusNavigationItem)
    {
        // Find and select the matching menu item
        navView.SelectedItem = navView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item => item.Tag?.ToString() == navItemTag);

        if (focusNavigationItem)
        {
            NavigationViewItem? selectedItem = navView.SelectedItem as NavigationViewItem;
            gamepadFocusManager.Focus(selectedItem);
        }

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

    public void NavView_Navigate(Page _page)
    {
        ContentFrame.Navigate(_page);
    }

    private void navView_Loaded(object sender, RoutedEventArgs e)
    {
        // Add handler for ContentFrame navigation.
        ContentFrame.Navigated += On_Navigated;

        // navigate
        NavigateToPage("QuickHomePage");
    }

    private void navView_BackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
    {
        TryGoBack();
    }

    private bool TryGoBack()
    {
        if (!ContentFrame.CanGoBack)
            return false;

        // Don't go back if the nav pane is overlayed.
        if (navView.IsPaneOpen &&
            (navView.DisplayMode == NavigationViewDisplayMode.Compact ||
             navView.DisplayMode == NavigationViewDisplayMode.Minimal))
            return false;

        ContentFrame.GoBack();
        return true;
    }

    private void On_Navigated(object sender, NavigationEventArgs e)
    {
        if (ContentFrame.SourcePageType is not null)
        {
            // Update previous navigation item
            prevNavItemTag = ContentFrame.CurrentSourcePageType.Name;

            // Sync the NavigationView selected item to the current page (handles back navigation)
            navView.SelectedItem = navView.MenuItems
                .OfType<NavigationViewItem>()
                .FirstOrDefault(item => item.Tag?.ToString() == prevNavItemTag);
        }
    }

    private void UpdateTime(object? sender, EventArgs e)
    {
        UpdateControllerBattery();
        var timeFormat = CultureInfo.InstalledUICulture.DateTimeFormat.ShortTimePattern;
        Time.Text = DateTime.Now.ToString(timeFormat);
    }

    internal nint GetHandle()
    {
        return hwndSource.Handle;
    }

    #endregion

    private void QuicKeyboard_Click(object sender, RoutedEventArgs e)
    {
        NavigateToPage("QuickKeyboardPage");
    }

    private void QuickTrackpad_Click(object sender, RoutedEventArgs e)
    {
        NavigateToPage("QuickTrackpadPage");
    }

    private void QuickGoBack_Click(object sender, RoutedEventArgs e)
    {
        TryGoBack();
    }
}