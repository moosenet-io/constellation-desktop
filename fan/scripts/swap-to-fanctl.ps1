# operator approved 2026-12-06 00:44 PT: "approved to build the fan app and swap over".
# ELEVATED. Retires Argus fan control (stop + disable autostart, nothing uninstalled), installs + starts the MooseNetFan service.
# Undo: B:\MooseNet\fan\scripts\restore-argus.ps1
$ErrorActionPreference = 'Continue'
$log = 'B:\MooseNet\fan\logs\swap.log'
function L($m) { "$(Get-Date -Format o) $m" | Add-Content $log }
L '== swap start'
# 1. Archive Argus autostart (HKCU Run) so it can be restored.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; $arch = 'HKCU:\Software\MooseNet\DisabledRun'
$val = (Get-ItemProperty $run -Name 'Argus Monitor' -ErrorAction SilentlyContinue).'Argus Monitor'
if ($val) { New-Item $arch -Force | Out-Null; Set-ItemProperty $arch -Name 'Argus Monitor' -Value $val; Remove-ItemProperty $run -Name 'Argus Monitor'; L "Argus autostart archived: $val" }
# 2. Stop the read-only FanMon capture (needs exclusive chip access).
New-Item 'B:\MooseNet\fan\logs\STOP' -ItemType File -Force | Out-Null; Start-Sleep 3; Remove-Item 'B:\MooseNet\fan\logs\STOP' -ErrorAction SilentlyContinue
# 3. Stop Argus (by PID) and its control service.
Get-Process ArgusMonitorGadget,ArgusMonitor -ErrorAction SilentlyContinue | ForEach-Object { L "stop $($_.Name) pid=$($_.Id)"; Stop-Process -Id $_.Id -Force }
Stop-Service ArgusControlService -ErrorAction SilentlyContinue; L "ArgusControlService: $((Get-Service ArgusControlService -ErrorAction SilentlyContinue).Status)"
Start-Sleep 3
# 4. Install MooseNetFan service (auto start, restart on failure).
$exe = 'B:\MooseNet\fan\bin\FanCtl.exe'
if (-not (Get-Service MooseNetFan -ErrorAction SilentlyContinue)) {
  New-Service -Name MooseNetFan -BinaryPathName "`"$exe`"" -DisplayName 'MooseNet Fan Control' -Description 'Water-temperature fan and pump control (MooseNet). Releases fans to BIOS control when stopped.' -StartupType Automatic | Out-Null
  & sc.exe failure MooseNetFan reset= 3600 actions= restart/5000/restart/5000/restart/30000 | Out-Null
  L 'service MooseNetFan created'
}
Start-Service MooseNetFan; Start-Sleep 8
L "MooseNetFan: $((Get-Service MooseNetFan).Status)"
L '== swap done'
