# Handoff

Quick notes for picking up `VictusUtilities` (`V4_10_17`).

## Overview
- Single-file C# WPF tray app (`VictusUtilities.cs`) compiled with Windows' built-in `.NET Framework 4.x` (`csc.exe`).
- Combines RGB Studio (18 1-zone WMI `0x20009` lighting modes) and Battery Doctor (HP WMI `0x2B` charge limiter) in a frameless Acrylic-style glassmorphic window with RGB-synced accent tinting.
- Tested on HP Victus 15-fb3185AX (1-zone RGB, `hpqBIntM` WMI interface).

## Files
- `VictusUtilities.cs`: UI, WMI calls, tray/startup logic, and 4-path crash logging.
- `VictusUtilities.ico`: Embedded app and tray icon.
- `build_exe.bat`: Build script using `csc.exe`.
- `CHANGELOG.md`: Dev history (pre-`V4_10_17` builds are summarized).
- `README.md`: Overview, compatibility notes, and credits.

## Implementation Notes
- WMI `hpqBIntM` mailbox: `InvokeBios()` retries up to 3 times with a 15 ms backoff to avoid contention when another tool (like Ohman or OmenCore) polls sensors or fans at the same time.
- Battery Doctor (`0x2B`): Safe to run alongside other OGH replacements. Uses `Inhibit` / `Hold` / `Keep` / `Auto` for shutdown/standby modes (`Inhibit` is recommended on supported Victus boards), with an off-charge floor (`40%`) and Restore Auto on Exit.
- RGB Studio (`0x20009`): Leave lighting disabled/idle in any other HP control tool so they do not overwrite the color table.
- Windows Startup: Uses in-process Task Scheduler COM (`Schedule.Service`) instead of `powershell.exe` or `schtasks.exe` subprocesses so no console window flashes.
- Preset Queue drag-and-drop: `DragOver`/`Drop` hit-testing lives on the stationary parent `StackPanel` with visual-index gap shifting to stop tile jitter.

## Build & Release
1. Run `build_exe.bat` to produce `VictusUtilities.exe`.
2. Zip `VictusUtilities.exe`, `README.md`, and `CHANGELOG.md` as `VictusUtilities-v<version>.zip`.
3. Publish via GitHub CLI:
   ```powershell
   gh release create v<version> .\VictusUtilities-v<version>.zip --repo RadAnshLad/VictusUtilities --title "VictusUtilities v<version>" --notes "Release notes here"




$repo = "RadAnshLad/VictusUtilities"

$handoff = @'
# Handoff

Quick notes for picking up `VictusUtilities` (`V4_10_17`).

## Overview
- Single-file C# WPF tray app (`VictusUtilities.cs`) compiled with Windows' built-in `.NET Framework 4.x` (`csc.exe`).
- Combines RGB Studio (18 1-zone WMI `0x20009` lighting modes) and Battery Doctor (HP WMI `0x2B` charge limiter) in a frameless Acrylic-style glassmorphic window with RGB-synced accent tinting.
- Tested on HP Victus 15-fb3185AX (1-zone RGB, `hpqBIntM` WMI interface).

## Files
- `VictusUtilities.cs`: UI, WMI calls, tray/startup logic, and 4-path crash logging.
- `VictusUtilities.ico`: Embedded app and tray icon.
- `build_exe.bat`: Build script using `csc.exe`.
- `CHANGELOG.md`: Dev history (pre-`V4_10_17` builds are summarized).
- `README.md`: Overview, compatibility notes, and credits.

## Implementation Notes
- WMI `hpqBIntM` mailbox: `InvokeBios()` retries up to 3 times with a 15 ms backoff to avoid contention when another tool (like Ohman or OmenCore) polls sensors or fans at the same time.
- Battery Doctor (`0x2B`): Safe to run alongside other OGH replacements. Uses `Inhibit` / `Hold` / `Keep` / `Auto` for shutdown/standby modes (`Inhibit` is recommended on supported Victus boards), with an off-charge floor (`40%`) and Restore Auto on Exit.
- RGB Studio (`0x20009`): Leave lighting disabled/idle in any other HP control tool so they do not overwrite the color table.
- Windows Startup: Uses in-process Task Scheduler COM (`Schedule.Service`) instead of `powershell.exe` or `schtasks.exe` subprocesses so no console window flashes.
- Preset Queue drag-and-drop: `DragOver`/`Drop` hit-testing lives on the stationary parent `StackPanel` with visual-index gap shifting to stop tile jitter.

## Build & Release
1. Run `build_exe.bat` to produce `VictusUtilities.exe`.
2. Zip `VictusUtilities.exe`, `README.md`, and `CHANGELOG.md` as `VictusUtilities-v<version>.zip`.
3. Publish via GitHub CLI:
   `gh release create v<version> .\VictusUtilities-v<version>.zip --repo RadAnshLad/VictusUtilities --title "VictusUtilities v<version>" --notes "Release notes here"`

## Versioning
`V<Iteration>_<Major>_<Minor>`
- Iteration (`4`): UI rewrite.
- Major (`10`): Feature milestone.
- Minor (`17`): Fixes/tweaks (resets to `0` on a Major bump).

## Open / Planned
- 4-Zone RGB Support: Separate build/profile for 4-zone HP OMEN 16 keyboards.
- Broader model testing: Track `hpqBIntM` `0x2B` compatibility reports from other HP Victus/OMEN models via Issues/PRs.