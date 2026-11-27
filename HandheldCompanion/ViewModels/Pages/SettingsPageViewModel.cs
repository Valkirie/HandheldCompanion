using HandheldCompanion.Helpers;
using HandheldCompanion.Localization;
using HandheldCompanion.Managers.Desktop;
using HandheldCompanion.Managers;
using HandheldCompanion.Misc;
using HandheldCompanion.Utils;
using HandheldCompanion.ViewModels.Misc;
using HandheldCompanion.Views;
using iNKORE.UI.WPF.Modern.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using static HandheldCompanion.Managers.UpdateManager;

namespace HandheldCompanion.ViewModels
{
    public class SettingsPageViewModel : BaseViewModel
    {
        public CultureInfo[] Languages { get; } = TranslationSource.ValidCultures;
        public event Action? LanguageChanged;
        private bool refreshingChoices;
        public CultureInfo SelectedLanguage
        {
            get
            {
                string name = ManagerFactory.settingsManager.GetString("CurrentCulture");
                return Languages.FirstOrDefault(culture => culture.Name == name) ?? TranslationSource.Instance.CurrentCulture;
            }
            set
            {
                if (refreshingChoices || value is null || value.Equals(SelectedLanguage))
                    return;
                ManagerFactory.settingsManager.SetProperty("CurrentCulture", value.Name);
                TranslationSource.Instance.CurrentCulture = value;
                OnPropertyChanged(nameof(SelectedLanguage));
                LanguageChanged?.Invoke();
            }
        }

        public ObservableCollection<DesktopScreen> QuickToolsScreens { get; } = [];
        private DesktopScreen? selectedQuickToolsScreen;
        public DesktopScreen? SelectedQuickToolsScreen
        {
            get => selectedQuickToolsScreen;
            set
            {
                if (refreshingChoices || value is null || !SetProperty(ref selectedQuickToolsScreen, value))
                    return;
                ManagerFactory.settingsManager.SetProperty("QuickToolsDeviceName", value.FriendlyName);
                ManagerFactory.settingsManager.SetProperty("QuickToolsDevicePath", value.DevicePath);
            }
        }

        private void ScreenConnected(DesktopScreen screen) => UIHelper.TryBeginInvoke(() =>
        {
            refreshingChoices = true;
            try
            {
                DesktopScreen? previous = QuickToolsScreens.FirstOrDefault(item => item.DevicePath == screen.DevicePath);
                if (previous is null)
                    QuickToolsScreens.Add(screen);
                else
                    QuickToolsScreens[QuickToolsScreens.IndexOf(previous)] = screen;
                SelectQuickToolsScreen();
            }
            finally { refreshingChoices = false; }
        });

        private void ScreenDisconnected(DesktopScreen screen) => UIHelper.TryBeginInvoke(() =>
        {
            refreshingChoices = true;
            try
            {
                DesktopScreen? previous = QuickToolsScreens.FirstOrDefault(item => item.DevicePath == screen.DevicePath);
                if (previous is not null)
                    QuickToolsScreens.Remove(previous);
                SelectQuickToolsScreen();
            }
            finally { refreshingChoices = false; }
        });

