# Handoff (`V4_10_17`)

Read this before editing `VictusUtilities.cs`. It covers the current state, visual rules, hard constraints, and known WPF pitfalls so working fixes do not get reverted.

## 1. Project & Build Constraints
- Target hardware: Supported 1-zone HP Victus models (dynamic `Win32_ComputerSystem.Model` header; 4-zone HP OMEN 16 planned later). Uses `hpqBIntM` WMI 1-zone RGB and HP WMI `0x2B` Battery Doctor charge limiting.
- Compiler: Windows `.NET Framework 4.x` `csc.exe` via `build_exe.bat`. C# 5 syntax only (no `$"..."` interpolation, no `?.`, no `nameof()`, no `out var`).
- Packaging: Always ship a nested `VictusUtilities.zip` with a single `VictusUtilities/` root folder containing `VictusUtilities.cs`, `VictusUtilities.ico`, `build_exe.bat`, `CHANGELOG.md`, `README.md`, and `HANDOFF.md`.
- Versioning: `V<Iteration>_<Major>_<Minor>` (underscores, no dots). `Minor` resets to `0` when `Major` increments (e.g., `V4_10_17` -> next major = `V4_11_0`). `Iteration` `4` is the smoky dark contour glass / Acrylic-style glassmorphism UI. Update `AppVersion` in `VictusUtilities.cs`, `CHANGELOG.md`, `README.md`, and this header together.
- Validation (when on Linux without `csc.exe`): Parse embedded XAML (`<Border xmlns='...`) with `xml.etree.ElementTree`, check `{`/`}` brace balance, and regex-check for zero C# 5 syntax violations. Note clearly that Windows `csc.exe` compilation was not run.

## 2. Locked Design Rules (Two Lighting Categories)

### Category 1: Transparent Glass Controls (Shine Off the Orb)
Covers:
- Top bar (3): `BtnTestIcon` (Lightning), `BtnMin` (`-`), `BtnClose` (`X`)
- Main transport (3): `BtnPrev`, `BtnPlayPause`, `BtnNext`
- Bottom row (3): `BtnLockMode`, `BtnOpenColors`, `BtnPlaylist`
- Bottom dock tabs (3): `BtnTabPlayer` (`RGB STUDIO`), `BtnTabBattery` (`BATTERY DOCTOR`), `BtnTabSystem` (`SYSTEM`)
- Header pills: `BtnBattRefresh` (`Sync`), `BtnClosePlaylist`, `BtnCloseCurated`, `BtnCloseColors` (`Done`)
- All `CleanToggle` switches across Battery Doctor, System, and Color Studio

Rules:
- Keep these transparent glass whose rim, diagonal edge, and top-left specular lens shine reflect the live orb's raw RGB color. Do not make their interiors opaque or look like self-glowing colored lamps.
- Inactive dock tabs stay pure transparent glass (`alpha 0`). The active dock tab boosts the frosted white shine (`_tabActiveBg`, `alpha 36-58`).
- Use the original XAML `StaticResource` brushes (`LiveBtnBorder`, `LiveBtnBg`, `LiveTransportBorder`, `LiveTransportBg`, `LiveInnerRimBrush`, `LiveInnerShineBrush`) and mutate the `GradientStop`s returned by `root.FindName(...)` in place.

### Category 2: Large Rectangular Tiles & Cards (Smoky Dark Contour)
Covers: Battery Doctor cards, System cards, Color Studio cards, Preset Queue rows, Curated Patterns rows.

Rules:
- Keep the smoky dark glass core (`TileBaseBrush` / `TileOuterRimBrush`) with a visible colored edge contour glow (`avgTileMix = 0.48`, inner contour edge `Opacity = 0.58`, halo `Opacity = 0.68`).
- Leave the current (`V4_10_17`) edge/contour glow, reactive streamlines (`CurrentsCanvas`), and live orb-tinted sliders (`CurrentsSliderGrad`) untouched.
- Keep `CurrentsGlowText` as the static frosted pink/violet-to-white gradient (`#FFFFB8D2` -> `#FFE6CEFF` -> `#FFFFFFFF`) so icon glyphs stay crisp.

## 3. Do Not Undo (Hard-Won Fixes & Pitfalls)
1. Never replace XAML `Live*` brushes with `new LinearGradientBrush()` in C#. Doing so orphans the `ControlTemplate` brushes from `FindName()` stops and leaves every player button stuck on blue/indigo while the orb and sliders keep updating (fixed in `V3_10_41`).
2. Never use opaque flat `SolidColorBrush` fills on Category 1 controls. That kills the transparent glass shine (reverted in `V3_10_38`).
3. Never hue-boost Category 1 RGB to 255. Raw orb RGB keeps bright colors frosty pearl-glass and dark valleys cool neutral slate; hue-boosting dark valleys turns them rusty red/brown (reverted in `V3_10_39`).
4. Never drop Pause orb opacity below `216`. Low alpha (`36`-`148`) over warm/orange wallpaper bleeds through as amber/brown. On Pause, hold the current RGB color with `pa >= 184` (or cool slate `#384052` before first play).
5. Keep `SoftPanel` wired directly to `{DynamicResource TileBaseBrush}` / `{DynamicResource TileOuterRimBrush}` in XAML, and walk `LogicalTreeHelper` (not `VisualTreeHelper`) in `UpgradeSoftPanelsToContourGlow` so collapsed tabs do not stay milky white.
6. Keep `IsRunning`, `IsSleeping`, and `IsDimmed` `volatile`, and keep `if (!_engine.IsRunning) return;` in `OnEngineFrame` and `OnUiRenderFrame` to prevent Play/Pause races.
7. Keep top/bottom dark scrims softened (`#5A0A0D16` top, `#720A0D16` bottom `Height='68'`) so glass buttons and `VersionLabel` stay readable.

## 4. Current Verification State (`V4_10_17`)
- Embedded XAML valid (`55,590` chars), braces balanced (`852`/`852`), C# 5 checks clean (0 hits for `$"`, `?.`, `nameof`, `out var`), zero `CS0169` dead fields.
- Pending visual check on Windows: verify all Category 1 buttons smoothly track the live orb color (not stuck on blue) and that the active dock tab reads as a subtle frosted shine boost.
- Check `CHANGELOG.md` for chronological history. Note that earlier entries like `V3_10_36`-`V3_10_38` were superseded by `V3_10_39`-`V3_10_41`.