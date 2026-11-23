using HandheldCompanion.Controllers;
using HandheldCompanion.Helpers;
using HandheldCompanion.Managers;
using HandheldCompanion.Shared;
using HandheldCompanion.Utils;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using static HandheldCompanion.Managers.ControllerManager;

namespace HandheldCompanion.ViewModels
{
    public class ControllerPageViewModel : BaseViewModel
    {
        public string HidModeValue
        {
            get => ManagerFactory.settingsManager.GetInt("HIDmode").ToString();
            set
            {
                if (int.TryParse(value, out int mode) && Enum.IsDefined(typeof(HIDmode), mode)
                    && ManagerFactory.profileManager.GetCurrent().HID == HIDmode.NotSelected
                    && mode != ManagerFactory.settingsManager.GetInt("HIDmode"))
                    ManagerFactory.settingsManager.SetProperty("HIDmode", mode);
            }
        }

        public int HidStatusIndex
        {
            get => ManagerFactory.settingsManager.GetInt("HIDstatus");
            set { if (value >= 0 && value != HidStatusIndex) ManagerFactory.settingsManager.SetProperty("HIDstatus", value); }
        }

        public int MasterIntervalIndex
        {
            get => ManagerFactory.settingsManager.GetInt("MasterInterval");
            set { if (value >= 0 && value != MasterIntervalIndex) ManagerFactory.settingsManager.SetProperty("MasterInterval", value); }
        }

        public int ControllerPlugBehaviorIndex
        {
            get => ManagerFactory.settingsManager.GetInt("ControllerPlugBehavior");
            set { if (value >= 0 && value != ControllerPlugBehaviorIndex) ManagerFactory.settingsManager.SetProperty("ControllerPlugBehavior", value); }
        }

        public int SteamControllerModeIndex
        {
            get => ManagerFactory.settingsManager.GetInt("SteamControllerMode");
            set { if (value >= 0 && value != SteamControllerModeIndex) ManagerFactory.settingsManager.SetProperty("SteamControllerMode", value); }
        }

        public int SelectedSlotManagementModeIndex
        {
            get => ControllerSlotManagementModeIndex;
            set
            {
                if (value >= 0 && value <= 1 && value != ManagerFactory.settingsManager.GetInt("ControllerSlotManagementMode"))
                    ManagerFactory.settingsManager.SetProperty("ControllerSlotManagementMode", value);
            }
        }

        public bool LayoutManagerReady => ManagerFactory.layoutManager.IsReady;

        private bool _CanRumble;
        public bool CanRumble
        {
            get
            {
                return _CanRumble;
            }
            set
            {
                if (_CanRumble != value)
                {
                    _CanRumble = value;
                    OnPropertyChanged(nameof(CanRumble));
                }
            }
        }

        private Visibility _RemoteBroadcastingVisibility = Visibility.Collapsed;
        public Visibility RemoteBroadcastingVisibility
        {
            get => _RemoteBroadcastingVisibility;
            private set
            {
                if (value != _RemoteBroadcastingVisibility)
                {
                    _RemoteBroadcastingVisibility = value;
                    OnPropertyChanged(nameof(RemoteBroadcastingVisibility));
                }
            }
        }

        private string _RemoteBroadcastingMessage = string.Empty;
        public string RemoteBroadcastingMessage
        {
            get => _RemoteBroadcastingMessage;
            private set
            {
                if (value != _RemoteBroadcastingMessage)
                {
                    _RemoteBroadcastingMessage = value;
                    OnPropertyChanged(nameof(RemoteBroadcastingMessage));
                }
            }
        }

        private bool _isMasterIntervalInfoBarOpen;
        public bool IsMasterIntervalInfoBarOpen
        {
            get => _isMasterIntervalInfoBarOpen;
            private set
            {
                if (_isMasterIntervalInfoBarOpen != value)
                {
                    _isMasterIntervalInfoBarOpen = value;
                    OnPropertyChanged(nameof(IsMasterIntervalInfoBarOpen));
                }
            }
        }

        private bool _isMasterIntervalSettingEnabled = true;
        public bool IsMasterIntervalSettingEnabled
        {
            get => _isMasterIntervalSettingEnabled;
            private set
            {
                if (_isMasterIntervalSettingEnabled != value)
                {
                    _isMasterIntervalSettingEnabled = value;
                    OnPropertyChanged(nameof(IsMasterIntervalSettingEnabled));
                }
            }
        }

