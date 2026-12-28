# Changelog

## Versioning
`V<Iteration>_<Major>_<Minor>`
- Iteration (`4`): UI rewrite (Acrylic-style glassmorphism).
- Major (`10`): Feature milestones in this iteration.
- Minor (`17`): Bug fixes and small tweaks (resets to `0` on a Major bump).

Builds before `V4_10_17` were local prototypes, so only the main milestones are summarized below instead of listing every commit.

---

## V4_10_17 (2026-12-28)

### Major 10
| # | What changed |
|---|---|
| 1-4 | Early local UI/layout, resizing, and accent-tinting passes (not logged individually). |
| 5 | Battery Doctor (`0x2B`): HP WMI charge limiter, live `%` / W / V / Health readouts, raw EC readback, bypass to 100%, Stop/Resume thresholds (`80% / 75%`), Shutdown/Standby modes (`Inhibit`, `Hold`, `Keep`, `Auto`), off-charge floor (`40%`), and Restore Auto on exit. |
| 6 | Renamed project and exe from `VictusRgbStudio` to `VictusUtilities`. |
| 7 | Added smooth `Rainbow` cycle toggle for Keypress Flash. |
| 8 | Added OMEN key to Calculator window toggle shortcut (read-only WMI). |
| 9 | Grouped 8 curated presets into one draggable/lockable slot with `Curated` / `Shuffle` pills and shuffle interval. |
| 10 | Added spring button physics and smoother tab transitions. |

### Minor 17
| # | Fix / Tweak |
|---|---|
| 1-11 | Early local tweaks, spacing fixes, and small patches (not logged individually). |
| 12 | Fixed compile errors (`List`, `AttachFluidMotionRecursive`, `UpdateLockButtonVisual`) and added 4-path crash logging. |
| 13 | Fixed inline color pill alignment and `Rainbow` VIBGYOR pill styling. |
| 14 | Fixed view overlap in `SetActiveView` and removed old `VictusRgbStudio` cleanup code. |
| 15 | Switched startup task toggle from `powershell.exe`/`schtasks.exe` subprocesses to in-process Task Scheduler COM (`Schedule.Service`) so no console window flashes. |
| 16 | Fixed Preset Queue drag-to-reorder jitter by moving `DragOver`/`Drop` hit-testing to the parent `StackPanel`. |
| 17 | Added 3 retries (15 ms backoff) in `InvokeBios()` to handle `hpqBIntM` mailbox contention. |

---

## Earlier (Pre-`V4_10`)
- RGB Studio (`0x20009`): 18 1-zone keyboard lighting modes (Music Visualizer, Screen Ambilight, Thermal Gauge, Heartbeat, Custom Palette Cycle, etc.).
- UI: Frameless translucent WPF window with live RGB-synced accent tinting, orb visualizer, and drag-and-drop Preset Queue.
- System / Power: Idle keyboard dimming, backlight sleep delay, tray auto-close timeout, and Windows startup task support.
- Build: `build_exe.bat` compiling straight with Windows' built-in `.NET Framework 4.x` (`csc.exe`) and embedded icons.
- Scope: Focused on supported 1-zone HP Victus WMI boards; dropped legacy white-backlight and experimental 4-zone builds.