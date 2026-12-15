# MooseNet: gated Wallpaper Engine start (replaces the HKCU Run entry, 2026-12-10).
# Starts WE only when overnight mode is off AND it is outside quiet hours (23:00-08:00 local). Waits otherwise; checks every 60 s.
$exe = 'H:\SteamLibrary\steamapps\common\wallpaper_engine\wallpaper64.exe'
$state = 'B:\MooseNet\node\ops\control\tray-state.ini'
$log = 'B:\MooseNet\node\ops\logs\wallpaper-gate.log'
function L($m) { "$(Get-Date -Format o) $m" | Add-Content $log }
L "gate start pid=$PID"
while ($true) {
  if (Get-Process wallpaper64,wallpaper32 -EA SilentlyContinue) { L 'already running; exit'; break }
  $h = (Get-Date).Hour; $quiet = ($h -ge 23 -or $h -lt 8)
  $on = $false; try { $on = [bool](Select-String -Path $state -Pattern '^overnight=1' -Quiet) } catch {}
  if (-not $quiet -and -not $on) { Start-Process $exe -ArgumentList '-silent'; L 'started Wallpaper Engine'; break }
  Start-Sleep 60
}
