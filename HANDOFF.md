# Handoff

Notes for picking up development on `VictusUtilities` (`V4_10_17`).

## What This Is
Single-file C# WPF tray utility (`VictusUtilities.cs`) compiled with Windows' built-in `.NET Framework 4.x` (`csc.exe`). Handles 1-zone keyboard RGB (WMI `0x20009`) and battery charge limiting (WMI `0x2B`) in a frameless Acrylic-style glassmorphic window. Tested on HP Victus 15-fb3185AX.

## Repo Layout
- `VictusUtilities.cs`: Everything (UI, WMI calls, tray/startup logic, 4-path crash logging).
- `VictusUtilities.ico`: Embedded app and tray icon.
- `build_exe.bat`: Compiles `VictusUtilities.exe` via `csc.exe`.
- `README.md`: User-facing docs, compatibility notes, and credits.
- `CHANGELOG.md`: Condensed dev history (pre-`V4_10_17` builds are summarized).

## Gotchas & Things Not To Break
- Shared `hpqBIntM` WMI mailbox: `InvokeBios()` retries up to 3 times with a 15 ms backoff. Do not remove this; it prevents dropped calls when another tool (like Ohman or OmenCore) polls sensors or fans at the same time.
- Battery Doctor (`0x2B`): Safe to run alongside other OGH replacements. Uses `Inhibit`, `Hold`, `Keep`, and `Auto` for shutdown/standby modes (`Inhibit` works cleanly on supported Victus boards). Keep the off-charge floor (`40%`) and Restore Auto on Exit logic intact.
- RGB Studio (`0x20009`): Any other tool touching keyboard lighting will overwrite the color table. Leave lighting off/idle elsewhere when testing.
- Windows Startup task: Uses in-process Task Scheduler COM (`Schedule.Service`). Do not swap this back to `powershell.exe` or `schtasks.exe` subprocesses or you will bring back console window flashes.
- Preset Queue drag-and-drop: Hit-testing for `DragOver` and `Drop` lives on the stationary parent `StackPanel` with visual-index gap shifting. Moving it back onto individual tiles brings back bouncing jitter.
- Legacy cleanup: Keep old `VictusRgbStudio` cleanup code out of the tree.

## Build & Release Workflow
1. Double-click or run `build_exe.bat` to generate `VictusUtilities.exe`.
2. Zip `VictusUtilities.exe`, `README.md`, and `CHANGELOG.md` into `VictusUtilities-v<version>.zip`.
3. Create the GitHub release via CLI: `gh release create v<version> .\VictusUtilities-v<version>.zip --repo RadAnshLad/VictusUtilities --title "VictusUtilities v<version>" --notes "Release notes"`

## Versioning
`V<Iteration>_<Major>_<Minor>`
- Iteration (`4`): UI rewrite.
- Major (`10`): Feature milestone.
- Minor (`17`): Fixes and tweaks (resets to `0` on a Major bump).

## What's Next
- 4-Zone RGB support: Needs a separate build/profile for 4-zone HP OMEN 16 keyboards.
- Compatibility tracking: Log `hpqBIntM` `0x2B` results from other HP Victus/OMEN models as users open issues or PRs.