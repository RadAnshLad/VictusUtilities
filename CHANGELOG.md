# Changelog

All notable changes to **VictusUtilities** are documented here.

## Version Format

`V<Iteration>_<Major>_<Minor>`
- **Iteration (`4`):** UI architecture & visual generation (Acrylic-style glassmorphism).
- **Major (`10`):** Feature milestones within the current iteration.
- **Minor (`17`):** Fixes, refinements, and incremental improvements (resets to `0` on each Major bump).

---

## [V4_10_17] — 2026-12-28

### Major 10 — Feature Milestones

| # | Area | Summary |
|---|---|---|
| 1 | **Battery Doctor (`0x2B`)** | Added HP WMI `0x2B` charge limiter, live telemetry (`%`, W, V, Health `%`), raw EC readback, `Bypass to 100%`, `Stop / Resume` thresholds (`80% / 75%`), Shutdown/Standby modes (`Inhibit`, `Hold`, `Keep`, `Auto`), `Allow Off-Charge Below` floor (`40%`), and `Restore Auto on Exit`. |
| 2 | **Rebrand** | Renamed project and executable from `VictusRgbStudio` to `VictusUtilities` to reflect unified RGB and battery controls. |
| 3 | **Keypress Flash** | Added smooth `Rainbow` RGB cycle toggle. |
| 4 | **Shortcuts** | Added OMEN key → Calculator read-only WMI window toggle shortcut. |
| 5 | **Curated Patterns** | Grouped 8 curated presets into 1 draggable/lockable slot with conditional `Curated` & `Shuffle` pills and configurable shuffle interval. |
| 6 | **UI Motion** | Added fluid spring button physics and smoother tab/view transitions. |

### Minor 17 — Fixes & Refinements

| # | Area | Fix / Improvement |
|---|---|---|
| 1 | **Stability** | Resolved compile errors (`List`, `AttachFluidMotionRecursive`, `UpdateLockButtonVisual`) and added 4-path crash logging. |
| 2 | **UI Polish** | Fixed inline color pill alignment and updated `Rainbow` VIBGYOR pill styling. |
| 3 | **Navigation** | Fixed view-overlap regression in `SetActiveView` and removed legacy `VictusRgbStudio` cleanup code. |
| 4 | **Startup Task** | Replaced `powershell.exe` / `schtasks.exe` subprocess calls with in-process Windows Task Scheduler COM (`Schedule.Service`) to eliminate console flashes. |
| 5 | **Preset Queue** | Fixed drag-to-reorder jitter by moving `DragOver`/`Drop` hit-testing onto the stationary parent `StackPanel` with visual-index gap shifting. |
| 6 | **WMI Reliability** | Added 3-attempt retry with 15 ms backoff in `InvokeBios()` for transient `hpqBIntM` mailbox contention. |

---

## Earlier Milestones (Pre-`V4_10`)

| Area | Summary |
|---|---|
| **RGB Studio (`0x20009`)** | Implemented 18 reactive and ambient 1-zone keyboard lighting modes (Music Visualizer, Screen Ambilight, Thermal Gauge, Heartbeat, Custom Palette Cycle, etc.). |
| **UI Architecture** | Built frameless translucent WPF UI (Acrylic-style glassmorphism) with dynamic RGB-synced accent tinting, optical orb visualization, and drag-and-drop Preset Queue. |
| **System & Power** | Added configurable idle keyboard dimming, idle backlight sleep, tray auto-close timeout, and Windows startup task integration. |
| **Build & Packaging** | Added standalone `build_exe.bat` targeting built-in `.NET Framework 4.x` (`csc.exe`) with embedded app and tray icons. |
| **Scope Focus** | Standardized on supported 1-zone HP Victus WMI hardware; dropped legacy white-backlight and experimental 4-zone variants from `main`. |