# VictusUtilities (`V4_10_17`)

A unified, tray-first companion for **supported 1-zone HP Victus models** combining **RGB Studio** (18 WMI keyboard lighting modes) and **Battery Doctor** (HP WMI `0x2B` battery charge limiter) in an **Acrylic-style glassmorphism UI** with dynamic RGB-synced accent tinting.

## What's Included

- **RGB STUDIO tab:** Full RGB player view (`148×148` optical orb, `CurrentsCanvas` streamlines, 18 modes, drag-and-drop Preset Queue, lock startup mode, and quick Palette button to open **Color Studio**).
- **BATTERY DOCTOR tab:** Live `%`, Watts, Voltage, Health `%`, raw EC `0x2B` readback, `Enable Charge Limiter`, `Bypass to 100%`, `Stop / Resume` thresholds (default `80% / 75%`), Shutdown/Standby mode pills (`Inhibit` recommended on supported Victus boards), `Allow Off-Charge Below` floor (`40%`), `Restore Auto on Exit`, and manual WMI `0x2B` diagnostics.
- **SYSTEM tab:** Original RGB power/idle controls, **VictusUtilities** Windows Startup task toggle (Task Scheduler COM, zero console flashes), and version footer (`V4_10_17`).

## Build & Run

1. Extract `VictusUtilities.zip` into its own folder.
2. Double-click `build_exe.bat` (compiles `VictusUtilities.exe` with Windows' built-in `.NET Framework 4.x` `csc.exe`).
3. Press **L** to launch (automatically requests Admin for `hpqBIntM` WMI access).

## Compatibility with OMEN Gaming Hub Replacements

- **Battery Doctor (`0x2B`):** Safe to run alongside lightweight OGH replacements (e.g., Ohman, OmenCore, etc.) — VictusUtilities only handles battery charge limiting here.
- **Fans / Modes / Power / MUX:** Untouched by VictusUtilities — those registers stay 100% under your main fan/power control tool.
- **RGB Studio (`0x20009`):** If your other utility also controls keyboard lighting, leave its lighting disabled/idle while using RGB Studio so they don't overwrite each other.
- **Shared `hpqBIntM` mailbox:** `InvokeBios()` includes an automatic 3-attempt retry with a 15 ms backoff for transient mailbox contention when another tool polls sensors or fans at the same instant.

## Roadmap

- **4-Zone RGB Support (Planned):** Separate build/profile for 4-zone HP OMEN 16 keyboards.

## Requirements

- **OS:** Windows 10 / 11 (64-bit)
- **Runtime:** Built-in .NET Framework 4.x (`csc.exe` is already included with Windows to compile from source via `build_exe.bat`)
- **Permissions:** Administrator privileges (required for direct `hpqBIntM` WMI BIOS calls)
- **Hardware:** HP Victus laptops (tested on Victus 15-fb3185AX)

## Disclaimer

This is an unofficial, community-built utility and is **not affiliated with, endorsed by, or supported by HP Inc.** It communicates directly with the laptop's BIOS WMI interface (`hpqBIntM`). Use it at your own risk.

## Contributing & Issues

Found a bug or want to report compatibility on another HP Victus/OMEN model? Open an [Issue](https://github.com/RadAnshLad/VictusUtilities/issues) or submit a Pull Request.

## Credits & Inspirations

- **[kralonur/hp-charge-limit-rs](https://github.com/kralonur/hp-charge-limit-rs)** — Direct inspiration for Battery Doctor and implementing HP firmware battery charge limiting (originally discovered via `r/HPVictus`).
- **[P4R1H/ohman](https://github.com/P4R1H/ohman)** — Inspiration for lightweight, bloat-free HP Victus hardware control and coexistence testing around shared `hpqBIntM` WMI calls.
- **[OmenCore](https://github.com/theantipopau/omencore)** — Reference for HP OMEN/Victus community tooling and OMEN Gaming Hub replacement workflows.
- **HP WMI (`hpqBIntM`) Research Community** — Open documentation and reverse-engineering efforts around BIOS WMI interfaces (`0x2B` battery charge limit, `0x20009` keyboard RGB lighting).
- **AI-Assisted Development** — Parts of the UI polish, WMI retry logic, documentation, and repo cleanup were developed with assistance from Gemini.

## Changelog (`V4_10_17`)

See [CHANGELOG.md](CHANGELOG.md) for the full chronological history.

### Major `10` — Current Iteration Highlights

1. Battery Doctor (HP WMI `0x2B` charge limiter, telemetry, bypass/thresholds, Off-mode) & rename to `VictusUtilities`
2. Keypress Flash Smooth `Rainbow` RGB cycle toggle
3. OMEN key → Calculator read-only WMI window toggle shortcut
4. Curated Patterns overhaul (8 presets grouped into 1 draggable/lockable slot + conditional `Curated` & `Shuffle` pills + shuffle interval)
5. Fluid spring button physics & smooth view transitions

### Minor `17` — Checklist

- [x] Compile fixes (`List`, `AttachFluidMotionRecursive`, `UpdateLockButtonVisual`) & 4-path crash logging
- [x] Inline color pills alignment & `Rainbow` VIBGYOR pill styling
- [x] View-overlap fix (`SetActiveView`) & removal of legacy `VictusRgbStudio` cleanup code
- [x] Replaced `powershell.exe` / `schtasks.exe` subprocess calls with in-process Windows Task Scheduler COM (`Schedule.Service`)
- [x] Fixed Preset Queue drag-to-reorder bouncing tile jitter (moved `DragOver`/`Drop` hit-testing onto the stationary parent `StackPanel` with visual-index gap shifting)

## License

Released under the [MIT License](LICENSE).