        private string _masterIntervalInfoBarTitle = "Update rate bypassed";
        public string MasterIntervalInfoBarTitle
        {
            get => _masterIntervalInfoBarTitle;
            private set
            {
                if (_masterIntervalInfoBarTitle != value)
                {
                    _masterIntervalInfoBarTitle = value;
                    OnPropertyChanged(nameof(MasterIntervalInfoBarTitle));
                }
            }
        }

        private string _masterIntervalInfoBarMessage = string.Empty;
        public string MasterIntervalInfoBarMessage
        {
            get => _masterIntervalInfoBarMessage;
            private set
            {
                if (_masterIntervalInfoBarMessage != value)
                {
                    _masterIntervalInfoBarMessage = value;
                    OnPropertyChanged(nameof(MasterIntervalInfoBarMessage));
                }
            }
        }

        public BitmapImage Artwork
        {
            get
            {
                switch (VirtualManager.HIDmode)
                {
                    default:
                    case HIDmode.Xbox360Controller:
                        return LibraryResources.Xbox360Big;
                    case HIDmode.SwitchProController:
                        return LibraryResources.SwitchProBig;
                    case HIDmode.SteamController:
                        return LibraryResources.SteamControllerBig;
                    case HIDmode.DualShock4Controller:
                        return LibraryResources.DualShock4Big;
                    case HIDmode.DualSenseController:
                        return LibraryResources.DualSenseBig;
                    case HIDmode.SteamDeckController:
                        return LibraryResources.SteamDeckBig;
                }
            }
        }

        public ObservableCollection<ControllerViewModel> PhysicalControllers { get; set; } = [];
        public ObservableCollection<ControllerViewModel> RemoteControllers { get; set; } = [];
        public ObservableCollection<ControllerViewModel> VirtualControllers { get; set; } = [];
        public ICommand ScanHardwareCommand { get; private set; }
        public ICommand DisconnectRemoteControllerCommand { get; private set; }
        public ICommand OpenWindowsControl { get; private set; }
        public ICommand NavigateSettings { get; private set; }

        private Visibility _ScanHardwareVisibility = Visibility.Collapsed;
        public Visibility ScanHardwareVisibility
        {
            get => _ScanHardwareVisibility;
            set
            {
                if (value != _ScanHardwareVisibility)
                {
                    _ScanHardwareVisibility = value;
                    OnPropertyChanged(nameof(ScanHardwareVisibility));
                    OnPropertyChanged(nameof(IsScanningHardware));
                }
            }
        }

        public bool IsScanningHardware => _ScanHardwareVisibility == Visibility.Visible;

        private Visibility _PhysicalDevicesVisibility = Visibility.Collapsed;
        public Visibility PhysicalDevicesVisibility
        {
            get => _PhysicalDevicesVisibility;
            set
            {
                if (value != _PhysicalDevicesVisibility)
                {
                    _PhysicalDevicesVisibility = value;
                    OnPropertyChanged(nameof(PhysicalDevicesVisibility));
                }
            }
        }

        private Visibility _RemoteDevicesVisibility = Visibility.Collapsed;
        public Visibility RemoteDevicesVisibility
        {
            get => _RemoteDevicesVisibility;
            private set
            {
                if (value != _RemoteDevicesVisibility)
                {
                    _RemoteDevicesVisibility = value;
                    OnPropertyChanged(nameof(RemoteDevicesVisibility));
                }
            }
        }

        private Visibility _WarningNoPhysicalVisibility = Visibility.Collapsed;
        public Visibility WarningNoPhysicalVisibility
        {
            get => _WarningNoPhysicalVisibility;
            set
            {
                if (value != _WarningNoPhysicalVisibility)
                {
                    _WarningNoPhysicalVisibility = value;
                    OnPropertyChanged(nameof(WarningNoPhysicalVisibility));
                }
            }
        }

        private Visibility _VirtualDevicesVisibility = Visibility.Collapsed;
        public Visibility VirtualDevicesVisibility
        {
            get => _VirtualDevicesVisibility;
            set
            {
                if (value != _VirtualDevicesVisibility)
                {
                    _VirtualDevicesVisibility = value;
                    OnPropertyChanged(nameof(VirtualDevicesVisibility));
                }
            }
        }

