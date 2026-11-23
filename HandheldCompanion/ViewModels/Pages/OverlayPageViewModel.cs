using HandheldCompanion.Devices;
using HandheldCompanion.Helpers;
using HandheldCompanion.GraphicsProcessingUnit;
using HandheldCompanion.Managers;
using HandheldCompanion.Managers.Overlay;
using HandheldCompanion.Misc;
using HandheldCompanion.Platforms;
using LiveCharts;
using System;
using System.Threading.Tasks;
using System.Timers;
using System.Windows.Media;
using static HandheldCompanion.Misc.ProcessEx;

namespace HandheldCompanion.ViewModels
{
    public class OverlayPageViewModel : BaseViewModel
    {
        public readonly bool IsQuickTools;
        public bool IsMainPage => !IsQuickTools;
        public int OverlayModelIndex
        {
            get => ManagerFactory.settingsManager.GetInt("OverlayModel");
            set
            {
                if (value >= 0 && value != OverlayModelIndex)
                    ManagerFactory.settingsManager.SetProperty("OverlayModel", value);
            }
        }

        // Platform Manager
        public bool IsRunningRTSS => ManagerFactory.platformManager.IsReady && PlatformManager.RTSS.IsInstalled;
        public bool IsRunningLHM => ManagerFactory.platformManager.IsReady && PlatformManager.LibreHardware.IsInstalled;

        private bool _isPageLoaded;

