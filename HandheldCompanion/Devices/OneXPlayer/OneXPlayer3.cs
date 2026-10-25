using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using HandheldCompanion.Models;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using static HandheldCompanion.Utils.DeviceUtils;

namespace HandheldCompanion.Devices
{
    /// <summary>
    /// ONEXPLAYER 3.
    ///
    /// The ONEXPLAYER 3 follows the X2/X2 Mini EC architecture:
    /// - Intel platform
    /// - WMI/ACPI EC access
    /// - X2-style fan registers
    /// - CommonHid vendor controller interface
    ///
    /// This class intentionally derives from OneXPlayerX2 so that the
    /// X2 WMI EC implementation and CommonHid/controller handling are
    /// reused, with OXP3-specific lighting, buttons and battery control.
    /// </summary>
    public class OneXPlayer3 : OneXPlayerX2
    {
        public OneXPlayer3()
        {
            ProductIllustration = "device_onexplayer_3";
            ProductModel = "ONEXPLAYER3";

            // OXP3 exposes its lighting through the Gen2 HID interface.
            EnableSerialPort = false;
            // Only the G-Key and logo support pure breathing; effect speed is fixed.
            Capabilities |= DeviceCapabilities.DynamicLightingSecondLEDSet;
            Capabilities |= DeviceCapabilities.DynamicLightingFixedSpeed;

            LEDPresets =
            [
                new ("LEDPreset_OneXPlayerX1_Preset01", "onexplayer/preset01.png", 0x0D),
                new ("LEDPreset_OneXPlayerX1_Preset02", "onexplayer/preset02.png", 0x03),
                new ("LEDPreset_OneXPlayerX1_Preset03", "onexplayer/preset03.png", 0x0B),
                new ("LEDPreset_OneXPlayerX1_Preset04", "onexplayer/preset04.png", 0x05),
                new ("LEDPreset_OneXPlayerX1_Preset05", "onexplayer/preset05.png", 0x07),
                new ("LEDPreset_OneXPlayerX1_Preset06", "onexplayer/preset06.png", 0x09),
                new ("LEDPreset_OneXPlayerX1_Preset07", "onexplayer/preset07.png", 0x0C),
                new ("LEDPreset_OneXPlayerX1_Preset09", "onexplayer/preset09.png", OXPClassicPreset),
                new ("LEDPreset_OneXPlayerX1_Preset10", "onexplayer/preset10.png", 0x02),
                new ("LEDPreset_OneXPlayerX1_Preset11", "onexplayer/preset11.png", 0x08),
            ];

            // The OXP3 uses the X2 CommonHid controller interface:
            // VID 0x1A86, PID 0xFE00, vendor collection FF00:0001.
            // The usage collection identifies the relevant HID interface (MI_02).
            vendorId = 0x1A86;
            productIds = [PID_VENDOR];
            OEMChords.RemoveAll(c => c.state.Buttons.Contains(ButtonFlags.OEM4));
            OEMChords.Add(new KeyboardChord("G-Key", null, null, false, ButtonFlags.OEM4));
        }

        // OXP3 has no connector zone (0x07). Sticks support effects; G-Key/logo support breathing.
        private const byte LeftStickZone = 0x01, RightStickZone = 0x02, GKeyZone = 0x05, LogoZone = 0x06;
        // The MCU drops commands sent too close together; sticks need the longest gap.
        private const int ZoneDelay = 150;
        private const int SafeDelay = ZoneDelay * 2;
        private const int StickDelay = ZoneDelay * 4;
        private const int OXPClassicPreset = 1000;
        private static readonly Color OXPClassicColor = Color.FromRgb(183, 48, 0);

        private readonly object LedLock = new();
        private int CurrentBrightness = 100;
        private bool CurrentIsPreset;
        private bool CurrentBreathing;
        private Color CurrentMainColor = Colors.Black;
        private Color CurrentSecondColor = Colors.Black;
        private int CurrentPreset;

        public override bool SetLedBrightness(int brightness)
        {
            if (brightness < 0 || brightness > 100)
                return false;

            // DynamicLightingManager follows with SetLedColor/SetLEDPreset to apply the state.
            lock (LedLock)
                CurrentBrightness = brightness;
            return true;
        }

        public override bool SetLedColor(Color mainColor, Color secondaryColor, LEDLevel level, int speed = 100)
        {
            if (level is not (LEDLevel.SolidColor or LEDLevel.Breathing))
                return false;

            lock (LedLock)
            {
                CurrentIsPreset = false;
                CurrentBreathing = level == LEDLevel.Breathing || ManagerFactory.settingsManager.GetBoolean("LEDSecondSetBreathing");
                CurrentMainColor = mainColor;
                CurrentSecondColor = secondaryColor;
                return ApplyLeds();
            }
        }

