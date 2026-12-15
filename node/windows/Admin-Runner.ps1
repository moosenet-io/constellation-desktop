# MooseNet TEMPORARY admin runner (operator-started 2026-12-09 21:20 PT). Runs .ps1 files dropped in node\ops\admin-inbox,
# one at a time, elevated, logging to node\ops\admin-logs. Close this window to stop; it also exits on its own after 24 hours (operator 2026-12-15 09:36 PT: was 3 h, which ended before overnight work).
$ErrorActionPreference = 'Continue'
$root = 'B:\MooseNet\node\ops'; $in = "$root\admin-inbox"; $done = "$root\admin-done"; $logs = "$root\admin-logs"
$host.UI.RawUI.WindowTitle = 'MooseNet ADMIN runner - close this window to stop'
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { Write-Host 'Not elevated. Right-click PowerShell > Run as administrator, then run this again.' -ForegroundColor Red; Read-Host 'Enter to close'; exit 1 }
$end = (Get-Date).AddHours(24)
"$(Get-Date -Format o) START elevated runner pid=$PID until $end" | Out-File -Append "$logs\admin-runner.log"
Write-Host "Elevated runner active until $($end.ToString('HH:mm')). Close this window to stop." -ForegroundColor Yellow
while ((Get-Date) -lt $end) {
  foreach ($f in Get-ChildItem $in -Filter *.ps1 -ErrorAction SilentlyContinue | Sort-Object Name) {
    $name = $f.Name; $sha = (Get-FileHash $f.FullName -Algorithm SHA256).Hash
    "$(Get-Date -Format o) RUN $name sha=$sha" | Out-File -Append "$logs\admin-runner.log"; Write-Host "RUN $name"
    Move-Item $f.FullName "$done\$name" -Force
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$done\$name" *> "$logs\$name.log"
    "$(Get-Date -Format o) DONE $name rc=$LASTEXITCODE" | Out-File -Append "$logs\admin-runner.log"; Write-Host "DONE $name rc=$LASTEXITCODE"
  }
  Start-Sleep 2
}
"$(Get-Date -Format o) STOP (24h limit)" | Out-File -Append "$logs\admin-runner.log"
