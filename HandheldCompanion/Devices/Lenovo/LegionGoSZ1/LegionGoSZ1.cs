using HandheldCompanion.Actions;
using HandheldCompanion.Inputs;

namespace HandheldCompanion.Devices.Lenovo;
public partial class LegionGoSZ1 : LegionGo
{
    public LegionGoSZ1()
    {
        // device specific settings
        ProductIllustration = "device_legion_go_s";
        // used to monitor OEM specific inputs
        vendorId = 0x1A86;
        productIds = [0xE310, // xinput
 0xE311, // dinput
 ];
        hidFilters = new()
        {
            {
                0xE310,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // xinput
            {
                0xE311,
                new HidFilter(unchecked((short)0xFFA0), unchecked(0x0001))
            }, // dinput
        };
        // IMU matrices loaded from LegionGoSZ1.json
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
        CpuClock = 5000;
        DefaultLayout.AxisLayout[AxisLayoutFlags.RightPad] = [new MouseActions
        {
            MouseType = MouseActionsType.Move,
            Filtering = true,
            Sensivity = 15
        }

        ];
        DefaultLayout.ButtonLayout[ButtonFlags.RightPadClick] = [new MouseActions
        {
            MouseType = MouseActionsType.LeftButton
        }

        ];
    }
}