        private void SelectQuickToolsScreen()
        {
            string path = ManagerFactory.settingsManager.GetString("QuickToolsDevicePath");
            string name = ManagerFactory.settingsManager.GetString("QuickToolsDeviceName");
            selectedQuickToolsScreen = QuickToolsScreens.FirstOrDefault(screen => screen.DevicePath == path)
                ?? QuickToolsScreens.FirstOrDefault(screen => screen.FriendlyName == name)
                ?? QuickToolsScreens.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedQuickToolsScreen));
        }

        private void RefreshChoices() => UIHelper.TryBeginInvoke(() =>
        {
            refreshingChoices = true;
            try
            {
                SelectQuickToolsScreen();
                OnPropertyChanged(nameof(SelectedLanguage));
            }
            finally { refreshingChoices = false; }
        });

        private void ChoiceSettingChanged(string name, object? value, bool temporary, bool initializing)
        {
            if (name is "CurrentCulture" or "QuickToolsDeviceName" or "QuickToolsDevicePath")
                RefreshChoices();
        }

        #region Update status

        private string _updateStatusText = Properties.Resources.SettingsPage_UpToDate;
        public string UpdateStatusText
        {
            get => _updateStatusText;
            private set { if (_updateStatusText != value) { _updateStatusText = value; OnPropertyChanged(nameof(UpdateStatusText)); } }
        }

        private string _updateDateText = Properties.Resources.SettingsPage_LastChecked;
        public string UpdateDateText
        {
            get => _updateDateText;
            private set { if (_updateDateText != value) { _updateDateText = value; OnPropertyChanged(nameof(UpdateDateText)); } }
        }

        private Visibility _updateDateVisibility = Visibility.Visible;
        public Visibility UpdateDateVisibility
        {
            get => _updateDateVisibility;
            private set { if (_updateDateVisibility != value) { _updateDateVisibility = value; OnPropertyChanged(nameof(UpdateDateVisibility)); } }
        }

        private Visibility _updateSymbolVisibility = Visibility.Collapsed;
        public Visibility UpdateSymbolVisibility
        {
            get => _updateSymbolVisibility;
            private set { if (_updateSymbolVisibility != value) { _updateSymbolVisibility = value; OnPropertyChanged(nameof(UpdateSymbolVisibility)); } }
        }

        private Visibility _progressBarVisibility = Visibility.Collapsed;
        public Visibility ProgressBarVisibility
        {
            get => _progressBarVisibility;
            private set
            {
                if (_progressBarVisibility != value)
                {
                    _progressBarVisibility = value;
                    OnPropertyChanged(nameof(ProgressBarVisibility));
                    OnPropertyChanged(nameof(IsProgressBarActive));
                }
            }
        }

        public bool IsProgressBarActive => _progressBarVisibility == Visibility.Visible;

        private Visibility _changelogVisibility = Visibility.Collapsed;
        public Visibility ChangelogVisibility
        {
            get => _changelogVisibility;
            private set { if (_changelogVisibility != value) { _changelogVisibility = value; OnPropertyChanged(nameof(ChangelogVisibility)); } }
        }

        private string _changelogText = string.Empty;
        public string ChangelogText
        {
            get => _changelogText;
            private set { if (_changelogText != value) { _changelogText = value; OnPropertyChanged(nameof(ChangelogText)); } }
        }

        private bool _checkUpdateEnabled = true;
        public bool CheckUpdateEnabled
        {
            get => _checkUpdateEnabled;
            private set { if (_checkUpdateEnabled != value) { _checkUpdateEnabled = value; OnPropertyChanged(nameof(CheckUpdateEnabled)); } }
        }

        #endregion

        #region Update files

        public ObservableCollection<GithubUpdateViewModel> UpdateFiles { get; } = new();

        #endregion

        #region Commands

        public DelegateCommand CheckUpdateCommand { get; }

        #endregion

        #region DSU status

        private string _dsuStatusText = "Stopped";
        public string DSUStatusText
        {
            get => _dsuStatusText;
            private set { if (_dsuStatusText != value) { _dsuStatusText = value; OnPropertyChanged(nameof(DSUStatusText)); } }
        }

        private string _dsuClientCountText = string.Empty;
        public string DSUClientCountText
        {
            get => _dsuClientCountText;
            private set { if (_dsuClientCountText != value) { _dsuClientCountText = value; OnPropertyChanged(nameof(DSUClientCountText)); } }
        }

        private Visibility _dsuClientCountVisibility = Visibility.Collapsed;
        public Visibility DSUClientCountVisibility
        {
            get => _dsuClientCountVisibility;
            private set { if (_dsuClientCountVisibility != value) { _dsuClientCountVisibility = value; OnPropertyChanged(nameof(DSUClientCountVisibility)); } }
        }

        #endregion

        #region VIIPER status

        private string _viiperStatusText = "Stopped";
        public string VIIPERStatusText
        {
            get => _viiperStatusText;
            private set { if (_viiperStatusText != value) { _viiperStatusText = value; OnPropertyChanged(nameof(VIIPERStatusText)); } }
        }

        #endregion

        #region Constructor

        public SettingsPageViewModel()
        {
            ManagerFactory.multimediaManager.ScreenConnected += ScreenConnected;
            ManagerFactory.multimediaManager.ScreenDisconnected += ScreenDisconnected;
            ManagerFactory.multimediaManager.Initialized += RefreshChoices;
            ManagerFactory.settingsManager.Initialized += RefreshChoices;
            ManagerFactory.settingsManager.SettingValueChanged += ChoiceSettingChanged;
            foreach (DesktopScreen screen in ManagerFactory.multimediaManager.AllScreens.Values)
                ScreenConnected(screen);
            RefreshChoices();
            BindingOperations.EnableCollectionSynchronization(UpdateFiles, _collectionLock);

            CheckUpdateCommand = new DelegateCommand(async () => await UpdateManager.StartProcess(false));

            UpdateManager.Updated += UpdateManager_Updated;

            // replay last known status
            UpdateDateText = Properties.Resources.SettingsPage_LastChecked + CommonUtils.GetTime(UpdateManager.GetTime());

            // DSU server events
            DSUServer.Started += DSUServer_Started;
            DSUServer.Stopped += DSUServer_Stopped;
            DSUServer.Failed += DSUServer_Failed;
            DSUServer.ClientsChanged += DSUServer_ClientsChanged;

            ViiperServerManager.Started += ViiperServerManager_Started;
            ViiperServerManager.Stopped += ViiperServerManager_Stopped;
            ViiperServerManager.Failed += ViiperServerManager_Failed;

            // replay current DSU state
            if (DSUServer.IsInitialized)
                DSUServer_Started();

            if (ViiperServerManager.IsRunning)
                ViiperServerManager_Started();
        }

        #endregion

        #region UpdateManager events

        private void UpdateManager_Updated(UpdateStatus status, UpdateFile? updateFile, object? value)
        {
            UIHelper.TryBeginInvoke(() =>
            {
                GithubUpdateViewModel? vm = null;
                if (updateFile is not null && !TryFindVm(updateFile, out vm))
                    return;

                switch (status)
                {
                    case UpdateStatus.Initialized:
                    case UpdateStatus.Updated:
                        UpdateStatusText = Properties.Resources.SettingsPage_UpToDate;
                        UpdateDateText = Properties.Resources.SettingsPage_LastChecked + CommonUtils.GetTime(UpdateManager.GetTime());
                        UpdateDateVisibility = Visibility.Visible;
                        UpdateSymbolVisibility = Visibility.Visible;
                        ProgressBarVisibility = Visibility.Collapsed;
                        CheckUpdateEnabled = true;
                        vm?.ResetToAvailable();
                        break;

                    case UpdateStatus.Failed:
                        UpdateDateVisibility = Visibility.Visible;
                        UpdateSymbolVisibility = Visibility.Visible;
                        ProgressBarVisibility = Visibility.Collapsed;
                        CheckUpdateEnabled = true;
                        vm?.OnFailed();
                        break;

                    case UpdateStatus.Checking:
                        if (!Monitor.TryEnter(_collectionLock, TimeSpan.FromSeconds(2)))
                            return;

                        try { UpdateFiles.Clear(); }
                        finally { Monitor.Exit(_collectionLock); }

                        if (value is bool background && background)
                            break;

                        UpdateStatusText = Properties.Resources.SettingsPage_UpdateCheck;
                        ChangelogVisibility = Visibility.Collapsed;
                        ChangelogText = string.Empty;
                        UpdateDateVisibility = Visibility.Collapsed;
                        UpdateSymbolVisibility = Visibility.Collapsed;
                        ProgressBarVisibility = Visibility.Visible;
                        CheckUpdateEnabled = false;
                        break;

                    case UpdateStatus.Changelog:
                        ChangelogVisibility = Visibility.Visible;
                        UpdateDateVisibility = Visibility.Visible;
                        ChangelogText = value as string ?? string.Empty;
                        CheckUpdateEnabled = true;
                        break;

                    case UpdateStatus.Ready:
                        ProgressBarVisibility = Visibility.Collapsed;
                        UpdateStatusText = Properties.Resources.SettingsPage_UpdateAvailable;
                        if (value is Dictionary<string, UpdateFile> files)
                        {
                            if (!Monitor.TryEnter(_collectionLock, TimeSpan.FromSeconds(2)))
                                return;

                            try
                            {
                                UpdateFiles.Clear();
                                foreach (var file in files.Values)
                                {
                                    var fileVm = new GithubUpdateViewModel(file);
                                    fileVm.OnInstallFailed += OnInstallFailed;
                                    UpdateFiles.Add(fileVm);
                                }
                            }
                            finally
                            {
                                Monitor.Exit(_collectionLock);
                            }
                        }
                        break;

                    case UpdateStatus.ControllerDbReady:
                        GithubUpdateViewModel? existingVm = null;
                        if (updateFile is not null && !TryFindVm(updateFile, out existingVm))
                            return;

                        if (updateFile is not null && existingVm is null)
                        {
                            UpdateSymbolVisibility = Visibility.Visible;
                            if (!Monitor.TryEnter(_collectionLock, TimeSpan.FromSeconds(2)))
                                return;

                            try
                            {
                                var fileVm = new GithubUpdateViewModel(updateFile);
                                fileVm.OnInstallFailed += OnInstallFailed;
                                fileVm.OnInstalled += OnInstalled;
                                UpdateFiles.Add(fileVm);
                            }
                            finally
                            {
                                Monitor.Exit(_collectionLock);
                            }
                        }
                        break;

                    case UpdateStatus.Download:
                        vm?.OnDownloadStarted();
                        break;

                    case UpdateStatus.Downloading:
                        if (value is int percent)
                            vm?.OnProgressChanged(percent);
                        break;

                    case UpdateStatus.Downloaded:
                        vm?.OnDownloadCompleted();
                        CheckUpdateEnabled = true;
                        break;
                }
            });
        }

        private bool TryFindVm(UpdateFile updateFile, out GithubUpdateViewModel? viewModel)
        {
            viewModel = null;

            if (!Monitor.TryEnter(_collectionLock, TimeSpan.FromSeconds(2)))
                return false;

            try
            {
                foreach (var vm in UpdateFiles)
                    if (vm.UpdateFile == updateFile)
                    {
                        viewModel = vm;
                        break;
                    }
            }
            finally
            {
                Monitor.Exit(_collectionLock);
            }

            return true;
        }

        private async void OnInstallFailed(GithubUpdateViewModel vm)
        {
            await new Dialog(MainWindow.GetCurrent())
            {
                Title = Properties.Resources.SettingsPage_UpdateWarning,
                Content = Properties.Resources.SettingsPage_UpdateFailedInstall,
                PrimaryButtonText = Properties.Resources.ProfilesPage_OK,
                DefaultButton = ContentDialogButton.Primary
            }.ShowAsync();
        }

        private void OnInstalled(GithubUpdateViewModel vm)
        {
            UIHelper.TryBeginInvoke(() =>
            {
                if (!Monitor.TryEnter(_collectionLock, TimeSpan.FromSeconds(2)))
                    return;

                try
                {
                    UpdateFiles.Remove(vm);
                }
                finally
                {
                    Monitor.Exit(_collectionLock);
                }
            });
        }

        #endregion

        #region DSUServer events

        private void DSUServer_Started()
        {
            DSUStatusText = $"Listening on port {DSUServer.serverPort}";
            DSUClientCountVisibility = Visibility.Visible;
            DSUServer_ClientsChanged(DSUServer.ConnectedClientCount);
        }

        private void DSUServer_Stopped()
        {
            DSUStatusText = "Stopped";
            DSUClientCountVisibility = Visibility.Collapsed;
            DSUClientCountText = string.Empty;
        }

        private void DSUServer_Failed(int port)
        {
            DSUStatusText = $"Failed to bind port {port}";
            DSUClientCountVisibility = Visibility.Collapsed;
            DSUClientCountText = string.Empty;
        }

        private void DSUServer_ClientsChanged(int count)
        {
            DSUClientCountText = count == 1 ? "1 connected client" : $"{count} connected clients";
        }

        #endregion

        #region ViiperServerManager events

        private void ViiperServerManager_Started()
        {
            VIIPERStatusText = $"Listening on {ViiperServerManager.Host}:{ViiperServerManager.Port}";
        }

        private void ViiperServerManager_Stopped()
        {
            VIIPERStatusText = "Stopped";
        }

        private void ViiperServerManager_Failed(string reason)
        {
            VIIPERStatusText = reason;
        }

        #endregion

        #region Dispose

        public override void Dispose()
        {
            base.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ManagerFactory.multimediaManager.ScreenConnected -= ScreenConnected;
                ManagerFactory.multimediaManager.ScreenDisconnected -= ScreenDisconnected;
                ManagerFactory.multimediaManager.Initialized -= RefreshChoices;
                ManagerFactory.settingsManager.Initialized -= RefreshChoices;
                ManagerFactory.settingsManager.SettingValueChanged -= ChoiceSettingChanged;
                UpdateManager.Updated -= UpdateManager_Updated;
                DSUServer.Started -= DSUServer_Started;
                DSUServer.Stopped -= DSUServer_Stopped;
                DSUServer.Failed -= DSUServer_Failed;
                DSUServer.ClientsChanged -= DSUServer_ClientsChanged;
                ViiperServerManager.Started -= ViiperServerManager_Started;
                ViiperServerManager.Stopped -= ViiperServerManager_Stopped;
                ViiperServerManager.Failed -= ViiperServerManager_Failed;
            }

            base.Dispose(disposing);
        }

        #endregion
    }
}
