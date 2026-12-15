# Render-Runner.ps1 -- the node's GPU render lane (cc, operator 2026-12-13 13:39 PT: "renders should be on their own queue and the node manages everything").
# Separate from Ops-Runner: renders never block ops jobs, and ops jobs never block renders. Builds (WSL) keep running alongside.
# Queue:   node\render\inbox\*.ps1   (same job format as ops: line 1 "# <ID> claim:<claim> <what>")
# Results: node\render\logs\<name>.log, node\render\done\<name>.json, script moved to node\render\done.
# Admission (checked before each job, re-checked every 15 s while waiting; a running job yields only after a 10 s grace):
#   - one render at a time (the GPU is the shared resource)
#   - hold while GAME_MODE (ops\control) is set or FlightSimulator is running: the sim owns the GPU
#   - hold while the memory guard reports 'hard' pressure (node\state\mem-pressure)
#   - RENDER_OFF (ops\control) stops the lane; render\STOP stops this process; render\control\CANCEL cancels the running job
# Status for the tray/node: render\control\.busy (running job), render\control\.held (why it is waiting). Non-elevated; no network.
$ErrorActionPreference = 'Continue'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$R = Join-Path $Root 'render'; $In = Join-Path $R 'inbox'; $Done = Join-Path $R 'done'; $Logs = Join-Path $R 'logs'; $Ctl = Join-Path $R 'control'
$NodeCtl = Join-Path $Root 'ops\control'; $State = Join-Path $Root 'state'
New-Item -ItemType Directory -Force -Path $In,$Done,$Logs,$Ctl | Out-Null
$Stdin = Join-Path $R 'empty-stdin.txt'; if (-not (Test-Path $Stdin)) { New-Item -ItemType File $Stdin | Out-Null }
Remove-Item (Join-Path $R 'STOP') -ErrorAction SilentlyContinue
$TimeoutMin = 40
function RL($m) { "$(Get-Date -Format o) $m" | Add-Content (Join-Path $Logs 'render-runner.log') }
function HoldReason {
  if (Test-Path (Join-Path $NodeCtl 'RENDER_OFF')) { return 'RENDER_OFF' }
  if (Test-Path (Join-Path $NodeCtl 'GAME_MODE')) { return 'GAME_MODE (sim owns the GPU)' }
  if (Get-Process FlightSimulator -ErrorAction SilentlyContinue) { return 'FlightSimulator running' }
  $mp = Join-Path $State 'mem-pressure'
  if ((Test-Path $mp) -and (((Get-Content $mp -First 1) -split ' ')[0] -eq 'hard')) { return 'memory pressure hard' }
  return $null
}
RL "render-runner up pid=$PID"
while ($true) {
  if (Test-Path (Join-Path $R 'STOP')) { RL 'STOP seen'; break }
  $jobs = @(Get-ChildItem $In -Filter *.ps1 | Sort-Object Name)
  if ($jobs.Count -gt 0) {
    $why = HoldReason
    if ($why) { Set-Content (Join-Path $Ctl '.held') "$why ($($jobs.Count) queued) $(Get-Date -Format o)"; Start-Sleep -Seconds 15; continue }
    Remove-Item (Join-Path $Ctl '.held') -ErrorAction SilentlyContinue
    $j = $jobs[0]; $name = $j.BaseName; $log = Join-Path $Logs "$name.log"
    $sha = (Get-FileHash $j.FullName -Algorithm SHA256).Hash.ToLower(); $t0 = Get-Date
    RL "RUN $($j.Name) sha=$sha"
    $p = Start-Process powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$($j.FullName)`"" `
          -WorkingDirectory $Root -RedirectStandardOutput $log -RedirectStandardError "$log.err" -RedirectStandardInput $Stdin -WindowStyle Hidden -PassThru
    $null = $p.Handle
    Set-Content (Join-Path $Ctl '.busy') $j.Name
    $tm=$TimeoutMin; $tf=Join-Path $Ctl 'timeout_min'; if (Test-Path $tf) { $v=0; if ([int]::TryParse((Get-Content $tf -First 1),[ref]$v) -and $v -gt 0) { $tm=$v } }
    $rc = $null; $deadline = (Get-Date).AddMinutes($tm)
    $simSince = $null  # grace: yield only after the sim/GAME_MODE signal has held for 10 s (updates and short blips don't kill a render)
    while (-not $p.WaitForExit(2000)) {
      if (Test-Path (Join-Path $Ctl 'CANCEL')) { Remove-Item (Join-Path $Ctl 'CANCEL'); & taskkill /T /F /PID $p.Id | Out-Null; $rc = 'cancelled'; break }
      if ((Get-Date) -gt $deadline) { & taskkill /T /F /PID $p.Id | Out-Null; $rc = 'timeout'; break }
      if ((Get-Process FlightSimulator -ErrorAction SilentlyContinue) -or (Test-Path (Join-Path $NodeCtl 'GAME_MODE'))) {
        if ($simSince -eq $null) { $simSince = Get-Date; RL "SIM-SIGNAL during $($j.Name); 10 s grace before yielding" }
        elseif (((Get-Date) - $simSince).TotalSeconds -ge 10) { & taskkill /T /F /PID $p.Id | Out-Null; $rc = 'yielded-to-sim'; break }
      } elseif ($simSince -ne $null) { RL "SIM-SIGNAL cleared within grace; $($j.Name) continues"; $simSince = $null }
    }
    if ($rc -eq $null) { $rc = $p.ExitCode }
    Remove-Item (Join-Path $Ctl '.busy') -ErrorAction SilentlyContinue
    $secs = [int]((Get-Date) - $t0).TotalSeconds
    @{ name = $j.Name; sha256 = $sha; rc = "$rc"; secs = $secs; ended = (Get-Date -Format o) } | ConvertTo-Json | Set-Content (Join-Path $Done "$name.json")
    if ($rc -eq 'yielded-to-sim') { RL "YIELD $($j.Name) after ${secs}s; left queued, resumes when the sim closes" }
    else { Move-Item $j.FullName (Join-Path $Done $j.Name) -Force }
    RL "DONE $($j.Name) rc=$rc secs=$secs"
    continue
  }
  Start-Sleep -Seconds 5
}
