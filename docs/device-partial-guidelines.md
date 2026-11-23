# IDevice partial-file guidelines

These are HandheldCompanion implementation conventions, not platform requirements. Apply them when creating, splitting, or reviewing `IDevice` implementations. Acer, ASUS, Lenovo, MSI, Valve, and Zotac are aligned; other implementations are not automatically compliant just because they use the same suffixes.

## Layout

- Put each device class in `HandheldCompanion/Devices/<Vendor>/<DeviceClass>/`.
- Keep `<DeviceClass>.cs` as the main declaration, including its base class. Preserve the existing namespace; folders do not imply a namespace change.
- Add `<DeviceClass>.<Responsibility>.cs` only when that device has local members for the responsibility. Do not create empty secondary partials or duplicate inherited behavior.
- A simple device/vendor base may stay in one main file; do not add a second file merely to label its only implementation.
- Keep shared vendor helpers such as `AsusACPI`, `XGM`, `SapientiaUsb`, `FanTable`, and `ClawFirmware` at the vendor level. Do not copy them into every device folder.
- Partial files organize one class; they are not a reason to introduce interfaces, services, wrappers, or dependencies.

## Responsibility map

| File | Owns | Does not own |
| --- | --- | --- |
| Main `.cs` | Identity, illustration, constructor configuration, capabilities, default profiles/layouts/chords, compatibility reporting, settings routing, and genuinely cross-feature coordination. | Feature implementations or packet construction merely because a constructor/callback uses them. |
| `.Hid.cs` | Transport discovery, readiness, handles, open/close/reconnect/disconnect, raw transport operations, and device transport bootstrap, including ACPI/WMI setup when applicable. Lifecycle methods may call feature methods in the required order. | Input interpretation, feature policy, or packet construction. |
| `.Input.cs` | Incoming report/event pumps, dispatch, button/axis state, key mappings, press/release behavior, input synchronization, glyphs, and input-event subscriptions. | Controller configuration commands, lighting, or other feature configuration. |
| `.Controller.cs` | Controller modes, rear-button remapping, gyro enablement, touchpad passthrough, physical XInput settings, and controller initialization/configuration sequences. Owns sending, retries/delays, and sequencing for those operations. | Packet bytes or decoding rules. |
| `.Lighting.cs` | Lighting settings/state, effect selection, brightness/color APIs, lighting initialization, and sending lighting commands. | Building the sent byte arrays. |
| `.Fan.cs` | Fan calibration/policy, fan-profile application, measured speed, fan control APIs, and fan-specific WMI/EC access. | OEM performance-mode selection or constructing byte packets/curves. |
| `.Power.cs` | TDP/power limits, OEM performance modes, shift modes, and their feature-specific WMI/EC access. | Fan-speed policy, battery charging, or packet construction. |
| `.Battery.cs` | Charge limits, charging/bypass policy, and battery-specific WMI/EC access. | Packet construction or unrelated power/performance modes. |
| `.Protocol.cs` | Wire IDs, command enums, register/report layouts, fixed protocol metadata, every outgoing byte-packet/curve builder, and response decoding. | Device discovery, hardware I/O, settings lookups, feature state, logging, locks, timers, waits, or command sequencing. |

Store supporting fields with their owner: lighting caches in Lighting, button state in Input, controller mode in Controller, and transport handles in Hid. Store serialized command templates and wire-format metadata in Protocol. Physical fan operating bounds belong to Fan; EC register addresses describe the protocol.

## Packet construction versus sending

Protocol constructs bytes; the owning feature sends them. This applies to tiny fixed commands as well as variable packets, including byte-array payloads passed to WMI APIs. Report-ID framing belongs with the builder too; use the existing shared framing helper there. Do not leave inline packet literals in feature or lifecycle methods.

Examples:

- `AuraMessage` and the brightness packet builder belong in Protocol; `ApplyColor`, `ApplyColorFast`, and `SetLedBrightness` belong in Lighting.
- Controller mapping templates belong in Protocol; `ConfigureController` belongs in Controller, including its original lock, report order, and remapping choice.
- An ASUS fan-curve encoder belongs in Protocol; choosing/applying that curve belongs in Fan.
- MSI WMI byte-package construction belongs in Protocol; reading the current flags and sending the package belong in Battery, Fan, or Power.
- Lenovo `GetSmartFanMode`/`SetSmartFanMode` select an OEM performance mode despite their names, so they belong in Power. Reading/writing a fan RPM EC register belongs in Fan.

Builders and decoders must have explicit inputs. Pass firmware offsets/metadata into an encoder rather than having it read `FirmwareDevice`, `hidDevices`, or settings. Pure instance methods are acceptable where an existing virtual override is needed; do not change public/protected contracts just to make a method static. A builder may use fixed protocol constants/templates but must not mutate a shared template or depend on mutable feature state.

Named WMI calls and direct EC register access are not automatically byte-packet protocols. Keep their I/O with the feature that owns the operation. Do not invent a dictionary builder for a simple named WMI argument, or a transport wrapper for two EC byte reads/writes. Shared vendor/native helpers remain separate; this partial-file rule does not require splitting those helpers into per-device copies.

## Placement decision order

1. Does the member construct serialized bytes or decode a wire format? Put that part in Protocol.
2. Does it implement a specific feature? Use Controller, Lighting, Fan, Power, or Battery, including that feature's I/O and supporting state.
3. Does it consume/interpret incoming input or maintain input state? Use Input.
4. Does it manage transport lifetime, discovery, or generic transport I/O? Use Hid.
5. Is it device identity/configuration or a cross-feature coordinator? Keep it in the main file.

For a mixed method, split only the encoding/decoding that crosses the boundary; do not build a general framework. A lifecycle callback may orchestrate multiple features without acquiring ownership of their implementations. A callback serving only one feature may live in that feature's partial. If a method cannot be assigned by this order, ask for arbitration before moving it or adding another suffix.

## Safe refactoring and review

- Preserve class names, namespaces, inheritance, public/protected APIs, hardware IDs, firmware fallbacks, scaling, guards, exception handling, synchronization, delays, and operation order.
- Do not silently fix unrelated hardware behavior while reorganizing files. Preserve read-modify-write semantics and even apparently redundant reads until a separate change establishes they are unnecessary.
- Keep dependent field initializers together, or explicitly preserve their initialization order. Do not assume ordering across partial files.
- Preserve conditional-compilation behavior, including alternative native/HID paths. File-local defines do not follow a moved method automatically.
- Keep each partial's imports relevant to its own implementation.
- Validate byte-for-byte output for changed encoders with one small runnable check; build the solution. Hardware validation remains separate from compilation.
- When available locally, run `.github/scripts/check-device-partials.ps1` for the aligned vendors. By arbitration, this check stays local-only in the ignored `.github/scripts` folder and is not distributed with a clone. It is a lightweight ownership/structure guard and packet check, not a full semantic analyzer or hardware test.

## Arbitration record

The agreed defaults are: separate Lighting/Fan/Power/Battery features; a dedicated Controller partial for configuration; Protocol constructs all sent byte packets without hardware I/O; named WMI/EC operations stay with their feature; only nonempty secondary partials are created. Update this document when a future arbitration changes these defaults, then align affected code and checks rather than allowing contradictory local conventions.