        private int _onScreenDisplayLevel;
        public int OnScreenDisplayLevel
        {
            get => _onScreenDisplayLevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayLevel)
                {
                    _onScreenDisplayLevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayLevel));
                    OnPropertyChanged(nameof(IsCustomOnScreenDisplayLevelEnabled));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayLevel, value);
                }
            }
        }

        private double _OverlayRenderInterval;
        public double OverlayRenderInterval
        {
            get => _OverlayRenderInterval;
            set
            {
                if (value != OverlayRenderInterval)
                {
                    _OverlayRenderInterval = value;
                    OnPropertyChanged(nameof(OverlayRenderInterval));

                    ManagerFactory.settingsManager.SetProperty("OverlayRenderInterval", value);
                }
            }
        }

        private double _onScreenDisplayBrightness;
        public double OnScreenDisplayBrightness
        {
            get => _onScreenDisplayBrightness;
            set
            {
                value = Math.Clamp(value, 0, 100);
                if (value != OnScreenDisplayBrightness)
                {
                    _onScreenDisplayBrightness = value;
                    OnPropertyChanged(nameof(OnScreenDisplayBrightness));
                    OverlayColors.Brightness = value / 100;
                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayBrightness, value);
                }
            }
        }

        public void OnPageLoaded()
        {
            _isPageLoaded = true;
            if (IsQuickTools)
            {
                SubscribeHardwareEvents();
                updateTimer.Start();
                framerateTimer.Start();
            }
        }

        public void OnPageUnloaded()
        {
            _isPageLoaded = false;
            if (IsQuickTools)
            {
                UnsubscribeHardwareEvents();
                updateTimer.Stop();
                framerateTimer.Stop();
            }
        }

        public bool IsCustomOnScreenDisplayLevelEnabled => OnScreenDisplayLevel == 4;

        private int _onScreenDisplayCustomOrientation;
        public int OnScreenDisplayCustomOrientation
        {
            get => _onScreenDisplayCustomOrientation;
            set
            {
                if (value >= 0 && value != OnScreenDisplayCustomOrientation)
                {
                    _onScreenDisplayCustomOrientation = value;
                    OnPropertyChanged(nameof(OnScreenDisplayCustomOrientation));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayCustomOrientation, value);
                }
            }
        }

        private int _onScreenDisplayTimeLevel;
        public int OnScreenDisplayTimeLevel
        {
            get => _onScreenDisplayTimeLevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayTimeLevel)
                {
                    _onScreenDisplayTimeLevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayTimeLevel));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayTimeLevel, value);
                }
            }
        }

        private int _onScreenDisplayFPSLevel;
        public int OnScreenDisplayFPSLevel
        {
            get => _onScreenDisplayFPSLevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayFPSLevel)
                {
                    _onScreenDisplayFPSLevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayFPSLevel));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayFPSLevel, value);
                }
            }
        }

        private int _onScreenDisplayCPULevel;
        public int OnScreenDisplayCPULevel
        {
            get => _onScreenDisplayCPULevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayCPULevel)
                {
                    _onScreenDisplayCPULevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayCPULevel));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayCPULevel, value);
                }
            }
        }

        private int _onScreenDisplayGPULevel;
        public int OnScreenDisplayGPULevel
        {
            get => _onScreenDisplayGPULevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayGPULevel)
                {
                    _onScreenDisplayGPULevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayGPULevel));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayGPULevel, value);
                }
            }
        }

        private int _onScreenDisplayRAMLevel;
        public int OnScreenDisplayRAMLevel
        {
            get => _onScreenDisplayRAMLevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayRAMLevel)
                {
                    _onScreenDisplayRAMLevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayRAMLevel));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayRAMLevel, value);
                }
            }
        }

        private int _onScreenDisplayVRAMLevel;
        public int OnScreenDisplayVRAMLevel
        {
            get => _onScreenDisplayVRAMLevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayVRAMLevel)
                {
                    _onScreenDisplayVRAMLevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayVRAMLevel));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayVRAMLevel, value);
                }
            }
        }

        private int _onScreenDisplayBATTLevel;
        public int OnScreenDisplayBATTLevel
        {
            get => _onScreenDisplayBATTLevel;
            set
            {
                if (value >= 0 && value != OnScreenDisplayBATTLevel)
                {
                    _onScreenDisplayBATTLevel = value;
                    OnPropertyChanged(nameof(OnScreenDisplayBATTLevel));

                    ManagerFactory.settingsManager.SetProperty(Settings.OnScreenDisplayBATTLevel, value);
                }
            }
        }

        private float _CPUPower;
        public float CPUPower
        {
            get => _CPUPower;
            set
            {
                if (value != CPUPower)
                {
                    _CPUPower = value;
                    OnPropertyChanged(nameof(CPUPower));
                }
            }
        }

        private float _CPUTemperature;
        public float CPUTemperature
        {
            get => _CPUTemperature;
            set
            {
                if (value != CPUTemperature)
                {
                    _CPUTemperature = value;
                    OnPropertyChanged(nameof(CPUTemperature));
                }
            }
        }

        private float _CPULoad;
        public float CPULoad
        {
            get => _CPULoad;
            set
            {
                if (value != CPULoad)
                {
                    _CPULoad = value;
                    OnPropertyChanged(nameof(CPULoad));
                }
            }
        }

        // localize me
        private string _CPUName = "No CPU detected";
        public string CPUName
        {
            get => _CPUName;
            set
            {
                if (value != CPUName)
                {
                    _CPUName = value;
                    OnPropertyChanged(nameof(CPUName));
                }
            }
        }

        // localize me
        private string _GPUName = "No GPU detected";
        public string GPUName
        {
            get => _GPUName;
            set
            {
                if (value != GPUName)
                {
                    _GPUName = value;
                    OnPropertyChanged(nameof(GPUName));
                }
            }
        }

        private bool _HasGPUPower;
        public bool HasGPUPower
        {
            get => _HasGPUPower;
            set
            {
                if (value != HasGPUPower)
                {
                    _HasGPUPower = value;
                    OnPropertyChanged(nameof(HasGPUPower));
                }
            }
        }

        private float _GPUPower;
        public float GPUPower
        {
            get => _GPUPower;
            set
            {
                if (value != GPUPower)
                {
                    _GPUPower = value;
                    OnPropertyChanged(nameof(GPUPower));
                }
            }
        }

        private bool _HasGPUTemperature;
        public bool HasGPUTemperature
        {
            get => _HasGPUTemperature;
            set
            {
                if (value != HasGPUTemperature)
                {
                    _HasGPUTemperature = value;
                    OnPropertyChanged(nameof(HasGPUTemperature));
                }
            }
        }

        private float _GPUTemperature;
        public float GPUTemperature
        {
            get => _GPUTemperature;
            set
            {
                if (value != GPUTemperature)
                {
                    _GPUTemperature = value;
                    OnPropertyChanged(nameof(GPUTemperature));
                }
            }
        }

        private bool _HasGPULoad;
        public bool HasGPULoad
        {
            get => _HasGPULoad;
            set
            {
                if (value != HasGPULoad)
                {
                    _HasGPULoad = value;
                    OnPropertyChanged(nameof(HasGPULoad));
                }
            }
        }

        private float _GPULoad;
        public float GPULoad
        {
            get => _GPULoad;
            set
            {
                if (value != GPULoad)
                {
                    _GPULoad = value;
                    OnPropertyChanged(nameof(GPULoad));
                }
            }
        }

        private double _Framerate;
        public double Framerate
        {
            get => _Framerate;
            set
            {
                if (value != Framerate)
                {
                    _Framerate = value;
                    OnPropertyChanged(nameof(Framerate));
                }
            }
        }

        private double _Frametime;
        public double Frametime
        {
            get => _Frametime;
            set
            {
                if (value != Frametime)
                {
                    _Frametime = value;
                    OnPropertyChanged(nameof(Frametime));
                }
            }
        }

        private ChartValues<double> _framerateValues = [];
        public ChartValues<double> FramerateValues
        {
            get { return _framerateValues; }
            set
            {
                if (value != _framerateValues)
                {
                    _framerateValues = value;
                    OnPropertyChanged(nameof(FramerateValues));
                }
            }
        }

        private ImageSource? _ProcessIcon;
        public ImageSource? ProcessIcon
        {
            get => _ProcessIcon;
            set
            {
                if (value != ProcessIcon)
                {
                    _ProcessIcon = value;
                    OnPropertyChanged(nameof(ProcessIcon));
                }
            }
        }

        private string _ProcessName = Properties.Resources.QuickProfilesPage_Waiting;
        public string ProcessName
        {
            get => _ProcessName;
            set
            {
                if (value != ProcessName)
                {
                    _ProcessName = value;
                    OnPropertyChanged(nameof(ProcessName));
                }
            }
        }

        private string _ProcessPath = string.Empty;
        public string ProcessPath
        {
            get => _ProcessPath;
            set
            {
                if (value != ProcessPath)
                {
                    _ProcessPath = value;
                    OnPropertyChanged(nameof(ProcessPath));
                }
            }
        }

        private Timer updateTimer;
        private int updateInterval = 1000;

        private Timer framerateTimer;
        private int framerateInterval = 1000;
        private bool hardwareEventsSubscribed;

        public OverlayPageViewModel(bool isQuickTools)
        {
            IsQuickTools = isQuickTools;

            updateTimer = new Timer(updateInterval) { Enabled = false };
            updateTimer.Elapsed += UpdateTimer_Elapsed;

            framerateTimer = new Timer(framerateInterval) { Enabled = false };
            framerateTimer.Elapsed += FramerateTimer_Elapsed;

            CPUName = IDevice.GetCurrent().Processor;

            // raise events
            if (IsQuickTools)
            {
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

                switch (ManagerFactory.gpuManager.Status)
                {
                    default:
                    case ManagerStatus.Initializing:
                        ManagerFactory.gpuManager.Initialized += GpuManager_Initialized;
                        break;
                    case ManagerStatus.Initialized:
                        QueryGPU();
                        break;
                }
            }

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

            switch (ManagerFactory.platformManager.Status)
            {
                default:
                case ManagerStatus.Initializing:
                    ManagerFactory.platformManager.Initialized += PlatformManager_Initialized;
                    break;
                case ManagerStatus.Initialized:
                    QueryPlatforms();
                    break;
            }
        }

        private void QueryPlatforms()
        {
            // manage events
            PlatformManager.RTSS.Updated += RTSS_Updated;

            if (_isPageLoaded)
                SubscribeHardwareEvents();

            RTSS_Updated(PlatformManager.RTSS.Status);

            OnPropertyChanged(nameof(IsRunningLHM));
        }

        private void SubscribeHardwareEvents()
        {
            if (!IsQuickTools || hardwareEventsSubscribed || !ManagerFactory.platformManager.IsReady)
                return;

            if (IDevice.GetCurrent().CpuMonitor)
            {
                PlatformManager.LibreHardware.CPUPowerChanged += LibreHardwareMonitor_CPUPowerChanged;
                PlatformManager.LibreHardware.CPUTemperatureChanged += LibreHardwareMonitor_CPUTemperatureChanged;
                PlatformManager.LibreHardware.CPULoadChanged += LibreHardwareMonitor_CPULoadChanged;
            }

            if (IDevice.GetCurrent().GpuMonitor)
            {
                PlatformManager.LibreHardware.GPUPowerChanged += LibreHardwareMonitor_GPUPowerChanged;
                PlatformManager.LibreHardware.GPUTemperatureChanged += LibreHardwareMonitor_GPUTemperatureChanged;
                PlatformManager.LibreHardware.GPULoadChanged += LibreHardwareMonitor_GPULoadChanged;
            }

            hardwareEventsSubscribed = true;
        }

        private void UnsubscribeHardwareEvents()
        {
            if (!hardwareEventsSubscribed)
                return;

            PlatformManager.LibreHardware.CPUPowerChanged -= LibreHardwareMonitor_CPUPowerChanged;
            PlatformManager.LibreHardware.CPUTemperatureChanged -= LibreHardwareMonitor_CPUTemperatureChanged;
            PlatformManager.LibreHardware.CPULoadChanged -= LibreHardwareMonitor_CPULoadChanged;
            PlatformManager.LibreHardware.GPUPowerChanged -= LibreHardwareMonitor_GPUPowerChanged;
            PlatformManager.LibreHardware.GPUTemperatureChanged -= LibreHardwareMonitor_GPUTemperatureChanged;
            PlatformManager.LibreHardware.GPULoadChanged -= LibreHardwareMonitor_GPULoadChanged;
            hardwareEventsSubscribed = false;
        }

        private void PlatformManager_Initialized()
        {
            QueryPlatforms();
        }

        private void SettingsManager_Initialized()
        {
            QuerySettings();
        }

        private void QuerySettings()
        {
            UIHelper.TryBeginInvoke(() => OnPropertyChanged(nameof(OverlayModelIndex)));
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

            // raise events
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayRefreshRate, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayRefreshRate), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayBrightness, ManagerFactory.settingsManager.GetDouble(Settings.OnScreenDisplayBrightness), false, true);
            SettingsManager_SettingValueChanged("OverlayRenderInterval", ManagerFactory.settingsManager.GetDouble("OverlayRenderInterval"), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayLevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayLevel), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayCustomOrientation, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayCustomOrientation), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayTimeLevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayTimeLevel), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayFPSLevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayFPSLevel), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayCPULevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayCPULevel), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayGPULevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayGPULevel), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayRAMLevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayRAMLevel), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayVRAMLevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayVRAMLevel), false, true);
            SettingsManager_SettingValueChanged(Settings.OnScreenDisplayBATTLevel, ManagerFactory.settingsManager.GetInt(Settings.OnScreenDisplayBATTLevel), false, true);
        }

        private void QueryGPU()
        {
            // manage events
            if (!IsQuickTools)
                return;

            ManagerFactory.gpuManager.Hooked += GPUManager_Hooked;

            GPU? gpu = GPUManager.GetCurrent();
            if (gpu is not null)
                GPUManager_Hooked(gpu);
        }

        private void GpuManager_Initialized()
        {
            QueryGPU();
        }

        private void QueryForeground()
        {
            // manage events
            ManagerFactory.processManager.ForegroundChanged += ProcessManager_ForegroundChanged;

            ProcessEx? processEx = ProcessManager.GetCurrent();
            if (processEx is null)
                return;

            ProcessFilter filter = ProcessManager.GetFilter(processEx.Executable, processEx.Path);
            ProcessManager_ForegroundChanged(processEx, null, filter);
        }

        private void ProcessManager_Initialized()
        {
            QueryForeground();
        }

        private void ProcessManager_ForegroundChanged(ProcessEx? processEx, ProcessEx? backgroundEx, ProcessFilter filter)
        {
            switch (filter)
            {
                case ProcessFilter.HandheldCompanion:
                    return;
            }

            // get path
            string path = processEx != null ? processEx.Path : string.Empty;

            ProcessIcon = processEx?.ProcessIcon;

            if (processEx is null)
            {
                ProcessName = Properties.Resources.QuickProfilesPage_Waiting;
                ProcessPath = string.Empty;
            }
            else
            {
                ProcessName = processEx.Executable;
                ProcessPath = processEx.Path;
            }
        }

        private void UpdateTimer_Elapsed(object? sender, ElapsedEventArgs e)
        {
            if (!_isPageLoaded)
                return;

            if (PlatformManager.LibreHardware.GetGPUPower() is float gpuPower)
                GPUPower = (float)Math.Round(gpuPower);

            if (PlatformManager.LibreHardware.GetGPULoad() is float gpuLoad)
                GPULoad = (float)Math.Round(gpuLoad);

            if (PlatformManager.LibreHardware.GetGPUTemperature() is float gpuTemperature)
                GPUTemperature = (float)Math.Round(gpuTemperature);
        }

        private void FramerateTimer_Elapsed(object? sender, ElapsedEventArgs e)
        {
            if (!_isPageLoaded)
                return;

            if (!ManagerFactory.platformManager.IsReady)
                return;

            if (PlatformManager.RTSS.HasHook())
            {
                PlatformManager.RTSS.RefreshAppEntry();

                // refresh values
                Framerate = Math.Round(PlatformManager.RTSS.GetFramerate());
                Frametime = Math.Round(PlatformManager.RTSS.GetFrametime(), 1);

                /*
                if (FramerateValues.Count == 100)
                    FramerateValues.RemoveAt(0);

                FramerateValues.Add(framerate);
                */
            }
            else
            {
                Framerate = 0;
                Frametime = 0;

                /*
                if (FramerateValues.Count != 0)
                    FramerateValues = new();
                */
            }
        }

        private async void GPUManager_Hooked(GPU GPU)
        {
            // localize me
            GPUName = GPU is not null ? GPU.adapterInformation.Details.Description : "No GPU detected";

            if (IDevice.GetCurrent().GpuMonitor)
            {
                // wait until Platform Manager (LibreHardware) is ready, not ideal ?
                while (!ManagerFactory.platformManager.IsReady)
                    await Task.Delay(250).ConfigureAwait(false);

            }
        }

        private void LibreHardwareMonitor_CPULoadChanged(float? value)
        {
            if (!_isPageLoaded) return;
            if (!value.HasValue) return;

            CPULoad = (float)Math.Round((float)value);
        }

        private void LibreHardwareMonitor_CPUTemperatureChanged(float? value)
        {
            if (!_isPageLoaded) return;
            if (!value.HasValue) return;

            CPUTemperature = (float)Math.Round((float)value);
        }

        private void LibreHardwareMonitor_CPUPowerChanged(float? value)
        {
            if (!_isPageLoaded) return;
            if (!value.HasValue) return;

            CPUPower = (float)Math.Round((float)value);
        }

        private void LibreHardwareMonitor_GPULoadChanged(float? value)
        {
            if (!_isPageLoaded) return;
            if (!value.HasValue) return;

            if (!HasGPULoad)
                HasGPULoad = true;

            GPULoad = (float)Math.Round((float)value);
        }

        private void LibreHardwareMonitor_GPUTemperatureChanged(float? value)
        {
            if (!_isPageLoaded) return;
            if (!value.HasValue) return;

            if (!HasGPUTemperature)
                HasGPUTemperature = true;

            GPUTemperature = (float)Math.Round((float)value);
        }

        private void LibreHardwareMonitor_GPUPowerChanged(float? value)
        {
            if (!_isPageLoaded) return;
            if (!value.HasValue) return;

            if (!HasGPUPower)
                HasGPUPower = true;

            GPUPower = (float)Math.Round((float)value);
        }

        public override void Dispose()
        {
            base.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                updateTimer.Stop();
                updateTimer.Dispose();
                framerateTimer.Stop();
                framerateTimer.Dispose();
                if (IsQuickTools)
                {
                    ManagerFactory.gpuManager.Hooked -= GPUManager_Hooked;
                    ManagerFactory.gpuManager.Initialized -= GpuManager_Initialized;
                    ManagerFactory.processManager.ForegroundChanged -= ProcessManager_ForegroundChanged;
                    ManagerFactory.processManager.Initialized -= ProcessManager_Initialized;
                    UnsubscribeHardwareEvents();
                }
                ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
                ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
                PlatformManager.RTSS.Updated -= RTSS_Updated;
            }

            base.Dispose(disposing);
        }

        private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            if (name == "OverlayModel")
                UIHelper.TryBeginInvoke(() => OnPropertyChanged(nameof(OverlayModelIndex)));
            if (name == Settings.OnScreenDisplayRefreshRate)
            {
                updateInterval = Convert.ToInt32(value);
                updateTimer.Interval = updateInterval;

                framerateInterval = Convert.ToInt32(value);
                framerateTimer.Interval = framerateInterval;
            }
            else if (name == Settings.OnScreenDisplayBrightness)
            {
                _onScreenDisplayBrightness = Math.Clamp(Convert.ToDouble(value), 0, 100);
                OverlayColors.Brightness = _onScreenDisplayBrightness / 100;
            }
            else if (name == "OverlayRenderInterval")
                _OverlayRenderInterval = Convert.ToDouble(value);
            else if (name == Settings.OnScreenDisplayLevel)
            {
                _onScreenDisplayLevel = Convert.ToInt32(value);
                OnPropertyChanged(nameof(IsCustomOnScreenDisplayLevelEnabled));
            }
            else if (name == Settings.OnScreenDisplayCustomOrientation)
                _onScreenDisplayCustomOrientation = Convert.ToInt32(value);
            else if (name == Settings.OnScreenDisplayTimeLevel)
                _onScreenDisplayTimeLevel = Convert.ToInt32(value);
            else if (name == Settings.OnScreenDisplayFPSLevel)
                _onScreenDisplayFPSLevel = Convert.ToInt32(value);
            else if (name == Settings.OnScreenDisplayCPULevel)
                _onScreenDisplayCPULevel = Convert.ToInt32(value);
            else if (name == Settings.OnScreenDisplayGPULevel)
                _onScreenDisplayGPULevel = Convert.ToInt32(value);
            else if (name == Settings.OnScreenDisplayRAMLevel)
                _onScreenDisplayRAMLevel = Convert.ToInt32(value);
            else if (name == Settings.OnScreenDisplayVRAMLevel)
                _onScreenDisplayVRAMLevel = Convert.ToInt32(value);
            else if (name == Settings.OnScreenDisplayBATTLevel)
                _onScreenDisplayBATTLevel = Convert.ToInt32(value);

            UIHelper.TryBeginInvoke(() => OnPropertyChanged(name)); // setting names matches property name
        }

        private void RTSS_Updated(PlatformStatus status)
        {
            UIHelper.TryBeginInvoke(() =>
            {
                if (status == PlatformStatus.Stalled)
                    OnScreenDisplayLevel = 0;
                OnPropertyChanged(nameof(IsRunningRTSS));
            });
        }
    }
}