        private Visibility _WarningNoVirtualVisibility = Visibility.Collapsed;
        public Visibility WarningNoVirtualVisibility
        {
            get => _WarningNoVirtualVisibility;
            set
            {
                if (value != _WarningNoVirtualVisibility)
                {
                    _WarningNoVirtualVisibility = value;
                    OnPropertyChanged(nameof(WarningNoVirtualVisibility));
                }
            }
        }

        private Visibility _HintsNotMutedVisibility = Visibility.Collapsed;
        public Visibility HintsNotMutedVisibility
        {
            get => _HintsNotMutedVisibility;
            set
            {
                if (value != _HintsNotMutedVisibility)
                {
                    _HintsNotMutedVisibility = value;
                    OnPropertyChanged(nameof(HintsNotMutedVisibility));
                }
            }
        }

        private bool _ControllerSettingsEnabled = true;
        public bool ControllerSettingsEnabled
        {
            get => _ControllerSettingsEnabled;
            set
            {
                if (_ControllerSettingsEnabled != value)
                {
                    _ControllerSettingsEnabled = value;
                    OnPropertyChanged(nameof(ControllerSettingsEnabled));
                    OnPropertyChanged(nameof(ScanHardwareCardEnabled));
                }
            }
        }

        public bool ScanHardwareCardEnabled => ControllerSettingsEnabled && !_isScanning;

        private Visibility _SlotFixNowVisibility = Visibility.Collapsed;
        public Visibility SlotFixNowVisibility
        {
            get => _SlotFixNowVisibility;
            set
            {
                if (value != _SlotFixNowVisibility)
                {
                    _SlotFixNowVisibility = value;
                    OnPropertyChanged(nameof(SlotFixNowVisibility));
                }
            }
        }

        private Visibility _WarningVirtualNotSlot1Visibility = Visibility.Collapsed;
        public Visibility WarningVirtualNotSlot1Visibility
        {
            get => _WarningVirtualNotSlot1Visibility;
            set
            {
                if (value != _WarningVirtualNotSlot1Visibility)
                {
                    _WarningVirtualNotSlot1Visibility = value;
                    OnPropertyChanged(nameof(WarningVirtualNotSlot1Visibility));
                }
            }
        }

        private int _slotManagementModeIndex;
        public int ControllerSlotManagementModeIndex
        {
            get => _slotManagementModeIndex;
            set
            {
                if (_slotManagementModeIndex != value)
                {
                    _slotManagementModeIndex = value;
                    OnPropertyChanged(nameof(ControllerSlotManagementModeIndex));
                    OnPropertyChanged(nameof(SelectedSlotManagementModeIndex));
                    UpdateSlotFixVisibility();
                }
            }
        }

        private bool _hasSlotIssue;
        private bool _virtualNotInSlot1;
        private bool _isScanning;
        private int _hidStatus;

        private Visibility _HIDManagedByProfileVisibility = Visibility.Collapsed;
        public Visibility HIDManagedByProfileVisibility
        {
            get => _HIDManagedByProfileVisibility;
            set
            {
                if (value != _HIDManagedByProfileVisibility)
                {
                    _HIDManagedByProfileVisibility = value;
                    OnPropertyChanged(nameof(HIDManagedByProfileVisibility));
                }
            }
        }

        private Visibility _HIDManagedBySteamHybridVisibility = Visibility.Collapsed;
        public Visibility HIDManagedBySteamHybridVisibility
        {
            get => _HIDManagedBySteamHybridVisibility;
            set
            {
                if (value != _HIDManagedBySteamHybridVisibility)
                {
                    _HIDManagedBySteamHybridVisibility = value;
                    OnPropertyChanged(nameof(HIDManagedBySteamHybridVisibility));
                }
            }
        }

        private bool _HidModeEnabled = true;
        public bool HidModeEnabled
        {
            get => _HidModeEnabled;
            set
            {
                if (_HidModeEnabled != value)
                {
                    _HidModeEnabled = value;
                    OnPropertyChanged(nameof(HidModeEnabled));
                }
            }
        }

