# ELEVATED. Undo the swap: stop + disable MooseNetFan (fans return to BIOS control), restore Argus autostart and start Argus.
Stop-Service MooseNetFan -ErrorAction SilentlyContinue; Set-Service MooseNetFan -StartupType Disabled -ErrorAction SilentlyContinue
$val = (Get-ItemProperty 'HKCU:\Software\MooseNet\DisabledRun' -Name 'Argus Monitor' -ErrorAction SilentlyContinue).'Argus Monitor'
if ($val) { Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Argus Monitor' -Value $val }
Start-Process 'C:\Program Files\ArgusMonitor\ArgusMonitor.exe'
