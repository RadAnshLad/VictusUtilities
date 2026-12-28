# Changelog

All notable changes to **VictusUtilities** are documented in this file.

## Versioning

Versions follow the `V<Iteration>_<Major>_<Minor>` format:
- **Iteration (`4`):** Visual and UI architecture generation (Acrylic-style glassmorphism).
- **Major (`10`):** Feature milestones within the current iteration.
- **Minor (`17`):** Fixes, refinements, and incremental improvements (resets to `0` on each Major bump).

---

## [V4_10_17] — 2026-12-28

### Major 10 — Feature Milestones
- **Battery Doctor (`0x2B`):** Added HP WMI `0x2B` battery charge limiter with live telemetry (`%`, Watts, Voltage, Health `%`), raw EC readback, `Bypass to 100%`, configurable `Stop / Resume` thresholds (`80% / 75%` default), Shutdown/Standby modes (`Inhibit`, `Hold`, `Keep`, `Auto`), `Allow Off-Charge Below` floor (`40%`), and `Restore Auto on Exit`.
- **Project Rename:** Rebranded from `VictusRgbStudio` to `VictusUtilities` to reflect unified RGB and battery hardware management.
- **Keypress Flash Rainbow Mode:** Added a smooth `Rainbow` RGB cycle toggle for Keypress Flash.
- **OMEN Key Shortcut:** Added read-only WMI window toggle shortcut (OMEN key -> Calculator).
- **Curated Patterns Overhaul:** Grouped 8 curated presets into a single draggable/lockable slot with conditional `Curated` and `Shuffle` pills and configurable shuffle interval.
- **UI Physics & Transitions:** Added fluid spring button physics and smoother view transitions across tabs.

### Minor 17 — Fixes & Refinements
- Fixed compile errors (`List`, `AttachFluidMotionRecursive`, `UpdateLockButtonVisual`) and added 4-path crash logging.
- Fixed inline color pill alignment and updated `Rainbow` VIBGYOR pill styling.
- Fixed view-overlap regression in `SetActiveView` and removed legacy `VictusRgbStudio` cleanup code.
- Replaced `powershell.exe` / `schtasks.exe` subprocess calls with in-process Windows Task Scheduler COM (`Schedule.Service`) to eliminate console flashes.
- Fixed Preset Queue drag-to-reorder jitter by moving `DragOver`/`Drop` hit-testing onto the stationary parent `StackPanel` with visual-index gap shifting.
- Added 3-attempt retry with 15 ms backoff in `InvokeBios()` to handle transient `hpqBIntM` WMI mailbox contention.

---

## Earlier Milestones (`VictusRgbStudio` / Pre-`V4_10`)

- **RGB Studio (1-Zone WMI `0x20009`):** Implemented 18 reactive and ambient keyboard lighting modes, including Music Visualizer, Screen Ambilight, Thermal Gauge, Heartbeat, and Custom Palette Cycle.
- **Acrylic-Style Glassmorphism UI:** Built translucent frameless WPF layout with dynamic RGB-synced accent tinting, optical orb visualization, and drag-and-drop Preset Queue.
- **System & Power Controls:** Added configurable idle keyboard dimming, idle backlight sleep, tray auto-close timeout, and Windows startup task integration.
- **Build & Packaging:** Added standalone `build_exe.bat` compilation script targeting Windows' built-in `.NET Framework 4.x` (`csc.exe`) with embedded application/tray icons.
- **Scope Focus:** Standardized on supported 1-zone HP Victus WMI hardware; dropped legacy white-backlight and experimental 4-zone builds from the main branch.