        private bool _virtualControllerSettingsEnabled = true;
        public bool VirtualControllerSettingsEnabled
        {
            get => _virtualControllerSettingsEnabled;
            private set
            {
                if (_virtualControllerSettingsEnabled != value)
                {
                    _virtualControllerSettingsEnabled = value;
                    OnPropertyChanged(nameof(VirtualControllerSettingsEnabled));
                }
            }
        }

        private Visibility _WarningConnectRetryingVisibility = Visibility.Collapsed;
        public Visibility WarningConnectRetryingVisibility
        {
            get => _WarningConnectRetryingVisibility;
            set
            {
                if (value != _WarningConnectRetryingVisibility)
                {
                    _WarningConnectRetryingVisibility = value;
                    OnPropertyChanged(nameof(WarningConnectRetryingVisibility));
                }
            }
        }

        private string _ConnectRetryMessage = string.Empty;
        public string ConnectRetryMessage
        {
            get => _ConnectRetryMessage;
            set
            {
                if (_ConnectRetryMessage != value)
                {
                    _ConnectRetryMessage = value;
                    OnPropertyChanged(nameof(ConnectRetryMessage));
                }
            }
        }

        public ControllerPageViewModel()
        {
            // Enable thread-safe access to the collection
            BindingOperations.EnableCollectionSynchronization(PhysicalControllers, _collectionLock);
            BindingOperations.EnableCollectionSynchronization(RemoteControllers, _collectionLock3);
            BindingOperations.EnableCollectionSynchronization(VirtualControllers, _collectionLock2);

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
            switch (ManagerFactory.layoutManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.layoutManager.Initialized += LayoutManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QueryLayouts();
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

            // manage events
            ControllerManager.Initialized += ControllerManager_Initialized;
            VirtualManager.Initialized += VirtualManager_Initialized;

            // raise events
            if (ControllerManager.IsInitialized)
                ControllerManager_Initialized();
            if (VirtualManager.IsInitialized)
                VirtualManager_Initialized();

            ScanHardwareCommand = new DelegateCommand(async () =>
            {
                if (_isScanning)
                    return;

                // set flags
                _isScanning = true;
                OnPropertyChanged(nameof(ScanHardwareCardEnabled));
                ScanHardwareVisibility = Visibility.Visible;

                try
                {
                    // get all physical controllers
                    foreach (IController controller in ControllerManager.GetPhysicalControllers<IController>())
                    {
                        // force unplug
                        string devicePath = controller.GetInstanceId();
                        if (ManagerFactory.deviceManager.FindDevice(devicePath) is not null)
                            ControllerManager.Unplug(controller);
                    }

                    await Task.Delay(2000);

                    // force (re)scan — run on a background thread; RefreshXInputAsync internally
                    // does multiple round-trips with up to 7 s of retries per device, so calling
                    // it synchronously here would block the UI for several seconds.
                    await Task.Run(ControllerManager.Rescan);
                }
                finally
                {
                    // clear flags
                    _isScanning = false;
                    OnPropertyChanged(nameof(ScanHardwareCardEnabled));
                    ScanHardwareVisibility = Visibility.Collapsed;
                }
            });

            DisconnectRemoteControllerCommand = new DelegateCommand(() =>
            {
                if (ControllerManager.GetTarget() is IController controller)
                    ControllerManager.DisconnectNetworkController(controller);
            });

            OpenWindowsControl = new DelegateCommand<string>(async (target) =>
            {
                // Full-trust (Win32) component
                Process.Start(new ProcessStartInfo("control.exe", target) { UseShellExecute = true });
            });

            NavigateSettings = new DelegateCommand<string>(async (target) =>
            {
                // Needed on .NET/WPF to invoke URI protocols
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            });
        }

        private void VirtualManager_Initialized()
        {
            // manage events
            VirtualManager.ControllerSelected += VirtualManager_ControllerSelected;
            VirtualManager.MasterIntervalOverrideChanged += VirtualManager_MasterIntervalOverrideChanged;
            VirtualManager.StatusChanged += VirtualManager_StatusChanged;

            // raise events
            VirtualManager_ControllerSelected(VirtualManager.HIDmode);
        }

        private void ControllerManager_Initialized()
        {
            // manage events
            ControllerManager.ControllerPlugged += ControllerPlugged;
            ControllerManager.ControllerUnplugged += ControllerUnplugged;
            ControllerManager.ControllerSelected += ControllerManager_ControllerSelected;
            ControllerManager.SteamHybridModeOverride += ControllerManager_SteamHybridModeOverride;
            ControllerManager.StatusChanged += ControllerManager_StatusChanged;
            ControllerManager.SlotIssueChanged += ControllerManager_SlotIssueChanged;
            NetworkControllerHelper.AuthorizationChanged += NetworkControllerHelper_AuthorizationChanged;

            // initialize slot issue state
            _hasSlotIssue = ControllerManager.HasSlotIssue;
            _virtualNotInSlot1 = ControllerManager.HasVirtualSlot1Issue;

            // raise events
            foreach (IController controller in ControllerManager.GetControllers<IController>())
                ControllerPlugged(controller, false);

            if (ControllerManager.HasTargetController && ControllerManager.GetTarget() is IController tController)
                ControllerManager_ControllerSelected(tController);
            else
                Refresh();
        }

        private void NetworkControllerHelper_AuthorizationChanged()
        {
            Application.Current?.Dispatcher.BeginInvoke(Refresh);
        }

        private void VirtualManager_ControllerSelected(HIDmode mode)
        {
            OnPropertyChanged(nameof(Artwork));
            UpdateMasterIntervalOverrideInfo();
        }

        private void VirtualManager_MasterIntervalOverrideChanged(int? overrideHz)
        {
            UpdateMasterIntervalOverrideInfo();
        }

        private void VirtualManager_StatusChanged(VirtualManagerStatus status, int attempt, int maxAttempts)
        {
            switch (status)
            {
                case VirtualManagerStatus.Processing:
                    VirtualControllerSettingsEnabled = false;
                    UpdateHidModeEnabled();
                    break;
                case VirtualManagerStatus.Ready:
                    VirtualControllerSettingsEnabled = true;
                    UpdateHidModeEnabled();
                    break;
                case VirtualManagerStatus.Retrying:
                    ConnectRetryMessage = string.Format(Properties.Resources.ControllerPage_VirtualConnectRetryDesc, attempt, maxAttempts);
                    WarningConnectRetryingVisibility = Visibility.Visible;
                    break;
                case VirtualManagerStatus.Connected:
                case VirtualManagerStatus.Failed:
                    WarningConnectRetryingVisibility = Visibility.Collapsed;
                    break;
            }
        }

        private void QueryLayouts()
        {
            OnPropertyChanged(nameof(LayoutManagerReady));
        }

        private void QueryProfile()
        {
            // manage events
            ManagerFactory.profileManager.Applied += ProfileManager_Applied;

            // raise events
            ProfileManager_Applied(ManagerFactory.profileManager.GetCurrent(), UpdateSource.Background);
        }

        private void ProfileManager_Initialized()
        {
            QueryProfile();
        }

        private void QuerySettings()
        {
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

            // raise events
            SettingsManager_SettingValueChanged("HIDstatus", ManagerFactory.settingsManager.GetString("HIDstatus"), false, true);
            SettingsManager_SettingValueChanged("SteamControllerMode", ManagerFactory.settingsManager.GetString("SteamControllerMode"), false, true);
            SettingsManager_SettingValueChanged("ControllerSlotManagementMode", ManagerFactory.settingsManager.GetString("ControllerSlotManagementMode"), false, true);
            UIHelper.TryBeginInvoke(() =>
            {
                OnPropertyChanged(nameof(HidModeValue));
                OnPropertyChanged(nameof(MasterIntervalIndex));
                OnPropertyChanged(nameof(ControllerPlugBehaviorIndex));
            });
            UpdateMasterIntervalOverrideInfo();
        }

        private void LayoutManager_Initialized()
        {
            QueryLayouts();
        }

        private void SettingsManager_Initialized()
        {
            QuerySettings();
        }

        private void ProfileManager_Applied(Profile profile, UpdateSource source)
        {
            bool managedByProfile = profile.HID != HIDmode.NotSelected;
            HIDManagedByProfileVisibility = managedByProfile ? Visibility.Visible : Visibility.Collapsed;

            // Disable combobox if profile manages HIDmode OR if Steam hybrid override is active
            UpdateHidModeEnabled();
        }

        private void ControllerManager_SteamHybridModeOverride(bool isOverridden)
        {
            HIDManagedBySteamHybridVisibility = isOverridden ? Visibility.Visible : Visibility.Collapsed;

            // Disable combobox if profile manages HIDmode OR if Steam hybrid override is active
            bool managedByProfile = !ManagerFactory.profileManager.GetCurrent().Default &&
                                   ManagerFactory.profileManager.GetCurrent().HID != HIDmode.NotSelected;
            UpdateHidModeEnabled();
        }

        private void UpdateHidModeEnabled()
        {
            bool managedByProfile = ManagerFactory.profileManager.GetCurrent().HID != HIDmode.NotSelected;
            HidModeEnabled = VirtualControllerSettingsEnabled && !managedByProfile && HIDManagedBySteamHybridVisibility == Visibility.Collapsed;
        }

        private void ControllerPlugged(IController Controller, bool WasPowerCycling)
        {
            LogManager.LogTrace("ControllerPage plug received: container={0}, instance={1}, type={2}, virtual={3}, network={4}, cycling={5}",
                Controller.GetContainerInstanceId(), Controller.GetInstanceId(), Controller.GetType().Name, Controller.IsVirtual(), Controller.IsNetwork(), WasPowerCycling);

            bool queued = UIHelper.TryBeginInvoke(() =>
            {
                ObservableCollection<ControllerViewModel> controllers;
                object lockObj;
                string collectionName;
                if (Controller.IsVirtual())
                {
                    controllers = VirtualControllers;
                    lockObj = _collectionLock2;
                    collectionName = nameof(VirtualControllers);
                }
                else if (Controller.IsNetwork())
                {
                    controllers = RemoteControllers;
                    lockObj = _collectionLock3;
                    collectionName = nameof(RemoteControllers);
                }
                else
                {
                    controllers = PhysicalControllers;
                    lockObj = _collectionLock;
                    collectionName = nameof(PhysicalControllers);
                }

                string action;
                lock (lockObj)
                {
                    ControllerViewModel? foundController = controllers.FirstOrDefault(controller => controller.Controller?.GetInstanceId() == Controller.GetInstanceId());
                    if (foundController is null)
                    {
                        controllers.Add(new ControllerViewModel(Controller));
                        action = "added";
                    }
                    else
                    {
                        foundController.Controller = Controller;
                        action = "updated";
                    }

                    LogManager.LogTrace("ControllerPage plug applied: collection={0}, action={1}, instance={2}, count={3}",
                        collectionName, action, Controller.GetInstanceId(), controllers.Count);
                }

                Refresh();
            });

            if (!queued)
                LogManager.LogWarning("ControllerPage plug UI dispatch failed: instance={0}", Controller.GetInstanceId());
        }

        private void ControllerUnplugged(IController Controller, bool IsPowerCycling, bool WasTarget)
        {
            LogManager.LogTrace("ControllerPage unplug received: container={0}, instance={1}, type={2}, virtual={3}, network={4}, cycling={5}, target={6}",
                Controller.GetContainerInstanceId(), Controller.GetInstanceId(), Controller.GetType().Name, Controller.IsVirtual(), Controller.IsNetwork(), IsPowerCycling, WasTarget);

            bool queued = UIHelper.TryBeginInvoke(() =>
            {
                ObservableCollection<ControllerViewModel> controllers;
                object lockObj;
                string collectionName;
                if (Controller.IsVirtual())
                {
                    controllers = VirtualControllers;
                    lockObj = _collectionLock2;
                    collectionName = nameof(VirtualControllers);
                }
                else if (Controller.IsNetwork())
                {
                    controllers = RemoteControllers;
                    lockObj = _collectionLock3;
                    collectionName = nameof(RemoteControllers);
                }
                else
                {
                    controllers = PhysicalControllers;
                    lockObj = _collectionLock;
                    collectionName = nameof(PhysicalControllers);
                }

                string action;
                lock (lockObj)
                {
                    ControllerViewModel? foundController = controllers.FirstOrDefault(controller => controller.Controller?.GetInstanceId() == Controller.GetInstanceId());
                    if (foundController is not null && !IsPowerCycling)
                    {
                        controllers.Remove(foundController);
                        foundController.Dispose();
                        action = "removed";
                    }
                    else if (foundController is not null)
                    {
                        foundController.Updated();
                        action = "retained-power-cycling";
                    }
                    else
                    {
                        LogManager.LogError("Couldn't find ControllerViewModel associated with {0}", Controller.ToString());
                        action = "not-found";
                    }

                    LogManager.LogTrace("ControllerPage unplug applied: collection={0}, action={1}, instance={2}, count={3}",
                        collectionName, action, Controller.GetInstanceId(), controllers.Count);
                }

                // do something
                Refresh();
            });

            if (!queued)
                LogManager.LogWarning("ControllerPage unplug UI dispatch failed: instance={0}", Controller.GetInstanceId());
        }

        private void ControllerManager_ControllerSelected(IController? Controller)
        {
            if (Controller is null)
                return;

            if (!Monitor.TryEnter(_collectionLock, TimeSpan.FromSeconds(2)))
                return;

            try
            {
                foreach (ControllerViewModel controller in PhysicalControllers)
                    controller.Updated();
            }
            finally
            {
                Monitor.Exit(_collectionLock);
            }

            if (!Monitor.TryEnter(_collectionLock3, TimeSpan.FromSeconds(2)))
                return;

            try
            {
                foreach (ControllerViewModel controller in RemoteControllers)
                    controller.Updated();
            }
            finally
            {
                Monitor.Exit(_collectionLock3);
            }

            // check rumble
            CanRumble = Controller.Capabilities.HasFlag(ControllerCapabilities.Rumble);

            // do something
            Refresh();
        }

        public void Refresh()
        {
            IController? targetController = ControllerManager.GetTarget();

            bool hasPhysical, hasRemote, hasVirtual, hasTarget;
            if (!Monitor.TryEnter(_collectionLock, TimeSpan.FromSeconds(2)))
                return;

            try
            {
                hasPhysical = PhysicalControllers.Any();
                hasTarget = targetController != null && PhysicalControllers.Any(c => c.Controller?.GetInstanceId() == targetController.GetInstanceId());
            }
            finally
            {
                Monitor.Exit(_collectionLock);
            }

            if (!Monitor.TryEnter(_collectionLock3, TimeSpan.FromSeconds(2)))
                return;

            try
            {
                hasRemote = RemoteControllers.Any();
                hasTarget |= targetController != null && RemoteControllers.Any(c => c.Controller?.GetInstanceId() == targetController.GetInstanceId());
            }
            finally
            {
                Monitor.Exit(_collectionLock3);
            }

            if (!Monitor.TryEnter(_collectionLock2, TimeSpan.FromSeconds(2)))
                return;

            try
            {
                hasVirtual = VirtualControllers.Any();
            }
            finally
            {
                Monitor.Exit(_collectionLock2);
            }

            bool isNetwork = hasTarget && targetController!.IsNetwork();
            string? broadcastingPeer = hasTarget && !isNetwork
                ? NetworkControllerHelper.GetBroadcastingPeer(targetController!)
                : null;
            bool isHidden = hasTarget && targetController!.IsHidden();
            bool isPlugged = hasPhysical && hasTarget;
            bool hasDualInput = isPlugged && !isHidden && hasVirtual;

            PhysicalDevicesVisibility = hasPhysical ? Visibility.Visible : Visibility.Collapsed;
            WarningNoPhysicalVisibility = !hasPhysical ? Visibility.Visible : Visibility.Collapsed;
            RemoteDevicesVisibility = hasRemote ? Visibility.Visible : Visibility.Collapsed;
            VirtualDevicesVisibility = hasVirtual ? Visibility.Visible : Visibility.Collapsed;
            WarningNoVirtualVisibility = hasTarget && !hasVirtual && (_hidStatus != 0 || isHidden) ? Visibility.Visible : Visibility.Collapsed;
            WarningVirtualNotSlot1Visibility = isHidden && hasVirtual && _virtualNotInSlot1 ? Visibility.Visible : Visibility.Collapsed;
            HintsNotMutedVisibility = hasDualInput && !isNetwork ? Visibility.Visible : Visibility.Collapsed;
            RemoteBroadcastingVisibility = broadcastingPeer is not null ? Visibility.Visible : Visibility.Collapsed;
            RemoteBroadcastingMessage = broadcastingPeer is not null
                ? $"This controller is currently being used remotely by {broadcastingPeer}. Local controller input is disabled."
                : string.Empty;
        }

        private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            UIHelper.TryBeginInvoke(() =>
            {
                switch (name)
                {
                    case "HIDmode": OnPropertyChanged(nameof(HidModeValue)); break;
                    case "HIDstatus": OnPropertyChanged(nameof(HidStatusIndex)); break;
                    case "MasterInterval": OnPropertyChanged(nameof(MasterIntervalIndex)); break;
                    case "ControllerPlugBehavior": OnPropertyChanged(nameof(ControllerPlugBehaviorIndex)); break;
                    case "SteamControllerMode": OnPropertyChanged(nameof(SteamControllerModeIndex)); break;
                    case "ConnectOnPlug":
                        ManagerFactory.settingsManager.SetProperty("ControllerPlugBehavior", Convert.ToBoolean(value) ? 0 : 2);
                        break;
                }
            });
            switch (name)
            {
                case "HIDstatus":
                    if (!int.TryParse(value?.ToString(), out int hidStatus))
                        hidStatus = 1;
                    _hidStatus = hidStatus;
                    Refresh();
                    break;
                case "SteamControllerMode":
                    Refresh();
                    break;
                case "ControllerSlotManagementMode":
                    if (!int.TryParse(value?.ToString(), out int mode))
                        mode = 0;
                    ControllerSlotManagementModeIndex = Math.Max(0, Math.Min(1, mode));
                    break;
            }
        }

