# Acer Predator Atlas 8 backport audit

## Source and scope

Protocol source: [LibHandheld Acer family](https://github.com/KillerPixelCrew/LibHandheld/tree/03f31126cc2188cb3d038ec29e8f5692f0014c79/src/LibHandheld/Families/Acer), audited at commit `03f31126cc2188cb3d038ec29e8f5692f0014c79`.
The upstream MIT notice is retained in `HandheldCompanion/Devices/Acer/LICENSE`.

Detection requires PTL baseboard `F900_PTG` and system model `Predator PA08-I51`.
This does not identify other Acer systems from a controller VID/PID or marketing name.
The port uses HC's `IDevice`, `hidDevices`, HID write lock, settings callbacks, fan hooks,
LED hooks and native `set_long_limit`/`set_short_limit` hooks. No new dependency or
LibHandheld runtime/service framework is introduced.

## Protocol findings and HC integration

| Feature | Audited protocol | HC behavior |
| --- | --- | --- |
| Gamepad/rumble | Standard XInput `0502:F901`; DInput `F90A` is a different topology | Uses HC's existing XInput input/rumble after a reversible mode change; no replacement controller implementation |
| Controller command lane | Release `0100`, `FFA0:0001` / `FFF0:0040`, 64-byte reports; request ID `0F`, reply ID `10` | Reads command `26`/reply `27` before immediate command `24`; selects XInput plus Combination rear keys; handles re-enumeration through HC arrival/removal |
| Rear keys | `FFF1:00F5`, MI_01; release `0004`/16 bytes or `0100`/15 bytes; ID `9A`, bit 1 right M1, bit 2 left M2 | OEM3/right, OEM4/left; full held state including simultaneous press and explicit release; other reports do not release keys |
| Front keys | Guide notification `9E 00 00 05 00` has no release; QAM MI_02 `0088:0001`, `37 81 FF` down / `37 00 00` up | OEM1/main window with timed release, OEM2/quick tools with native release; ordinary keyboard holds are not suppressed |
| Lighting | Complete 883-byte section at absolute offset 586; addresses big endian; 55-byte chunks | Retains all bytes before editing the selected 220-byte animation; solid, breathing, brightness and independent left/right rings; command `21` writes RAM only; no `22` ROM save |
| Lighting layout | Selected animation header: effect, 9 slots, inverse speed 0..20, brightness 0..100; RGB slots 0..3 right, 4..7 left | Preserves ninth slot, unused frames, other animations and trailing bytes; breathing uses a black second visible frame; trims writes to changed range; invalidates cache on uncertain writes |
| EC | I2C HID `1025:174B`, `FF05:0001`, feature ID `A0`; little-endian payload request `A000`, reply `E000` plus matching command | Uses `hidDevices` and Acer's named global mutex across SetFeature, 20 ms delay and GetFeature; never assumes SetFeature is acknowledgement |
| Power | Command `0002`, manual profile 3; PL1 at payload 6, PL2 at 10; firmware bound selector at 25, result at 26 | Reads firmware bounds, retains the complete 25-byte profile, changes only PL1/PL2, then selects Manual with command `0001`; validates requested limits and keeps PL2 >= PL1 |
| Power presets | Upstream manual presets Quiet 20/20 W, Balanced 25/37 W, Turbo 30/37 W | Uses HC device power profiles; native writes use HC's OEM TDP method setting; firmware PL2 maximum remains separate from sustained maximum |
| Fans | EC health mask `02CD`; WMI `root\\WMI:AcerGamingFunction`; SYS/SYS2 selection bits 1/2, behavior shifts 2/4, speed selectors 2/3 | Uses software-fan hooks, 0..100 firmware duty, acknowledged WMI status, 30 ms pacing; captures original behavior/manual duty before changes; no invented RPM-to-duty conversion |
| Temperature | EC command `0008`, operation 2, health index 1, uint16 payload offset 7 | HC CPU temperature fallback, rejects values above 150 C |
| Battery | WMI `BatteryControl`, battery 1, function mask 1, acknowledged status | Boolean optimized-charging protection through HC's `BatteryChargeLimit`; not bypass, calibration, or arbitrary percentage control |
| Motion | Standard Windows sensors, gyro degrees/second and acceleration g; independently confirmed `(X,Y,Z) -> (X,Z,-Y)` | Device JSON for both matrices; existing HC Windows sensor discovery/calibration; no controller tilt-to-stick data masquerading as raw IMU |

## Lifetime, failure handling and deliberate exclusions

- OEM readers use bounded reads, generation checks, state transitions and disconnect/close releases.
- Normal close restores captured controller mode, the complete manual power profile and active mode,
  battery protection, and fan settings before disposing HC-owned HID devices.
- When original fan behavior cannot be read, release requests firmware Auto and logs it as unverified;
  it does not claim exact restoration. Missing manual fan duty also falls back to Auto.
- Original controller/power/battery values must be readable before these controls are changed.
- Native failures and missing acknowledgements are logged as uncertain. Individual transactions
  are not resent internally. HC's existing policy/watchdogs may issue later requests.
- Lighting is deliberately volatile and remains in controller RAM at normal close, matching upstream.
- Restoration records are in memory, following HC device lifetime conventions. This is **not**
  upstream's persistent recovery journal: process crash/forced termination cannot guarantee restoration.
- DirectInput raw fallback and its special rumble encoder are not copied because HC takes ownership
  in XInput mode. Release `0004` supports audited OEM input only, not the unverified lighting command lane.
- Upstream fan RPM indices 4/8 are not exposed as percentages; HC has no per-fan RPM device contract.
- No MSIX package disable, forced keyboard disable, scheduled task, service takeover, FSE policy change,
  calibration write, arbitrary key remap, or ROM persistence is performed. OEM Predator software can
  compete for fan/lighting ownership and should be closed when validating these controls. Native
  front-key long holds remain Windows keyboard behavior; they are not silently force-disabled.
- No guessed sensor scale correction is introduced. Upstream marks full hardware verification false.

## Runnable check

From the repository root:

`dotnet run --project tests/Atlas8Protocol/Atlas8Protocol.csproj`

This compiles the actual pure protocol partial with no test framework, exercises button decoding,
command framing and rejection, opaque-byte preservation, fan packing and both JSON motion mappings.
It does not open hardware and does not establish firmware acceptance or lifecycle correctness.

## Hardware acceptance still required

1. Verify device selection and both HID vendors on a real PA08-I51; test initial XInput and DInput topology.
2. Confirm M1/M2, both-held/release, front short presses, and unplug/replug while holding each key.
3. Select HC's OEM TDP method. Check firmware-discovered PL1/PL2 bounds, presets and explicit changes
   under load, then confirm exact mode/profile restoration after normal exit.
4. Check left/right software fan duty, automatic release and CPU temperature fallback. Independently
   verify the Auto fallback when getters are unavailable; do not treat it as proven restoration.
5. Confirm optimized charging and restoration without invoking calibration or bypass.
6. Confirm solid/breathing, brightness/off/on, separate rings and Ambilight; ensure unrelated
   mappings, ninth slot, animations and ROM survive. Power-cycle to check RAM-only persistence.
7. Check six gravity poses and isolated gyro rotations through HC calibration, plus sleep/wake,
   repeated HC open/close, OEM contention and shutdown while hardware is unavailable.
