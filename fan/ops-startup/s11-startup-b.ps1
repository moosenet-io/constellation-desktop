# Startup cleanup round 2 (admin): Parsec on demand, Signal off, flight-sim companions moved to the flightsim app set.
$log = 'B:\MooseNet\node\ops\logs\s11-startup-b.log'; Start-Transcript -Path $log -Force | Out-Null
$bk = 'B:\MooseNet\rgb\startup-backup\20261206\round2'; New-Item -ItemType Directory -Force -Path $bk | Out-Null
reg export 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' "$bk\hkcu-run.reg" /y | Out-Null
reg export 'HKLM\Software\Microsoft\Windows\CurrentVersion\Run' "$bk\hklm-run.reg" /y | Out-Null
reg export 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved' "$bk\hkcu-startupapproved.reg" /y | Out-Null
reg export 'HKLM\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved' "$bk\hklm-startupapproved.reg" /y | Out-Null
Get-CimInstance Win32_Service -Filter "Name='Parsec'" | Select-Object Name, StartMode, State | Export-Csv "$bk\services-original.csv" -NoTypeInformation
$off = [byte[]](3,0,0,0,0,0,0,0,0,0,0,0)
function Off($hive, $name) {
  $run = "${hive}:\Software\Microsoft\Windows\CurrentVersion\Run"; $sa = "${hive}:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
  New-ItemProperty -Path $sa -Name $name -PropertyType Binary -Value $off -Force | Out-Null
  if ((Get-Item $run).GetValueNames() -contains $name) { Remove-ItemProperty -Path $run -Name $name; "removed ${hive} Run: $name" } else { "disabled ${hive}: $name" }
}
Off HKCU 'Parsec.App.0'; Off HKCU 'org.whispersystems.signal-desktop'; Off HKCU 'Navigraph Simlink'; Off HKLM 'Flight Rudder Pedals'
try { Set-Service Parsec -StartupType Manual; Stop-Service Parsec -Force -ErrorAction Stop; "Parsec service: manual + stopped" } catch { "Parsec service: $($_.Exception.Message)" }
foreach ($pn in 'parsecd','Signal','NavigraphSimlink','RudderPedals_Profiler') { Get-Process -Name $pn -ErrorAction SilentlyContinue | ForEach-Object { try { Stop-Process -Id $_.Id -Force -ErrorAction Stop; "stopped $pn $($_.Id)" } catch { "could not stop $pn" } } }
"done"; Stop-Transcript | Out-Null