        private void ControllerManager_StatusChanged(ControllerManagerStatus status, int attempts)
        {
            UIHelper.TryBeginInvoke(() =>
            {
                bool enabled = status != ControllerManagerStatus.Busy;
                ControllerSettingsEnabled = enabled;
                Refresh();
            });
        }

        private void ControllerManager_SlotIssueChanged(bool hasIssue, string reason)
        {
            UIHelper.TryBeginInvoke(() =>
            {
                _hasSlotIssue = hasIssue;
                _virtualNotInSlot1 = ControllerManager.HasVirtualSlot1Issue;
                UpdateSlotFixVisibility();
                Refresh();
            });
        }

        private void UpdateSlotFixVisibility()
        {
            SlotFixNowVisibility = _slotManagementModeIndex == 0 && _hasSlotIssue
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        public void UpdateMasterIntervalOverrideInfo()
        {
            int? overrideHz = VirtualManager.GetMasterIntervalOverrideHz();
            if (!overrideHz.HasValue)
            {
                IsMasterIntervalInfoBarOpen = false;
                IsMasterIntervalSettingEnabled = true;
                MasterIntervalInfoBarMessage = string.Empty;
                return;
            }

            string controllerName = VirtualManager.vTarget?.ToString();
            if (string.IsNullOrWhiteSpace(controllerName))
                controllerName = "selected";

            MasterIntervalInfoBarMessage = $"The update rate setting is currently bypassed by the {controllerName} virtual controller and forced to {overrideHz.Value} Hz.";
            IsMasterIntervalInfoBarOpen = true;
            IsMasterIntervalSettingEnabled = false;
        }

        public override void Dispose()
        {
            base.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // manage events
                ControllerManager.ControllerPlugged -= ControllerPlugged;
                ControllerManager.ControllerUnplugged -= ControllerUnplugged;
                ControllerManager.ControllerSelected -= ControllerManager_ControllerSelected;
                ControllerManager.StatusChanged -= ControllerManager_StatusChanged;
                ControllerManager.SlotIssueChanged -= ControllerManager_SlotIssueChanged;
                NetworkControllerHelper.AuthorizationChanged -= NetworkControllerHelper_AuthorizationChanged;
                ControllerManager.SteamHybridModeOverride -= ControllerManager_SteamHybridModeOverride;
                ControllerManager.Initialized -= ControllerManager_Initialized;
                ManagerFactory.layoutManager.Initialized -= LayoutManager_Initialized;
                ManagerFactory.profileManager.Initialized -= ProfileManager_Initialized;
                ManagerFactory.profileManager.Applied -= ProfileManager_Applied;
                VirtualManager.Initialized -= VirtualManager_Initialized;
                VirtualManager.ControllerSelected -= VirtualManager_ControllerSelected;
                VirtualManager.MasterIntervalOverrideChanged -= VirtualManager_MasterIntervalOverrideChanged;
                VirtualManager.StatusChanged -= VirtualManager_StatusChanged;
                ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
                ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
            }

            base.Dispose(disposing);
        }
    }
}
