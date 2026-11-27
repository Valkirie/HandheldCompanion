# Handheld UI/UX guidelines for contributors and AI assistants

## Purpose and scope

Read this document before designing, implementing, or reviewing HandheldCompanion UI/UX. Apply it to the main window, QuickTools, onboarding, settings, library, dialogs, overlays, and text-entry flows. A handheld is not just a desktop with a smaller screen: users need a usable default experience while holding the device, without a physical mouse or keyboard.

This is an attributed, paraphrased synthesis of the five Microsoft sources below, not a reproduction of their articles. Sections labeled **Microsoft guidance** summarize those sources; **HC implementation advice** translates them to this Windows/WPF application. Advice is a design target, not proof that the current application meets it, an Xbox certification requirement for HC, or a mandate to implement every game-specific feature.

The handheld source describes a small screen viewed from about 12 inches away and gamepad-first interaction. Consider low vision, cognitive/learning disabilities, limited reach, fatigue, tremor, assistive inputs, and situational barriers such as glare or muted audio. A customization setting does not excuse an inaccessible path to that setting.

## Sources and maintenance

| ID | Microsoft source | Main lessons |
| --- | --- | --- |
| H | [Handheld Compatibility program guidelines](https://learn.microsoft.com/en-us/gaming/gdk/docs/gdk-dev/pc-dev/handheld/handheld-guidance?view=gdk-2610) | Defaults, iconography, virtual keyboard, readability, display support |
| T | [XAG 101: Text display](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/101) | Rendered text measurements, scaling, glyphs, fonts, spacing, alignment |
| I | [XAG 107: Input](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/107) | Equivalent input choices, remapping, physical demands, touch and pointer operation |
| N | [XAG 112: UI navigation](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/112) | Consistency, logical navigation, looping, discoverability, escape paths |
| F | [XAG 113: UI focus handling](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/113) | Highly visible focus, on-screen focus, modal containment |

Source snapshot: the H URL selects GDK 2610; the retrieved pages report November 2026 updates. These are living documents: recheck the sources before relying on API availability or numeric thresholds, and update this reference when recommendations change. Additional linked articles were not reviewed here. In particular, T delegates detailed contrast requirements to XAG 102; this document does not claim a complete contrast audit or full XAG coverage.

## Quick rules for AI implementations

1. Make the default handheld experience usable before users change settings.
2. Every UI task must work with a gamepad alone and with keyboard-only digital input. Touch and mouse are additional paths, not required escape hatches.
3. Keep actions and prompts consistent; prompts must reflect the current input device and effective mapping.
4. Make focused controls unmistakable and keep them visible. Never lose focus behind a modal or leave it on hidden content.
5. Supply controller-operable text entry, including a virtual keyboard when appropriate.
6. Measure rendered text, not just a `FontSize` value. Support larger text and proportionally larger glyphs without losing content or actions.
7. Reflow for the actual viewport and scale rather than shrinking a desktop layout to fit.
8. Do not make holds, rapid taps, chords, dragging, gestures, or motion the only way to perform a UI task.
9. Reuse existing controls, resources, input routing, accessibility support, and platform capabilities. Do not add a new framework or abstraction merely to follow this guide.
10. Include validation evidence for UI changes. Do not claim handheld/accessibility compliance from compilation or screenshots alone.

## 1. Defaults and supported display

**Microsoft guidance (H)**

- Detect handheld context and choose sensible defaults automatically: suitable resolution/settings, gamepad input expectations, a virtual keyboard for text entry, and larger text. Users should not have to discover a handheld-mode setting first.
- H shows Windows device-form detection via `RtlGetDeviceFamilyInfoEnum` and `DEVICEFAMILYDEVICEFORM_GAMING_HANDHELD` (`0x0000002E`). Detection is a starting point, not a replacement for navigation and focus design.
- Use available screen space without substantial letterboxing or aspect-ratio distortion. Small displays suffer disproportionately from wasted space.
- Game-specific accommodations such as aim assistance may be needed where a controller offers less precision than a mouse.

**HC implementation advice**

- Use existing device information before adding another detection mechanism. Preserve explicit user choices; do not reset preferences on every launch or force controller-only behavior when docked.
- Base layout on the window's usable viewport, not solely a device name, desktop resolution, or assumed 16:9 ratio. Account for taskbars, overlays, DPI, keyboard occlusion, resizing, and external displays.
- Prefer wrapping labels, flexible sizing, adaptive columns, and reachable vertical scrolling over fixed dimensions, tiny type, or two-axis scrolling. Keep navigation and primary actions available in narrow layouts.
- Keep onboarding and recovery usable before profiles/remappings are configured. Game rendering/performance guidance is not permission to change system display modes or power settings as a side effect of a UI change.

## 2. Text readability, glyphs, and typography

**Microsoft guidance (H, T)**

All important text counts: titles, labels, descriptions, placeholders, input values, errors, notifications, prompts, text embedded in images, and any applicable chat/subtitles. Improving only headings does not fix unreadable supporting text.

### Keep the two sets of size recommendations distinct

| Source/context | Resolution or density | Minimum rendered text height | Recommendation |
| --- | --- | --- | --- |
| H handheld compatibility | 1280 x 720 | 9 px | 12 px or more |
| H handheld compatibility | 1920 x 1080 | 14 px | 18 px or more |
| T console accessibility | 1080p / 4K | 26 / 52 px | Minimum default body height |
| T PC/VR accessibility | 1080p / 4K | 18 / 36 px | Minimum default body height |
| T mobile / Xbox Game Streaming | 100 / 200 / 400 DPI | 18 / 36 / 72 px | Scale linearly with density |

H's compatibility floor is not the same as T's accessibility target. For HC, use at least the applicable PC accessibility target as a starting point and evaluate actual handheld size/viewing conditions; the smallest permitted compatibility text is not a sensible design goal. T's mobile density examples are useful physical-size context, not a claim that every Windows handheld is a phone.

### Measure what users actually see

- T defines body height from the highest ascender to the lowest descender, including x-height. It is not the control height, line box, nominal font size, or icon outline size.
- Capture the UI at its actual output resolution and measure a word containing ascenders and descenders. T's Paint method counts edge pixels with contrast above 2:1 against the background and excludes those below 2:1. That edge-measurement rule is not a general text-contrast target.
- Bitmap fonts need explicitly larger variants; they do not automatically honor DPI/font settings. H notes that TrueType rendering through DirectWrite can use Windows scaling facilities.
- OS magnification does not substitute for readable default text.

### Scaling and glyphs

- Allow text to reach 200% of T's applicable minimum size without losing content, meaning, or functionality. User-chosen sizes below the default minimum are acceptable; small defaults are not.
- Preserve heading/body hierarchy at larger sizes. Overflow must remain readable through scrolling, an accessible text popup, or appropriate abbreviations; reading one UI must not require both horizontal and vertical scrolling.
- Scale icons/glyphs with text up to 200%. The letter inside a controller glyph must independently meet the text minimum; a large circle around a tiny letter is insufficient.
- Increase surrounding text/line containers where necessary to fit the complete glyph. Do not clip icons or truncate prompts when enlarging text.

### Font, spacing, case, and alignment

- Include a sans-serif option, a non-stylized alternative to decorative fonts, and complete character coverage for every supported language.
- For text blocks longer than two lines, offer configurable line width, line/paragraph/letter/word spacing, or meet T's suggested defaults:
  - Maximum line length at 100% text size: 80 characters/glyphs, or 40 for Chinese/Japanese/Korean, excluding spaces.
  - Line spacing: at least 1.5; measure ascender-to-ascender between lines.
  - Paragraph spacing: at least twice the line spacing.
  - Letter spacing: T describes a minimum spacing of 0.12 times the font size.
  - Word spacing: T describes a minimum spacing of 0.16 times the font size.
- Provide sentence-case text instead of forced all-caps/all-lowercase lines. T exempts one- or two-word labels.
- Align text to the language's reading direction rather than centering or fully justifying paragraphs, or let users select an appropriate alignment.
- Make text readable against its actual background, including changing imagery. Use the separate contrast guidance for a complete assessment.

**HC implementation advice**

- WPF uses device-independent pixels (DIPs, nominally 1/96 inch). `FontSize="18"` is not proof of an 18-pixel rendered body height. Physical output depends on font metrics, DPI, scaling, and transforms; approximately, output pixels = DIPs x DPI / 96 before other transforms, but measure glyph body height separately.
- Windows logical scaling DPI is not necessarily panel physical pixel density. Do not confuse either with an app text-size preference or apply DPI scaling twice.
- Prefer shared typography/theme resources and existing layout controls. Avoid fixed-height cards/buttons that clip at larger font sizes.
- Test long translations, CJK glyphs, fallback fonts, multiline errors, and localized numbers/units. Preserve the reading order after layout reflow.
- Do not hide essential instructions behind mouse-only hover tooltips. Provide a focus/controller-accessible way to read expanded content.

## 3. Input choice and physical demands

**Microsoft guidance (I)**

- Support both analog and digital UI navigation. Every component's functionality must also be operable through single, non-simultaneous digital presses.
- Provide in-application remapping even when the platform supports it. Prefer mapping actions to inputs over merely swapping buttons; include analog/digital controls, independent X/Y inversion per stick, and PC Esc where applicable.
- Update every hint, tutorial, control map, and label after a remap.
- Remapping alone does not remove speed, complexity, or duration barriers. Avoid rapid repeated presses, extended holds, simultaneous buttons, and complex sequences; offer less demanding alternatives or bypasses where those demands cannot be removed.
- Toggles, automatic holds/actions, simplified action mappings, and slower gameplay can reduce physical demands in games. UI sliders should not require holding a selection button while adjusting them.
- Provide alternatives to multipoint touch gestures and path-based gestures such as pinching, swiping, drawing, or dragging. Critical speech/motion actions need a digital alternative.
- Avoid mandatory simultaneous use of two sticks or a stick plus D-pad. Offer single-stick alternatives where relevant, including remapping stick clicks and D-pad-only actions.
- For keyboard support, cover the entire journey: start, settings, operation, and exit. Support standard/adaptive controllers and applicable platform assistive inputs, not only touch.
- Allow independent analog sensitivity changes of at least 50% above and below default for applicable sticks, triggers, wheels, and mouse input.

**HC implementation advice**

- A virtual mouse controlled by a stick is not a substitute for deterministic D-pad focus navigation. A user must not need pointer precision to configure accessibility or remapping.
- Sliders, toggles, combos, tabs, context menus, pickers, and collection management need digital equivalents. For an edit mode, use a single activation followed by directional changes and clearly documented finish/cancel actions, not a held chord.
- Keep an operable cancellation/recovery route during mapping capture, including with a gamepad. Do not let changing the UI controls strand the user.
- Do not make gyro, a rear paddle, a hardware-specific OEM key, a dual-stick maneuver, or a timed button combination the sole route to essential UI actions.
- Keep keyboard, touch, mouse, and controller paths consistent and avoid duplicate activation when multiple input routes feed the same command. Apply game-only suggestions to HC only where the corresponding feature exists; HC cannot guarantee accessibility inside third-party games.

## 4. Touch, pointer cancellation, and text input

**Microsoft guidance (H, I)**

- Trigger a virtual keyboard when text needs entry, commonly when a textbox is touched or has input focus and the confirm/A button is pressed. Users must be able to enter text using a gamepad alone.
- H permits a custom keyboard or the Windows keyboard. Its Windows example uses `CoreInputView.GetForCurrentView().TryShow(CoreInputViewKind.Gamepad)` and `TryHide()`; these are Windows APIs, not GDK-dependent APIs.
- The CoreInputView API dates to Windows 10 build 17763; the named Gamepad enum requires SDK 10.0.26100.3624 or newer. H shows numeric enum value 7 for older headers. Older headers accepting a value does not prove the running OS implements gamepad keyboard behavior.
- `TryShow` is conditional: Windows may decline to show the keyboard, including when a physical keyboard is attached. Do not assume success.
- For pointer/touch operations, ordinarily activate on mouse-up/touch-end, with a way to cancel before completion by moving away; otherwise provide a simple undo. Essential down-event actions, such as a game's instrument simulation, are an explicit exception, not a reason for all UI buttons to fire on press.
- Support platform dictation/speech-to-text where available for text-entry scenarios.
- Mobile-oriented I guidance recommends adjustable touch target size/spacing/position, saved layouts and presets, portrait/landscape support, platform switch/voice access, separated targets, and small inactive gaps to reduce accidental activation.

### Source touch-target examples (mobile-specific, not WPF constants)

| I context | Physical default target size | At 100 / 200 / 400 DPI |
| --- | --- | --- |
| Phone | 15 x 15 mm or 15 mm diameter | 59 / 118 / 236 px per dimension |
| Tablet | 24 x 24 mm or 24 mm diameter | 94 / 189 / 378 px per dimension |

I scales these examples linearly with density. They describe touch-hit areas, not just visible icons. They are not a universal Xbox handheld certification threshold or a fixed DIP value to paste into HC.

**HC implementation advice**

- Inspect HC's existing keyboard integration before adding an API/dependency. Verify the exact Windows version, window hosting model, SDK, and current-view support; a game C++/WinRT snippet is not a drop-in WPF implementation.
- Test text editing, focus transfer, confirm/cancel, physical-keyboard attachment, denied/unsupported keyboard requests, and repeated opening/closing. Failures must leave a recoverable UI, not an invisible text-entry trap.
- Keep the field, relevant error, and finish/cancel actions visible when the keyboard opens. Avoid a loop that reopens the keyboard immediately after dismissal or steals focus every frame.
- Treat phone/tablet recommendations as ergonomic context. Choose touch targets based on physical handheld use and actual hit testing; separate neighboring controls and preserve digital alternatives.
- Use standard pointer cancellation behavior for ordinary controls. For destructive/system-changing actions, provide an accessible confirmation or suitable recovery without requiring a long hold as the only safeguard.

## 5. Consistent navigation and discoverability

**Microsoft guidance (N)**

- Accessibility settings must be reachable from initial launch. N offers three approaches: accessibility configuration as the first screen; accessible defaults; or accessible defaults informed by available platform preferences. Its default-based approaches include readable text/contrast, narration and subtitles enabled, and distractions disabled. If platform narration preferences cannot be read, N recommends narration enabled by default.
- Keep repeated components in the same relative visual and programmatic order: titles, navigation, prompts, and actions should not change position or meaning arbitrarily between screens.
- Support keyboard-only and controller digital navigation plus other platform-supported input paths. Use a logical sequence that preserves meaning; when meaning does not dictate sequence, follow the visual layout.
- Directional navigation in a grid should move to the visually expected neighbor, not an unrelated item chosen by internal collection order.
- Loop from last to first and first to last for one-dimensional menus (up/down only or left/right only). Multidirectional grids do not need this looping; N's example says not to apply first/last looping to them. Offer an option to enable/disable menu looping.
- Provide more than one way to locate content in complex multi-screen information sets, such as browsing plus search/filtering or a list alternative to a spatial view.
- Keep persistent routes back to the main/initial screen and previous menu.
- A user who enters a control with an input method must be able to leave with that method. If leaving uses a different interaction than normal, display clear instructions; capture/remapping is a typical special case.

**HC implementation advice**

- Follow existing action conventions (commonly A/confirm, B/back, directional navigation, and shoulders for tabs) and effective mappings. The sources' example bindings are not a mandate to hardcode Xbox letters for all controllers.
- Preserve contextual back behavior: dismiss the active popup/edit mode first, then return to its owning page. Make close/exit reachable without a mouse-only title-bar button.
- Review tab order, directional order, automation reading order, and reflow together. Visual proximity alone is not sufficient when it contradicts meaning; arbitrary traversal by tree enumeration is not sufficient either.
- For HC libraries, provide reachable search/filter/browse paths rather than assuming a user can scan a dense artwork grid.
- Use accessible native/control automation semantics for names, values, states, and actions. A sound on focus change is not screen narration. Respect platform assistive settings where supported and record unsupported paths rather than claiming accessibility from keyboard support alone.

## 6. Visible focus and focus lifecycle

**Microsoft guidance (F)**

- Every focused UI element needs a highly visible indicator. Options include a border, contrasting fill, larger size, stronger font weight, or combinations. A subtle glow alone can be imperceptible.
- The indicator must stay visible on all backgrounds, including images/animation, and on every focusable element.
- Do not move focus to hidden/offscreen content. When a modal appears, move focus to its first interactable control and prevent navigation to underlying UI while it is open.

**HC implementation advice**

- Distinguish focus (the next action target), selection (the chosen value/item), hover, pressed, and disabled states. Avoid color-only distinctions; a clear outline/shape/weight cue survives more visual conditions.
- Choose robust contrast in each theme and over artwork, and avoid focus-size changes that clip or displace adjacent controls.
- On page/overlay entry, place focus on a meaningful visible control. Scroll/realize a target as part of navigation so users never encounter an invisible focus stop.
- On dialog/popup close, restore focus to the launching control; if removed, choose a meaningful visible fallback. When a focused item disappears or becomes disabled, recover explicitly rather than retaining a dead target.
- Keep focus stable during asynchronous refresh, filtering, virtualization, collection updates, layout reflow, and controller reconnection. Modal containment is intentional; an inescapable custom-control focus trap is not.
- In WPF, check actual keyboard focus, logical focus scopes, and HC's controller highlight together. A painted highlight on one control while activation targets another is a functional bug.

## 7. Where to start in HandheldCompanion

These are repository inspection entry points, not assertions that they already implement all guidance:

- [Views](../HandheldCompanion/Views), [ViewModels](../HandheldCompanion/ViewModels), [Controls](../HandheldCompanion/Controls), [Styles](../HandheldCompanion/Styles), and [App.xaml](../HandheldCompanion/App.xaml): layout, control templates, theme/typography resources, and interaction bindings.
- [UIGamepad.cs](../HandheldCompanion/UI/UIGamepad.cs), [GamepadWindow.cs](../HandheldCompanion/Views/Classes/GamepadWindow.cs), and [HighlightAdorner.cs](../HandheldCompanion/HighlightAdorner.cs): inspect controller routing and visible focus before adding page-local navigation.
- [OnScreenKeyboard.cs](../HandheldCompanion/Misc/OnScreenKeyboard.cs) and [QuickKeyboardPage.xaml](../HandheldCompanion/Views/QuickPages/QuickKeyboardPage.xaml): inspect existing text-entry paths and platform limitations.
- [Properties](../HandheldCompanion/Properties) and [Localization](../HandheldCompanion/Localization): reuse translations and existing localization behavior.

Read the actual implementation and relevant callers before editing. Prefer one shared fix when the defect is in shared behavior, but do not expand a page-level task into an unrequested redesign.

## 8. Acceptance checklist and smallest runnable check

Use this checklist for affected flows; mark untested/not-applicable items explicitly. A build cannot establish visual or physical usability.

### Test conditions

- Real handheld at typical holding distance, not only a large development monitor.
- Representative viewports: 1280 x 720, 1280 x 800 (16:10), 1920 x 1080, and applicable device-native sizes; include a narrow/resized window and external display.
- Supported Windows display scaling, app text scaling up to 200%, and DPI transitions between displays.
- Light/dark and supported high-contrast configurations; artwork or changing backgrounds.
- Long translated strings and CJK content; supported screen-reader/assistive input paths.
- Gamepad only, keyboard only, then touch/mouse; input switching and disconnect/reconnect.

### Review checks

- [ ] First launch and accessibility/settings are usable before customization.
- [ ] Every action, including back/close, slider editing, pickers, context menus, and capture cancellation, works with digital input alone.
- [ ] No essential action requires simultaneous buttons, rapid taps, prolonged holds, drag paths, precise pointing, or motion; alternatives are visible and equivalent.
- [ ] Prompts reflect the active device and effective remapping without confusing unavailable inputs.
- [ ] Every focus stop is visible, meaningful, and activatable; focus and activation refer to the same control.
- [ ] Grid directions follow the layout; one-dimensional looping is deliberate and grids do not inherit arbitrary first/last wrapping.
- [ ] Modals receive and contain focus; close/cancel restores it correctly.
- [ ] Filtering, item removal, virtualization, and refresh do not lose focus or silently move it behind content.
- [ ] Virtual keyboard entry, dismissal, confirmation, errors, unsupported requests, and physical-keyboard cases remain recoverable.
- [ ] Actual rendered body heights and letters inside glyphs meet the chosen source-specific targets.
- [ ] At 200% text scaling, content and all actions remain readable/reachable without clipping or two-axis text scrolling.
- [ ] Fonts, spacing, case, alignment, translations, and focus visibility survive supported layouts/themes.
- [ ] Touch hit areas and gaps are usable on hardware, and pointer release-away cancels ordinary activation.
- [ ] Assistive names/states/values and reading order convey the UI; inaccessible paths are documented rather than assumed to work.

### Minimum reproducible UI walkthrough

1. Open the affected screen using only the gamepad. Navigate to every action with the D-pad and activate representative controls, including a slider/combo and text field if present.
2. Open and cancel its modal or capture/edit state. Confirm focus returns to the invoking control and nothing behind the modal can activate while it is open.
3. Enter and cancel text using the virtual keyboard. Repeat after attaching a physical keyboard or on a system where the gamepad keyboard is unavailable.
4. At the smallest supported viewport and 200% text size, navigate/scroll through all content. Capture and measure the smallest label and glyph letter; check long localized text.
5. Repeat navigation and exit with keyboard-only digital input. For pointer controls, press, move away, then release and confirm no unintended activation.

Record the screen, device/OS, resolution, scaling, inputs, and pass/fail observations in the change description. For non-trivial navigation/focus logic, also leave the smallest runnable regression check using the repository's existing check/test conventions, without adding a framework solely for this purpose. Manual hardware checks supplement that check; do not represent an automated build as having performed them.
