# VictusUtilities — AI Handoff (`V4_10_17`)

Read this file first before editing `VictusUtilities.cs`. It captures the exact current state, locked aesthetic rules, hard technical constraints, and known WPF pitfalls so you don't accidentally revert working fixes.

## 1. Project & Build Constraints
- **Target hardware:** Supported 1-zone HP Victus models (dynamic `Win32_ComputerSystem.Model` header; 4-zone HP OMEN 16 planned later) (`hpqBIntM` WMI 1-zone RGB + HP WMI `0x2B` Battery Doctor charge limiter)
- **Compiler:** Windows `.NET Framework 4.x` `csc.exe` via `build_exe.bat` (**C# 5 syntax ONLY** — NO `$"..."` string interpolation, NO `?.`, NO `nameof()`, NO `out var`)
- **Packaging:** Always deliver a **nested** `VictusUtilities.zip` with a single `VictusUtilities/` root folder (never flat, so extracting never spills files) containing:
  `VictusUtilities.cs`, `VictusUtilities.ico`, `build_exe.bat`, `CHANGELOG.md`, `README.md`, `HANDOFF.md`
- **Versioning:** `V<Iteration>_<Major>_<Minor>` (underscores, no dots). **`Minor` resets to `0` whenever `Major` increments** (e.g., `V4_10_17` → next major = `V4_11_0`). **`Iteration` `4`** = smoky dark contour glass (ColorOS 17 + Liquid Glass UI). Update `AppVersion` in `VictusUtilities.cs`, `CHANGELOG.md`, `README.md`, and this header together.
- **Validation (when on Linux without `csc.exe`):** Parse embedded XAML (`<Border xmlns='...`) with `xml.etree.ElementTree`, confirm `{`/`}` brace balance, and regex-check for zero C# 5 syntax violations. Be honest that Windows `csc.exe` compilation wasn't run.

## 2. Locked Design Rules (Two Lighting Categories)

### Category 1 — Transparent Glass Controls (Shine *Off* the Orb)
Covers:
- Top bar (3): `BtnTestIcon` (Lightning), `BtnMin` (`—`), `BtnClose` (`✕`)
- Main transport (3): `BtnPrev`, `BtnPlayPause`, `BtnNext`
- Bottom row (3): `BtnLockMode`, `BtnOpenColors`, `BtnPlaylist`
- Bottom dock tabs (3): `BtnTabPlayer` (`RGB STUDIO`), `BtnTabBattery` (`BATTERY DOCTOR`), `BtnTabSystem` (`SYSTEM`)
- Header pills: `BtnBattRefresh` (`Sync`), `BtnClosePlaylist`, `BtnCloseCurated`, `BtnCloseColors` (`Done`)
- All `CleanToggle` switches across `Battery Doctor`, `System`, and `Color Studio`

Rules:
- Keep them **transparent glass** whose **rim, diagonal edge, and top-left specular lens shine** reflect the live orb's raw RGB color—do **NOT** make their interiors opaque or look like self-glowing colored lamps.
- Inactive dock tabs stay pure transparent glass (`alpha 0`); the **active** dock tab simply enhances the frosted white shine (`_tabActiveBg`, `alpha 36–58`).
- Use the **exact original XAML `StaticResource` brushes** (`LiveBtnBorder`, `LiveBtnBg`, `LiveTransportBorder`, `LiveTransportBg`, `LiveInnerRimBrush`, `LiveInnerShineBrush`) and mutate the `GradientStop`s returned by `root.FindName(...)` in place.

### Category 2 — Large Rectangular Tiles & Cards (Smoky Dark Contour)
Covers: `Battery Doctor` cards, `System` cards, `Color Studio` cards, `Preset Queue` rows, `Curated Patterns` rows.

Rules:
- Keep the **smoky dark glass core** (`TileBaseBrush` / `TileOuterRimBrush`) with a visible colored **edge contour glow** (`avgTileMix = 0.48`, inner contour edge `Opacity = 0.58`, halo `Opacity = 0.68`).
- **Do NOT touch** the current (`V4_10_17`) edge/contour glow, reactive streamlines (`CurrentsCanvas`), or live orb-tinted sliders (`CurrentsSliderGrad`) — the user explicitly praised these as the best look yet.
- Keep `CurrentsGlowText` as the **static** crisp frosted pink/violet-to-white gradient (`#FFFFB8D2` → `#FFE6CEFF` → `#FFFFFFFF`) so icon glyphs stay luminous.

## 3. Do Not Undo (Hard-Won Fixes & Pitfalls)
1. **Never replace XAML `Live*` brushes with `new LinearGradientBrush()` in C#:** Doing so orphans the `ControlTemplate` brushes from `FindName()` stops and causes **every player button to get stuck on blue/indigo** while the orb and sliders keep updating (fixed in `V3_10_41`).
2. **Never use opaque flat `SolidColorBrush` fills on Category 1 controls:** That kills the transparent Liquid Glass shine (reverted in `V3_10_38`).
3. **Never hue-boost Category 1 RGB to 255:** Raw orb RGB keeps bright colors frosty pearl-glass and dark valleys cool neutral slate; hue-boosting dark valleys turns them rusty red/brown (reverted in `V3_10_39`).
4. **Never drop Pause orb opacity below `216`:** Low alpha (`36`–`148`) over warm/orange wallpaper optically bleeds through as **amber/brown**. On Pause, hold the current RGB color with `pa >= 184` (or cool slate `#384052` before first play).
5. **Keep `SoftPanel` wired directly to `{DynamicResource TileBaseBrush}` / `{DynamicResource TileOuterRimBrush}` in XAML** and walk `LogicalTreeHelper` (not `VisualTreeHelper`) in `UpgradeSoftPanelsToContourGlow` so collapsed tabs don't stay milky white.
6. **Keep `IsRunning`, `IsSleeping`, `IsDimmed` `volatile`** and keep `if (!_engine.IsRunning) return;` in `OnEngineFrame` and `OnUiRenderFrame` to prevent Play/Pause races.
7. **Keep top/bottom dark scrims softened** (`#5A0A0D16` top, `#720A0D16` bottom `Height='68'`) so glass buttons and `VersionLabel` stay readable.

## 4. Current Verification State (`V4_10_17`)
- Embedded XAML valid (`55,590` chars), braces balanced (`852`/`852`), C# 5 heuristic checks clean (0 hits for `$"`, `?.`, `nameof`, `out var`), zero `CS0169` dead fields.
- **Pending user visual check on Windows:** Verify in `V4_10_11` that all Category 1 buttons now smoothly track the live orb color (no longer stuck on blue) and that the active dock tab reads as a subtle frosted shine boost.
- Check `CHANGELOG.md` for full chronological history (note: earlier entries like `V3_10_36`–`V3_10_38` were superseded by `V3_10_39`–`V3_10_41`).
