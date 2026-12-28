# Changelog

All notable changes to **VictusUtilities** are documented here.

## Version Format

`V<Iteration>_<Major>_<Minor>`
- **Iteration (`4`):** UI architecture & visual generation (Acrylic-style glassmorphism).
- **Major (`10`):** Feature milestones within the current iteration.
- **Minor (`17`):** Fixes, refinements, and incremental improvements (resets to `0` on each Major bump).

> **Note:** Earlier build history prior to the initial public release (`V4_10_17`) was tracked locally across rapid prototypes. Granular per-version logs for earlier Major/Minor bumps are summarized rather than itemized individually.

---

## [V4_10_17] — 2026-12-28

### Major 10 — Feature Milestones
*Entries `1–4` cover earlier unarchived UI/resizing milestones; entries `5–10` represent the finalized `V4_10` public release.*

| # | Area | Summary |
|---|---|---|
| 1–4 | **UI & Lensing (Pre-public)** | Earlier unarchived layout, resizing, optical lensing, and accent-tinting iterations prior to public versioning. |
| 5 | **Battery Doctor (`0x2B`)** | Added HP WMI `0x2B` charge limiter, live telemetry (`%`, W, V, Health `%`), raw EC readback, `Bypass to 100%`, `Stop / Resume` thresholds (`80% / 75%`), Shutdown/Standby modes (`Inhibit`, `Hold`, `Keep`, `Auto`), `Allow Off-Charge Below` floor (`40%`), and `Restore Auto on Exit`. |
| 6 | **Rebrand** | Renamed project and executable from `VictusRgbStudio` to `VictusUtilities` to reflect unified RGB and battery controls. |
| 7 | **Keypress Flash** | Added smooth `Rainbow` RGB cycle toggle. |
| 8 | **Shortcuts** | Added OMEN key → Calculator read-only WMI window toggle shortcut. |
| 9 | **Curated Patterns** | Grouped 8 curated presets into 1 draggable/lockable slot with conditional `Curated` & `Shuffle` pills and configurable shuffle interval. |
| 10 | **UI Motion** | Added fluid spring button physics and smoother tab/view transitions. |

### Minor 17 — Fixes & Refinements
*Entries `1–11` cover earlier incremental local tweaks; entries `12–17` are the finalized fixes shipped in `V4_10_17`.*

| # | Area | Fix / Improvement |
|---|---|---|
| 1–11 | **Incremental Fixes (Pre-public)** | Earlier unarchived tweaks, UI spacing adjustments, and stability patches prior to public release. |
| 12 | **Stability** | Resolved compile errors (`List`, `AttachFluidMotionRecursive`, `UpdateLockButtonVisual`) and added 4-path crash logging. |
| 13 | **UI Polish** | Fixed inline color pill alignment and updated `Rainbow` VIBGYOR pill styling. |
| 14 | **Navigation** | Fixed view-overlap regression in `SetActiveView` and removed legacy `VictusRgbStudio` cleanup code. |
| 15 | **Startup Task** | Replaced `powershell.exe` / `schtasks.exe` subprocess calls with in-process Windows Task Scheduler COM (`Schedule.Service`) to eliminate console flashes. |
| 16 | **Preset Queue** | Fixed drag-to-reorder jitter by moving `DragOver`/`Drop` hit-testing onto the stationary parent `StackPanel` with visual-index gap shifting. |
| 17 | **WMI Reliability** | Added 3-attempt retry with 15 ms backoff in `InvokeBios()` for transient `hpqBIntM` mailbox contention. |

---

## Earlier Milestones (Pre-`V4_10`)

| Area | Summary |
|---|---|
| **RGB Studio (`0x20009`)** | Implemented 18 reactive and ambient 1-zone keyboard lighting modes (Music Visualizer, Screen Ambilight, Thermal Gauge, Heartbeat, Custom Palette Cycle, etc.). |
| **UI Architecture** | Built frameless translucent WPF UI (Acrylic-style glassmorphism) with dynamic RGB-synced accent tinting, optical orb visualization, and drag-and-drop Preset Queue. |
| **System & Power** | Added configurable idle keyboard dimming, idle backlight sleep, tray auto-close timeout, and Windows startup task integration. |
| **Build & Packaging** | Added standalone `build_exe.bat` targeting built-in `.NET Framework 4.x` (`csc.exe`) with embedded app and tray icons. |
| **Scope Focus** | Standardized on supported 1-zone HP Victus WMI hardware; dropped legacy white-backlight and experimental 4-zone variants from `main`. |