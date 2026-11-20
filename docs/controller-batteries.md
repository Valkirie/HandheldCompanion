# Controller battery sources

Quicktools displays the active controller's batteries independently. The system battery is separate. Percentages are hardware estimates; unavailable readings are not substituted with 0% or 100%.

## Supported sources

| Controller | Source | Available information |
| --- | --- | --- |
| Legion Go 1/2, XInput and DirectInput | Existing vendor HID stream | Independent left/right percentage, charging, connected and docked state |
| SDL controllers, including DualShock 4, DualSense, Switch Pro, Xbox and Steam Controller 2026 subclasses | SDL_GetGamepadPowerInfo | Percentage and charging state, when the installed SDL driver/device reports them |
| Original Steam Controller (Gordon) | HID BATTERY event | Percentage; charging state is unavailable |

SDL support is conditional: an unknown percentage stays unknown. XInput alone reports coarse levels, not a genuine percentage. Integrated controllers with no independent battery (for example Legion Go S, ROG Ally, MSI Claw and Zotac Zone) must not be assigned the system battery percentage. No new source was found for HC's raw-HID OneXPlayer or AYANEO controllers.

## Legion protocol provenance

The battery interpretation was backported from GoTweaks `XboxGamingBarHelper/Labs/LegionButtonMonitor.cs` at revision `99ed5f5f8c22bb78bfffee9b37f9a04094f30482`:
https://github.com/corando98/GoTweaks/blob/99ed5f5f8c22bb78bfffee9b37f9a04094f30482/XboxGamingBarHelper/Labs/LegionButtonMonitor.cs

| Header | Left % / charging | Right % / charging | Left/right connection |
| --- | --- | --- | --- |
| `04 00 A1` | 3 / 4 | 5 / 6 | 10 / 11 |
| `04 3C 74` | 5 / 6 | 7 / 8 | 12 / 13 |

Connection `01` means off, `02` docked/connected, `03` wirelessly connected. Other connection values are unknown. Charging `02` means charging and `01` means discharging; other values are unknown. Valid percentages are 0–100, including a legitimately empty battery. The two-byte framing difference is handled only for battery telemetry; unrelated input mappings are unchanged.

No additional HID reader, feature request, device mode change, or native DLL is introduced. Real-hardware verification is still required for both generations, both report headers, and docking transitions.

## LibHandheld audit

The requested repository https://github.com/KillerPixelCrew/LibHandheld was inspected at `master` (`15de1253d05e15d4b1bfd0456a23615f450e8fb5`), `refactor/3.0` (`0192fbc925e994d212332d9a4faed168fb9a2d09`), and `chore/device-integration-rework` (`bc7a7a133b4cbdae98837470e3fe1117c200a869`). These snapshots do not implement controller battery telemetry. Their battery APIs concern system charge limits/protection/bypass, not detachable-controller charge readings. No LibHandheld code was copied.

## GoTweaks source notice

GoTweaks' `LICENSING.md` identifies its original source files as MIT licensed; no GoTweaks binaries or VIIPER components are copied by this battery backport. Its source license notice follows verbatim:

MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE
