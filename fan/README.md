# MooseNet Fan (Windows)

Water-temperature fan and pump control for a custom loop, built for a board with no coolant sensor: the water
temperature is estimated from a GPU with a welded water block (water ~= GPU core - K x GPU watts, smoothed).

- `FanCtl` - Windows service `MooseNetFan`. Reads sensors and drives the Super I/O fan headers through
  LibreHardwareMonitorLib 0.9.6 + the PawnIO driver. Radiator curve on water temperature, pre-ramp on sustained
  CPU+GPU watts, CPU-temperature demand only near its limit, two-level pump with long holds, case fans that change
  state rarely, per-app profiles, overrides (quiet / max / manual). Safety: GPU/CPU/water limits or any sensor loss
  -> everything 100%; on stop -> every channel back to BIOS control.
- `FanApp` - dashboard, graphs (10 min .. 24 h), overrides, profiles, settings with curve preview, and an
  always-on-top floating widget (`FanApp.exe --widget`: drag, opacity, lock).
- `FanMon` - read-only sensor logger used for discovery.
- The Constellation Desktop tray shows the fan line in its tooltip and has a Fans menu.

Build (in-box .NET Framework compiler, no SDK): see `scripts/build.ps1`. Runtime layout: `<root>\bin`,
`<root>\config` (fanctl.ini, profiles.ini), `<root>\state`, `<root>\logs`, `<root>\assets`.
Channel map and limits in `config/fanctl.example.ini` are for one specific PC; adjust before use.
