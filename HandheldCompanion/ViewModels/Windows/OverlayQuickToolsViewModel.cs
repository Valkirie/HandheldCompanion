using HandheldCompanion.Helpers;
using HandheldCompanion.Controllers;
using HandheldCompanion.Managers;
using HandheldCompanion.Views;
using HandheldCompanion.Views.Windows;
using System.Windows;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace HandheldCompanion.ViewModels
{
    public class OverlayQuickToolsViewModel : BaseViewModel
    {
        public sealed record ControllerBatteryEntry(string Text, string Glyph, string Description);
        public IReadOnlyList<ControllerBatteryEntry> ControllerBatteries { get; private set; } = [];
        public Visibility ControllerBatteryVisibility => ControllerBatteries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        public void RefreshControllerBatteries() => UIHelper.TryBeginInvoke(() =>
        {
            IController? controller = ControllerManager.GetTarget();
            var batteries = controller?.GetBatteries() ?? Array.Empty<ControllerBattery>();
            ControllerBatteries = batteries.Select(battery => CreateBatteryEntry(battery, controller?.ToString() ?? string.Empty)).ToArray();
            OnPropertyChanged(nameof(ControllerBatteries));
            OnPropertyChanged(nameof(ControllerBatteryVisibility));
        });

        internal static ControllerBatteryEntry CreateBatteryEntry(ControllerBattery battery, string controller)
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
                string? iconLevel = null;
                if (battery.Percent is >= 0 and <= 100)
                {
                    levelText = $"{battery.Percent}%";
                    iconLevel = $"{battery.Percent / 10}";
                }
                else if (battery.Level.HasValue)
                {
                    levelText = battery.Level.Value.ToString();
                    iconLevel = battery.Level.Value switch
                    {
                        ControllerBatteryLevel.Empty => "0",
                        ControllerBatteryLevel.Low => "2",
                        ControllerBatteryLevel.Medium => "5",
                        ControllerBatteryLevel.Full => "10",
                        _ => "Unknown"
                    };
                }
                if (iconLevel is not null)
                {
                    string key = $"Battery{(battery.IsCharging == true ? "Charging" : string.Empty)}{iconLevel}";
                    if (SystemManager.PowerStatusIcon.TryGetValue(key, out string? icon))
                        glyph = icon;
                }
                else if (battery.IsCharging == true)
                    glyph = "\uE945";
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
            return new(text, glyph, $"{controller} {text}: {status}");
        }

        public LaunchProfileDialogViewModel LaunchProfileDialog { get; } = new();

        public Visibility QuickKeyboardVisibility => ManagerFactory.settingsManager.GetBoolean("QuickKeyboardVisibility") ? Visibility.Visible : Visibility.Collapsed;
        public Visibility QuickTrackpadVisibility => ManagerFactory.settingsManager.GetBoolean("QuickTrackpadVisibility") ? Visibility.Visible : Visibility.Collapsed;
        public Visibility HibernateVisibility => PowerActionsHelper.IsHibernateAvailable() ? Visibility.Visible : Visibility.Collapsed;
        public bool QuickToolsApplyNoise => ManagerFactory.settingsManager.GetBoolean("QuickToolsApplyNoise");

        public ICommand PowerDropCommand { get; private set; }

        private OverlayQuickTools overlayQuickTools;
        public OverlayQuickToolsViewModel(OverlayQuickTools overlayQuickTools)
        {
            this.overlayQuickTools = overlayQuickTools;
            RefreshControllerBatteries();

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

            PowerDropCommand = new DelegateCommand<string>(async (action) =>
            {
                switch (action)
                {
                    case "Sleep":
                        await QuickSleep.Run();
                        break;
                    case "Hibernate":
                        if (PowerActionsHelper.IsHibernateAvailable())
                            PowerActionsHelper.Hibernate(force: false);
                        break;
                    case "Shutdown": PowerActionsHelper.Shutdown(force: false, powerOff: true); break;
                    case "Restart": PowerActionsHelper.Restart(force: false); break;
                    case "Lock": PowerActionsHelper.Lock(); break;
                    case "Exit": MainWindow.GetCurrent().RequestClose(); break;
                }
            });
        }

        private void SettingsManager_Initialized()
        {
            QuerySettings();
        }

        private void QuerySettings()
        {
            // manage events
            ManagerFactory.settingsManager.SettingValueChanged += SettingsManager_SettingValueChanged;

            // raise events
            /*
             * case "QuickKeyboardVisibility":
             * case "QuickTrackpadVisibility":
            */

            OnPropertyChanged("QuickKeyboardVisibility");
            OnPropertyChanged("QuickTrackpadVisibility");
            OnPropertyChanged("QuickToolsApplyNoise");

            // force (re)apply style
            overlayQuickTools?.UpdateStyle();
        }

        private void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            switch (name)
            {
                case "QuickKeyboardVisibility":
                case "QuickTrackpadVisibility":
                case "QuickToolsApplyNoise":
                    OnPropertyChanged(name);
                    break;
            }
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
                ManagerFactory.settingsManager.Initialized -= SettingsManager_Initialized;
                ManagerFactory.settingsManager.SettingValueChanged -= SettingsManager_SettingValueChanged;
            }

            base.Dispose(disposing);
        }
    }
}
