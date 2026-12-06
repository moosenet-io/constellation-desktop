# Startup cleanup, part 2 (needs admin). Launched elevated; logs to ops\logs\s3-startup-admin.log
$log = 'B:\MooseNet\node\ops\logs\s3-startup-admin.log'
Start-Transcript -Path $log -Force | Out-Null
$bk = 'B:\MooseNet\rgb\startup-backup\20261206'
New-Item -ItemType Directory -Force -Path "$bk\tasks" | Out-Null
# 1) HKLM Run: Razer Cortex off (SteelSeries GG stays until Sonar is replaced)
$p = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
New-ItemProperty -Path $p -Name 'RazerCortex' -PropertyType Binary -Value ([byte[]](3,0,0,0,0,0,0,0,0,0,0,0)) -Force | Out-Null
$rp = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run'
if ((Get-Item $rp).GetValueNames() -contains 'RazerCortex') { Remove-ItemProperty -Path $rp -Name 'RazerCortex'; "removed HKLM Run: RazerCortex" }
# 2) services: record original start type, then disable + stop
$svcs = 'Razer Chroma SDK Diagnostic Service','Razer Chroma SDK Server','Razer Chroma SDK Service','Razer Chroma Stream Server','Razer Game Manager Service 3','RzActionSvc','CortexLauncherService','HapticService'
$csv = "$bk\services-original.csv"
if (-not (Test-Path $csv)) { Get-CimInstance Win32_Service | Where-Object { ($svcs + 'MyService1') -contains $_.Name } | Select-Object Name, StartMode, State | Export-Csv $csv -NoTypeInformation }
foreach ($s in $svcs) {
  try { Set-Service -Name $s -StartupType Disabled -ErrorAction Stop; "disabled service: $s" } catch { "FAILED disable $s : $($_.Exception.Message)" }
  try { Stop-Service -Name $s -Force -ErrorAction Stop; "stopped: $s" } catch { "could not stop $s : $($_.Exception.Message)" }
}
try { Set-Service -Name MyService1 -StartupType Manual -ErrorAction Stop; Stop-Service MyService1 -Force -ErrorAction Stop; "GIGABYTE Adjust (MyService1): manual + stopped" } catch { "MyService1: $($_.Exception.Message)" }
# 3) scheduled tasks: export XML then disable
$tasks = @(
  @{P='\'; N='RazerCortexScheduleClean'},
  @{P='\cFos\Registration Tasks\'; N='Open Browser'},
  @{P='\GoogleUserPEH\'; N='RunPlatformExperienceHelperOnUnlock'},
  @{P='\GoogleUserPEH\'; N='RunPlatformExperienceHelper_Daily'},
  @{P='\GoogleUserPEH\'; N='RunPlatformExperienceHelper_Metrics'}
)
Get-ScheduledTask | Where-Object { $_.TaskPath -eq '\Meta\' -or $_.TaskName -like 'ZoomUpdateTaskUser*' } | ForEach-Object { $tasks += @{P=$_.TaskPath; N=$_.TaskName} }
foreach ($t in $tasks) {
  try {
    $safe = ($t.P + $t.N) -replace '[\\/:*?"<>|]', '_'
    Export-ScheduledTask -TaskPath $t.P -TaskName $t.N | Out-File "$bk\tasks\$safe.xml" -Encoding unicode
    Disable-ScheduledTask -TaskPath $t.P -TaskName $t.N -ErrorAction Stop | Out-Null; "disabled task: $($t.P)$($t.N)"
  } catch { "task $($t.P)$($t.N): $($_.Exception.Message)" }
}
# 4) leftover vendor processes
foreach ($pn in 'RazerCortex','CortexLauncherService','RazerAppEngine','RzSDKServer','RzSDKService','RzChromaStreamServer','RazerCentralService','GameManagerService3','HapticService') {
  Get-Process -Name $pn -ErrorAction SilentlyContinue | ForEach-Object { try { Stop-Process -Id $_.Id -Force -ErrorAction Stop; "killed $pn pid $($_.Id)" } catch { "could not kill $pn : $($_.Exception.Message)" } }
}
"done"
Stop-Transcript | Out-Null
