# VictusUtilities (`V4_10_17`)

A unified, tray-first **supported 1-zone HP Victus models** companion combining **RGB Studio** (18 WMI keyboard lighting modes) and **Battery Doctor** (HP WMI `0x2B` battery charge limiter) with a **Liquid Glass** optical UI.

## Version (`V4_10_17`)
See [`CHANGELOG.md`](CHANGELOG.md) for the full chronological changelog across both dev accounts and the `V<Iteration>_<Major>_<Minor>` versioning guide.

### Version Format: `V<Iteration>_<Major>_<Minor>`
- **Iteration `4`:** Visual/UI revision 4 (smoky dark contour glass mixing ColorOS 17 notification aesthetic + Liquid Glass UI)
- **Major `10`:** (`4` Nov 23 UI/lensing/resizing features + `5` Dec 25–26 features listed below)
  1. Battery Doctor (HP WMI `0x2B` charge limiter, telemetry, bypass/thresholds, Off-mode) & rename to `VictusUtilities`
  2. Keypress Flash Smooth `Rainbow` RGB cycle toggle
  3. OMEN key → Calculator read-only WMI window toggle shortcut
  4. Curated Patterns overhaul (8 presets grouped into 1 draggable/lockable slot + conditional `Curated` & `Shuffle` pills + shuffle interval)
  5. Fluid spring button physics & smooth view transitions
- **Minor `17` (resets to `0` on every Major bump; 47 lifetime):** (`20` Nov 23 fixes/optimizations + `8` Nov 24–Dec 28 fixes listed below)
  1. Compile fixes (`List<T>`, `AttachFluidMotionRecursive`, `UpdateLockButtonVisual`) & 4-path crash logging
  2. Inline color pills alignment & `Rainbow` VIBGYOR pill styling
  3. View-overlap fix (`SetActiveView`) & removal of legacy `VictusRgbStudio` cleanup code
  4. Replaced `powershell.exe` / `schtasks.exe` subprocess calls with in-process Windows Task Scheduler COM (`Schedule.Service`)
  5. Fixed Preset Queue drag-to-reorder bouncing tile jitter (moved `DragOver`/`Drop` hit-testing onto the stationary parent `StackPanel` with visual-index gap shifting)

## What's Included
- **RGB STUDIO tab:** Full RGB player view (`148×148` Snell's-law optical orb, `CurrentsCanvas` streamlines, 18 modes, drag-and-drop Preset Queue, lock startup mode, and quick Palette button to open **Color Studio**).
- **BATTERY DOCTOR tab:** Live `%`, Watts, Voltage, Health `%`, raw EC `0x2B` readback, `Enable Charge Limiter`, `Bypass to 100%`, `Stop / Resume` thresholds (default `80% / 75%`), Shutdown/Standby mode pills (`Inhibit` recommended on supported Victus boards), `Allow Off-Charge Below` floor (`40%`), `Restore Auto on Exit`, and manual WMI `0x2B` diagnostics.
- **SYSTEM tab:** Original RGB power/idle controls, **`VictusUtilities`** Windows Startup task toggle (Task Scheduler COM, zero console flashes), and version footer (`V4_10_17`).

## Build & Run
1. Extract `VictusUtilities.zip` into its own folder.
2. Double-click `build_exe.bat` (compiles `VictusUtilities.exe` with Windows' built-in `.NET Framework 4.x` `csc.exe`).
3. Press **`L`** to launch (automatically requests Admin for `hpqBIntM` WMI access).

## Compatibility with OMEN Gaming Hub Replacements

* **Battery Doctor (`0x2B`):** Safe to run alongside lightweight OGH replacements (e.g., Ohman, OmenCore, etc.) — VictusUtilities only handles battery charge limiting here.
* **Fans / Modes / Power / MUX:** Untouched by VictusUtilities — those registers stay 100% under your main fan/power control tool.
* **RGB Studio (`0x20009`):** If your other utility also controls keyboard lighting, leave its lighting disabled/idle while using RGB Studio so they don't overwrite each other.
* **Shared `hpqBIntM` mailbox:** `InvokeBios()` includes an automatic 3-attempt retry with a 15 ms backoff for transient mailbox contention when another tool polls sensors or fans at the same instant.
## Roadmap
- **4-Zone RGB Support (Planned):** Separate build/profile for 4-zone HP OMEN 16 keyboards.
