# Swap every *.new.exe in, restarting our engines (never the tray). Same-user processes only.
# The Tartarus engine is only restarted when its own sources changed: each stop can leave a process stuck in a USB read
# inside Razer's leftover filter driver (unkillable until reboot), so we avoid needless restarts.
param([string]$Root = 'B:\MooseNet\fan')
$bin = "$Root\bin"
$inputChanged = $false
if (Test-Path "$bin\MooseNetInput.new.exe") {
  $exe = Get-Item "$bin\MooseNetInput.exe" -ErrorAction SilentlyContinue
  $src = Get-ChildItem "$Root\src\PadEngine.cs", "$Root\src\PadHook.cs" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
  $inputChanged = (-not $exe) -or ($src.LastWriteTime -gt $exe.LastWriteTime)
  if (-not $inputChanged) { Remove-Item "$bin\MooseNetInput.new.exe" -Force }
}
Add-Content "$Root\state\light.txt" "quit=1"; New-Item -ItemType File -Force "$Root\state\deck-quit" | Out-Null
if ($inputChanged) { New-Item -ItemType File -Force "$Root\state\pad-quit" | Out-Null }
$names = @('MooseNetLight', 'MooseNetDeckHost', 'MooseNetDeck'); if ($inputChanged) { $names += 'MooseNetInput' }
for ($i = 0; $i -lt 10; $i++) { Start-Sleep 1; if (@(Get-Process $names -ErrorAction SilentlyContinue | Where-Object { $_.Threads.Count -gt 1 }).Count -eq 0) { break } }
Get-Process $names -ErrorAction SilentlyContinue | Where-Object { $_.Threads.Count -gt 1 } | ForEach-Object { try { Stop-Process -Id $_.Id -Force -ErrorAction Stop } catch { "cannot stop $($_.Name) $($_.Id)" } }
Get-CimInstance Win32_Process -Filter "Name='FanApp.exe'" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep 1
(Get-Content "$Root\state\light.txt") | Where-Object { $_ -notmatch '^quit=' } | Set-Content "$Root\state\light.txt"
Remove-Item "$Root\state\pad-quit", "$Root\state\deck-quit" -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$bin\locked-old" | Out-Null
foreach ($f in Get-ChildItem $bin -Filter *.new.exe) {
  $n = $f.Name -replace '\.new\.exe$', ''
  try { if (Test-Path "$bin\$n.exe") { Copy-Item "$bin\$n.exe" "$bin\$n.prev.exe" -Force -ErrorAction SilentlyContinue }; Move-Item $f.FullName "$bin\$n.exe" -Force -ErrorAction Stop; "swapped $n" }
  catch { Move-Item "$bin\$n.exe" "$bin\locked-old\$n-$(Get-Date -Format HHmmss).exe" -Force; Move-Item $f.FullName "$bin\$n.exe" -Force; "swapped $n (old image was locked; moved aside)" }
}
# 2026-12-08 safety net (operator-approved): a failed swap once left MooseNetLight.exe missing, so no lighting and no Stream Deck after reboot. Never leave an engine without its exe.
foreach ($n in @('MooseNetLight','MooseNetDeckHost','MooseNetDeck','MooseNetInput','FanApp')) { if (-not (Test-Path "$bin\$n.exe") -and (Test-Path "$bin\$n.prev.exe")) { Copy-Item "$bin\$n.prev.exe" "$bin\$n.exe" -Force; "RESTORED $n.exe from .prev (swap left it missing)" } }
Start-Process "$bin\MooseNetLight.exe"; if ($inputChanged -or -not (Get-Process MooseNetInput -ErrorAction SilentlyContinue | Where-Object { $_.Threads.Count -gt 1 })) { Start-Process "$bin\MooseNetInput.exe" }
# operator 15:59 PT: legacy widget disabled (the Core replaces it)  Start-Process "$bin\FanApp.exe" -ArgumentList '--widget'
Start-Sleep 8
Get-Process MooseNetLight, MooseNetInput, MooseNetDeckHost, FanApp -ErrorAction SilentlyContinue | Where-Object { $_.Threads.Count -gt 1 } | Select-Object Id, Name, StartTime | Format-Table | Out-String