        public override bool SetLEDPreset(LEDPreset? preset)
        {
            if (preset is null)
                return false;

            lock (LedLock)
            {
                CurrentIsPreset = true;
                CurrentBreathing = ManagerFactory.settingsManager.GetBoolean("LEDSecondSetBreathing");
                CurrentPreset = preset.Value;
                CurrentSecondColor = ManagerFactory.settingsManager.GetColor("LEDSecondColor");
                return ApplyLeds();
            }
        }

        private bool ApplyLeds()
        {
            hidDevices.TryGetValue(VendorHidId, out HidLibrary.HidDevice? device);
            if (device is null || !device.IsConnected)
                return false;

            bool on = CurrentBrightness > 0;
            bool result = true;
            Thread.Sleep(SafeDelay);

            // Logo starts breathing on its brightness command; G-Key starts on its color command.
            // Keep those adjacent to synchronize them, and send them before the stick commands.
            if (on)
            {
                result &= SendV1Brightness(device, CurrentBrightness, GKeyZone);
                Thread.Sleep(SafeDelay);
                result &= SendV1SolidColor(device, CurrentSecondColor, LogoZone, CurrentBreathing);
                Thread.Sleep(SafeDelay);
                result &= SendV1Brightness(device, CurrentBrightness, LogoZone);
                Thread.Sleep(ZoneDelay);
                result &= SendV1SolidColor(device, CurrentSecondColor, GKeyZone, CurrentBreathing);
                Thread.Sleep(SafeDelay);
            }
            else
            {
                // Color/effect commands would turn the zones back on even at zero brightness.
                result &= SendV1Brightness(device, 0, LogoZone);
                Thread.Sleep(SafeDelay);
                result &= SendV1Brightness(device, 0, GKeyZone);
                Thread.Sleep(SafeDelay);
            }

            Thread.Sleep(SafeDelay);

            if (on)
            {
                foreach (byte zone in new[] { LeftStickZone, RightStickZone })
                {
                    if (!CurrentIsPreset)
                        result &= SendV1SolidColor(device, CurrentMainColor, zone, false);
                    else if (CurrentPreset == OXPClassicPreset)
                        result &= SendV1SolidColor(device, OXPClassicColor, zone, false);
                    else
                        result &= WriteReport(device, WithReportID(BuildV1Command(0xB8, 0x01, new byte[] { (byte)CurrentPreset, zone, 0x02 })));
                    Thread.Sleep(StickDelay);
                }
            }

            foreach (byte zone in new[] { LeftStickZone, RightStickZone })
            {
                result &= SendV1Brightness(device, CurrentBrightness, zone);
                Thread.Sleep(StickDelay);
            }
            return result;
        }

        // Keyboard-type mapping makes G-Key report press/release over vendor HID instead of Guide.
        protected override byte[] BuildRemapPage3(byte preset) =>
        [
            0x02, 0x38, 0x20, 0x03, preset,
            0x24, 0x02, 0x02, 0x05, 0x00, 0x00,
            0x25, 0x02, 0x01, 0x68, 0x00, 0x00,
        ];

        protected override void HandleEvent(byte buttonId, bool pressed)
        {
            ButtonFlags button = MapVendorButton(buttonId);
            if (button is ButtonFlags.OEM3 or ButtonFlags.OEM4)
            {
                if (pressed)
                    KeyPress(button);
                else
                    KeyRelease(button);
                return;
            }

            base.HandleEvent(buttonId, pressed);
        }

        public override void Close()
        {
            IsReading = false;
            KeyRelease(ButtonFlags.OEM3);
            KeyRelease(ButtonFlags.OEM4);
            base.Close();
        }

        protected override ButtonFlags MapVendorButton(byte buttonId)
        {
            return buttonId switch
            {
                0x22 => ButtonFlags.L4,   // M1 (left back paddle)
                0x23 => ButtonFlags.R4,   // M2 (right back paddle)
                0x24 => ButtonFlags.OEM3, // HOME
                0x25 => ButtonFlags.OEM4, // G-Key
                _ => base.MapVendorButton(buttonId),
            };
        }

        public override bool IsBatteryProtectionSupported(int majorVersion, int minorVersion) => true;

        protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
        {
            if (name == "BatteryChargeLimit")
            {
                SetBatteryChargeLimit(ManagerFactory.settingsManager.GetInt("BatteryChargeLimitPercent"));
                return;
            }

            base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
        }

        public override void SetBatteryChargeLimit(int chargeLimit)
        {
            if (!ManagerFactory.settingsManager.GetBoolean("BatteryChargeLimit"))
                chargeLimit = 100;

            if (chargeLimit < 0 || chargeLimit > 100)
                return;

            TryWriteEcByte(ECBatteryLimitAddress, (byte)chargeLimit);
        }

        public override void SetBatteryBypassChargingMode(int modeIndex)
        {
            byte modeValue = modeIndex switch
            {
                1 => 0x01, // Bypass on, charges during sleep/shutdown.
                2 => 0x0B, // Always on (OneXConsole EC_VALUE_BYPASS_POWER_MODE2).
                _ => 0x00,
            };

            TryWriteEcByte(ECBypassChargingAddress, modeValue);
        }
    }
}
