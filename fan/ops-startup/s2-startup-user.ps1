# Startup cleanup, part 1 (user scope). Backs up first; every change is reversible.
$bk = 'B:\MooseNet\rgb\startup-backup\20261206'
New-Item -ItemType Directory -Force -Path $bk, "$bk\startup-folder", "$bk\tasks" | Out-Null
$RunK = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run'
$SA   = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved'
if (-not (Test-Path "$bk\hkcu-run.reg")) {
  reg export $RunK "$bk\hkcu-run.reg" /y | Out-Null
  reg export $SA "$bk\hkcu-startupapproved.reg" /y | Out-Null
  reg export 'HKLM\Software\Microsoft\Windows\CurrentVersion\Run' "$bk\hklm-run.reg" /y | Out-Null
  reg export 'HKLM\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved' "$bk\hklm-startupapproved.reg" /y | Out-Null
}
"backup: " + ((Get-ChildItem $bk -Filter *.reg | ForEach-Object Name) -join ', ')
$off = [byte[]](3,0,0,0,0,0,0,0,0,0,0,0)
function Approve-Off($sub, $name) {
  $p = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\$sub"
  if (-not (Test-Path $p)) { New-Item -Path $p -Force | Out-Null }
  New-ItemProperty -Path $p -Name $name -PropertyType Binary -Value $off -Force | Out-Null
}
$runP = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$names = @('RazerAppEngine','Stream Deck','Volume Controller SD plugin','Wargaming.net Game Center')
$names += (Get-Item $runP).GetValueNames() | Where-Object { $_ -like 'MicrosoftEdgeAutoLaunch_*' }
foreach ($n in $names) {
  Approve-Off 'Run' $n
  if ((Get-Item $runP).GetValueNames() -contains $n) { Remove-ItemProperty -Path $runP -Name $n; "removed Run + disabled: $n" } else { "disabled (no Run value): $n" }
}
foreach ($n in 'Synapse3','SignalRgb','Argus Monitor','Opera GX Stable','Opera GX Browser Assistant') { Approve-Off 'Run' $n; "disabled: $n" }
$sf = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup"
foreach ($l in 'Stream Deck.lnk','LG Monitor App Installer.lnk') {
  Approve-Off 'StartupFolder' $l
  if (Test-Path "$sf\$l") { Move-Item "$sf\$l" "$bk\startup-folder\" -Force; "archived startup shortcut: $l" }
}
# stop running vendor UI apps (own session, by PID)
foreach ($pn in 'RazerAppEngine','RazerCortex','StreamDeck','SignalRgb','SignalRgbLauncher') {
  Get-Process -Name $pn -ErrorAction SilentlyContinue | ForEach-Object { try { Stop-Process -Id $_.Id -ErrorAction Stop; "stopped $pn pid $($_.Id)" } catch { "could not stop $pn pid $($_.Id): $($_.Exception.Message)" } }
}
"done"
