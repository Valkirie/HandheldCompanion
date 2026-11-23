using HandheldCompanion.Actions;
using HandheldCompanion.Inputs;
using HandheldCompanion.Managers;
using System;
using WindowsInput.Events;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoTablet : LegionGo
{
    public LegionGoTablet()
    {
        // device specific settings
        ProductIllustration = "device_legion_go";
        // used to monitor OEM specific inputs
        vendorId = 0x17EF;
        productIds = [0x6182, // xinput
 0x6183, // dinput
 0x6184, // dual_dinput
 0x6185, // fps
 0x61EB, // xinput (2025 FW)
 0x61EC, // dinput (2025 FW)
 0x61ED, // dual_dinput (2025 FW)
 0x61EE, // fps (2025 FW)
 ];
        hidFilters = new()
        {
            {
                0x6182,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // xinput (old FW)
            {
                0x6183,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // dinput (old FW)
            {
                0x6184,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // dual_dinput (old FW)
            {
                0x6185,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // fps (old FW)
            {
                0x61EB,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // xinput (2025 FW)
            {
                0x61EC,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // dinput (2025 FW)
            {
                0x61ED,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // dual_dinput (2025 FW)
            {
                0x61EE,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // fps (2025 FW)
        };
        // fix for threshold overflow
        GamepadMotion.SetCalibrationThreshold(124.0f, 2.0f);
        // https://www.amd.com/en/products/processors/handhelds/ryzen-z-series/z1-series/z1-extreme.html
        // https://www.amd.com/fr/products/processors/laptop/ryzen/7000-series/amd-ryzen-7-7840u.html
        nTDP = new double[]
        {
            15,
            15,
            20
        };
        cTDP = new double[]
        {
            5,
            30
        };
        GfxClock = new double[]
        {
            100,
            2700
        };
        CpuClock = 5100;
        // IMU matrices loaded from LegionGoTablet.json
        OEMChords.Add(new KeyboardChord("Desktop", [KeyCode.LWin, KeyCode.D], [KeyCode.LWin, KeyCode.D], true, flushInterval: 10));
        OEMChords.Add(new KeyboardChord("Page", [KeyCode.LControl, KeyCode.LMenu, KeyCode.Tab], [KeyCode.LControl, KeyCode.LMenu, KeyCode.Tab], true, flushInterval: 10));
        // device specific layout
        DefaultLayout.AxisLayout[AxisLayoutFlags.RightPad] = [new MouseActions
        {
            MouseType = MouseActionsType.Move,
            Filtering = true,
            Sensivity = 15
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.RightPadClick] = [new MouseActions
        {
            MouseType = MouseActionsType.LeftButton,
            HapticMode = HapticMode.Down,
            HapticStrength = HapticStrength.Low
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.RightPadClickDown] = [new MouseActions
        {
            MouseType = MouseActionsType.RightButton,
            HapticMode = HapticMode.Down,
            HapticStrength = HapticStrength.High
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.B5] = [new ButtonActions
        {
            Button = ButtonFlags.R1
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.B6] = [new MouseActions
        {
            MouseType = MouseActionsType.MiddleButton
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.B7] = [new MouseActions
        {
            MouseType = MouseActionsType.ScrollUp
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.B8] = [new MouseActions
        {
            MouseType = MouseActionsType.ScrollDown
        }

        ];
    }

    protected override void QuerySettings()
    {
        // raise events
        SettingsManager_SettingValueChanged("LegionControllerMode", ManagerFactory.settingsManager.GetInt("LegionControllerMode"), false, true);
        // SettingsManager_SettingValueChanged("LegionControllerPhysicalXInput", ManagerFactory.settingsManager.GetBoolean("LegionControllerPhysicalXInput"), false, true);
        base.QuerySettings();
    }

    protected override void SettingsManager_SettingValueChanged(string name, object? value, bool temporary, bool initializing)
    {
        switch (name)
        {
            case "LegionControllerMode":
            {
                GamepadMode controllerMode = (GamepadMode)(Convert.ToInt32(value) + 1);
                ApplyGamepadMode(controllerMode);
            }

                break;
        /*
            case "LegionControllerPhysicalXInput":
                {
                    bool enabled = Convert.ToBoolean(value);
                    SetPhysicalXInputEnabled(enabled);
                }
                break;
                */
        }

        base.SettingsManager_SettingValueChanged(name, value, temporary, initializing);
    }
}
