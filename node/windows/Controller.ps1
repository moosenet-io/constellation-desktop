# Controller.ps1 -- runs every minute (Task Scheduler, hidden) and makes reality match the flag files in ops\control:
#   RUNNER_OFF  present -> Ops-Runner stopped   (absent -> kept running)
#   BUILDER_ON  present -> build watcher running (absent -> builder stopped safely)
#   GAME_MODE   present -> builder stopped safely, whatever BUILDER_ON says (your "I want to play" switch)
#   APPLY_WSLCONFIG present -> restart WSL to apply new caps, but only when no build job is in progress
#   FULL_MODE   present -> Full Power: the build VM gets every logical CPU and all RAM but 18 GB. Absent -> Normal: 48 GB.
#   OVERNIGHT   present -> memory picks Normal/Full by itself from build load (see Memory modes). Changes apply only when no job runs.
#   APPLY_STORAGE present -> move the build VM disk to build_dir (tray-settings.ini), make it sparse and cap it at
#                 build_cap_gb (default 300). Only when no build runs and GAME_MODE is absent. PRUNE_NOW -> prune now.
# Claude flips these files remotely; you flip GAME_MODE with the desktop shortcuts. Log: ops\logs\controller.log
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$C = Join-Path $Root 'ops\control'; $Log = Join-Path $Root 'ops\logs\controller.log'
$Distro = 'moosenet-builder2'
# exchange (build hand-off folder): exchange_dir in tray-settings.ini, else the node folder (operator 2026-11-29: keep C: for the OS)
function Get-Setting($k) { $f = Join-Path $C 'tray-settings.ini'; if (Test-Path $f) { foreach ($l in Get-Content $f) { if ($l -like "$k=*") { return $l.Substring($k.Length + 1).Trim() } } }; return $null }
$Exch = Get-Setting 'exchange_dir'; if (-not $Exch) { $Exch = Join-Path $Root 'exchange' }
$ExchWant = Get-Setting 'exchange_dir_want'
$X = $Exch -replace '\\','/'
function Say($m) { "$(Get-Date -Format o) $m" | Add-Content $Log }
New-Item -ItemType Directory -Force -Path $C | Out-Null
# a VM-disk move can take minutes; while one runs, later controller runs leave WSL alone
$MoveLock = Join-Path $C '.storage-moving'
if ((Test-Path $MoveLock) -and (((Get-Date) - (Get-Item $MoveLock).LastWriteTime).TotalHours -lt 3)) { exit }

# ---- runner
# APERTURE_LEGACY_OPS_GUARD_V1: start-only. Never stop existing legacy processes.
$opsLease = $null
try {
  if (-not ('ApertureLegacyOpsLease' -as [type])) { Add-Type -Path (Join-Path $Root 'ApertureLegacyOpsLease.cs') }
  $opsLease = New-Object ApertureLegacyOpsLease($C)
  if ($opsLease.Acquired -and ([ApertureLegacyOpsLease]::ReadOwner($C) -eq [ApertureLegacyOpsLease+Owner]::Go)) {
    $trayRunner = Join-Path $C 'RUNNER_IN_TRAY'
    $trayFresh = (Test-Path -LiteralPath $trayRunner) -and (((Get-Date) - (Get-Item -LiteralPath $trayRunner).LastWriteTime).TotalMinutes -lt 3)
    if (-not $trayFresh -and -not (Test-Path -LiteralPath (Join-Path $C 'RUNNER_OFF'))) {
      $runner = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'Ops-Runner\.ps1' })
      $runnerScript = Join-Path $Root 'Ops-Runner.ps1'
      if ($runner.Count -eq 0 -and (Test-Path -LiteralPath $runnerScript)) {
        Start-Process powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$runnerScript`"" -WindowStyle Hidden -WorkingDirectory $Root
        Say 'guarded legacy runner started'
      }
    }
  }
} catch { Say 'legacy ops guard unavailable; no runner action' }
finally { if ($null -ne $opsLease) { $opsLease.Dispose() } }
# ---- render lane (cc 13:39 / operator 14:00): node\render queue, own runner; RENDER_OFF stops it
try {
  if (-not (Test-Path -LiteralPath (Join-Path $C 'RENDER_OFF'))) {
    $rr = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'Render-Runner\.ps1' })
    $rrScript = Join-Path $Root 'Render-Runner.ps1'
    if ($rr.Count -eq 0 -and (Test-Path -LiteralPath $rrScript)) {
      Start-Process powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$rrScript`"" -WindowStyle Hidden -WorkingDirectory $Root
      Say 'render runner started'
    }
  }
} catch { Say 'render lane check failed' }
# ---- builder
$want = (Test-Path (Join-Path $C 'BUILDER_ON')) -and -not (Test-Path (Join-Path $C 'GAME_MODE'))
$running = [bool]((wsl -l --running -q) -replace "`0",'' | Where-Object { $_.Trim() -eq $Distro })
$watcher = $false
if ($running) { $w = wsl -d $Distro -u root -- pgrep -f moosenet-watcher.sh; $watcher = [bool]$w }
$jobBusy = [bool](Get-ChildItem (Join-Path $Exch 'inbox') -Filter *.taken -ErrorAction SilentlyContinue)
# Door build target (operator 2026-11-27: Dork-Slayer as the default build target): pvf1 runs door builds over ssh as
# root in systemd scopes. Any cargo/rustc in the distro counts as busy (no WSL restart, Tdarr yields).
if (-not $jobBusy -and $running) { $dn = (wsl -d $Distro -u root -- sh -c "pgrep -c -f '[c]argo|[r]ustc' || true") -replace "`0",''; $jobBusy = ([int]($dn | Select-Object -First 1)) -gt 0 }
function Stop-Builder($why) {
  ("touch /x/STOP 2>/dev/null; pkill -TERM -u builder; sleep 3; pkill -KILL -u builder; pkill -f moosenet-watcher; sync`n") |
    wsl -d $Distro -u root -- sh -c "tr -d '\r' | sh -s"
  wsl --terminate $Distro | Out-Null
  Get-ChildItem (Join-Path $Exch 'inbox') -Filter *.taken -ErrorAction SilentlyContinue | ForEach-Object { Rename-Item $_.FullName ($_.Name -replace '\.taken$','.cancelled') }
  Remove-Item (Join-Path $Exch 'STOP') -ErrorAction SilentlyContinue
  Say "builder stopped ($why)"
}
if (-not $want -and $running) { Stop-Builder ($(if (Test-Path (Join-Path $C 'GAME_MODE')) {'GAME_MODE'} else {'BUILDER_ON absent'})) ; $running = $false }
# ---- Memory modes (operator 2026-12-13): Normal = 48 GB / all threads but 4, Full Power = all RAM but 18 GB (75 GB on
#   96 GB) / every thread, Overnight = picks Normal or Full by itself from build load (busy 15 min in a row -> Full,
#   idle 30 min in a row -> Normal, at most one switch per 30 min), trading backlog against power draw.
#   Overnight overrides FULL_MODE. Every change applies only when no build job runs (APPLY_WSLCONFIG).
$cfg = Join-Path $env:USERPROFILE '.wslconfig'; $saved = Join-Path $C 'wslconfig.normal'
# WSL's swap file goes next to the VM disk (default is %TEMP% on C:)
$SwapDir = Get-Setting 'build_dir'; $SwapLine = ''
if ($SwapDir -and (Test-Path $SwapDir)) { $SwapLine = "swapFile=$((Join-Path $SwapDir 'swap.vhdx') -replace '\\','\\')`n" }
# 2026-12-08: WSL swap lives on the cheap SATA F: drive, not the Gen 5 B: drive (wear)
if (Test-Path 'F:\MooseNet\wsl') { $SwapLine = "swapFile=F:\\MooseNet\\wsl\\swap.vhdx`n" }
$cur = if (Test-Path $cfg) { (Get-Content $cfg -Raw) -replace "`r",'' } else { '' }
$cs = Get-CimInstance Win32_ComputerSystem
$cpu = [int]$cs.NumberOfLogicalProcessors
$fullGb = [math]::Max(8, [int][math]::Floor($cs.TotalPhysicalMemory / 1GB) - 18)   # 2026-12-08: 18 GB reserve for Windows (0x50 bugcheck at -6)
$normGb = [math]::Min(48, $fullGb); $normCpu = [math]::Max(4, $cpu - 4)
$loadFile = Join-Path $C '.overnight-load'
if (Test-Path (Join-Path $C 'OVERNIGHT')) {
  # Load signal: the door queue from power-state.json (written by the Rust shell from Terminus door telemetry) when
  # fresh (< 5 min); otherwise how long builds have been running here. Queue stacking up -> Full, so cloud burst fires less.
  $busyM = 0; $idleM = 0; $oMode = 'normal'; $oChanged = [long]0; $stackM = 0
  $parts = @(); if (Test-Path $loadFile) { $parts = @(((Get-Content $loadFile -Raw) -replace "`r",'').Trim() -split ' ') }
  if ($parts.Count -ge 4) { try { $busyM = [int]$parts[0]; $idleM = [int]$parts[1]; $oMode = $parts[2]; $oChanged = [long]$parts[3]; if ($parts.Count -ge 5) { $stackM = [int]$parts[4] } } catch {} }
  if ($jobBusy) { $busyM++; $idleM = 0 } else { $idleM++; $busyM = 0 }
  $q = -1; $qAvg = -1; $qPress = $false
  try {
    $ps = Get-Content (Join-Path $C 'power-state.json') -Raw | ConvertFrom-Json
    if ($ps.queue_available -and $ps.queue_received_at -and (((Get-Date).ToUniversalTime() - ([datetime]$ps.queue_received_at).ToUniversalTime()).TotalMinutes -lt 5)) {
      $q = [int]$ps.queue; $qAvg = [double]$ps.average; $qPress = [bool]$ps.pressure
    }
  } catch {}
  $stacking = ($q -ge 4) -or $qPress
  if ($stacking) { $stackM++ } else { $stackM = 0 }
  $nowT = (Get-Date).ToUniversalTime().Ticks; $sinceM = ($nowT - $oChanged) / 600000000
  if ($oMode -ne 'full' -and $sinceM -ge 10 -and $stackM -ge 3) { $oMode = 'full'; $oChanged = $nowT; Say "overnight: door queue stacking (queue=$q avg=$qAvg pressure=$qPress, $stackM min) -> full power memory" }
  elseif ($oMode -ne 'full' -and $sinceM -ge 30 -and $q -lt 0 -and $busyM -ge 15) { $oMode = 'full'; $oChanged = $nowT; Say "overnight: builds busy $busyM min (no queue data) -> full power memory" }
  elseif ($oMode -eq 'full' -and $sinceM -ge 30 -and $idleM -ge 30 -and $q -le 0) { $oMode = 'normal'; $oChanged = $nowT; Say "overnight: queue empty, idle $idleM min -> normal memory (less power)" }
  Set-Content -Path $loadFile -Value "$busyM $idleM $oMode $oChanged $stackM"
  $memMode = $oMode
} else {
  if (Test-Path $loadFile) { Remove-Item $loadFile -ErrorAction SilentlyContinue }
  $memMode = if (Test-Path (Join-Path $C 'FULL_MODE')) { 'full' } else { 'normal' }
}
if ($memMode -eq 'full') { $mGb = $fullGb; $mCpu = $cpu } else { $mGb = $normGb; $mCpu = $normCpu }
$wcfg = "[wsl2]`nprocessors=$mCpu`nmemory=${mGb}GB`nswap=8GB`n$SwapLine`n[experimental]`nautoMemoryReclaim=gradual`n"
if ($cur -ne $wcfg) {
  if ($cur) { [IO.File]::WriteAllText("$cfg.prev", ($cur -replace "`n","`r`n")) }
  [IO.File]::WriteAllText($cfg, ($wcfg -replace "`n","`r`n"))
  New-Item -ItemType File -Force (Join-Path $C 'APPLY_WSLCONFIG') | Out-Null
  Say "memory mode ${memMode}: .wslconfig -> $mCpu threads / ${mGb} GB (applies when no job runs)"
}
if (Test-Path $saved) { Move-Item $saved (Join-Path $C 'wslconfig.normal.retired-20261213') -Force }
if ($ExchWant -and ($ExchWant.TrimEnd('\') -ne $Exch.TrimEnd('\')) -and -not (Test-Path (Join-Path $C 'APPLY_WSLCONFIG'))) { New-Item -ItemType File -Force (Join-Path $C 'APPLY_WSLCONFIG') | Out-Null; Say "exchange move to $ExchWant queued (applies when no job runs)" }
# Overnight memory switch waiting on busy builds: stop the door claiming NEW jobs here (drain) so the running ones
# finish and the restart can happen; released after the restart, or after 60 min whatever happens.
$DrainMark = Join-Path $C '.drain-for-apply'
if ((Test-Path (Join-Path $C 'APPLY_WSLCONFIG')) -and $jobBusy -and $running -and (Test-Path (Join-Path $C 'OVERNIGHT')) -and -not (Test-Path $DrainMark)) {
  wsl -d $Distro -u root -- sh -c 'touch /var/lib/door-target/drain' | Out-Null; New-Item -ItemType File -Force $DrainMark | Out-Null
  Say 'door drain on: letting running builds finish so the memory change can apply'
}
# 2026-12-14 ce: the release could be skipped (builder stopped and BUILDER_ON absent) while the mark was still cleared,
# stranding /var/lib/door-target/drain so the door saw this node as draining for hours. Now a skipped release leaves
# .drain-release-pending and is retried every tick until the builder runs; only the controller's own drain is released.
$DrainPending = Join-Path $C '.drain-release-pending'
if ((Test-Path $DrainMark) -and ((-not (Test-Path (Join-Path $C 'APPLY_WSLCONFIG'))) -or (((Get-Date) - (Get-Item $DrainMark).LastWriteTime).TotalMinutes -ge 60))) {
  New-Item -ItemType File -Force $DrainPending | Out-Null
  Remove-Item $DrainMark -ErrorAction SilentlyContinue; Say 'door drain off requested'
}
if ((Test-Path $DrainPending) -and -not (Test-Path $DrainMark) -and ($running -or (Test-Path (Join-Path $C 'BUILDER_ON')))) {
  wsl -d $Distro -u root -- sh -c 'rm -f /var/lib/door-target/drain; test ! -e /var/lib/door-target/drain' | Out-Null
  if ($LASTEXITCODE -eq 0) { Remove-Item $DrainPending -ErrorAction SilentlyContinue; Say 'door drain off (flag released)' }
  else { Say 'door drain release failed; retrying next tick' }
}
if (Test-Path (Join-Path $C 'APPLY_VMCONFIG')) { Move-Item (Join-Path $C 'APPLY_VMCONFIG') (Join-Path $C 'APPLY_WSLCONFIG') -Force }
if ((Test-Path (Join-Path $C 'APPLY_WSLCONFIG')) -and -not $jobBusy) {
  if ($running) { Stop-Builder 'apply wslconfig' }
  wsl --shutdown; Remove-Item (Join-Path $C 'APPLY_WSLCONFIG'); Say 'wsl restarted to apply .wslconfig'; $running = $false
}
if ($ExchWant -and ($ExchWant.TrimEnd('\') -ne $Exch.TrimEnd('\')) -and -not $jobBusy -and -not $running) {
  New-Item -ItemType Directory -Force -Path (Join-Path $ExchWant 'inbox'), (Join-Path $ExchWant 'outbox') | Out-Null
  & robocopy $Exch $ExchWant /E /MOVE /R:2 /W:1 /NFL /NDL /NP /NJH /NJS | Out-Null
  if ($LASTEXITCODE -lt 8) {
    $f = Join-Path $C 'tray-settings.ini'; $ls = @(Get-Content $f | Where-Object { $_ -notlike 'exchange_dir=*' }); $ls += "exchange_dir=$ExchWant"; Set-Content $f $ls
    New-Item -ItemType Directory -Force -Path $Exch | Out-Null   # empty folder left behind for older scripts
    Say "exchange moved: $Exch -> $ExchWant"; $Exch = $ExchWant; $X = $Exch -replace '\\','/'
  } else { Say "exchange move failed (robocopy $LASTEXITCODE); staying on $Exch" }
}
# ---- build storage + prune (operator 2026-11-29: VM disk on the Gen 5 drive B:, no more than 300 GB, auto-prune)
$S = @{}; $sf = Join-Path $C 'tray-settings.ini'
if (Test-Path $sf) { Get-Content $sf | ForEach-Object { if ($_ -match '^([^=]+)=(.*)$') { $S[$matches[1]] = $matches[2].Trim() } } }
$capGb = 300; if ($S['build_cap_gb'] -match '^\d+$' -and [int]$S['build_cap_gb'] -ge 100) { $capGb = [int]$S['build_cap_gb'] }
function Wsl-Out { param([string[]]$a) $o = (& wsl.exe @a 2>&1 | Out-String) -replace "`0",''; return @($LASTEXITCODE, $o.Trim()) }
function Distro-Base {
  foreach ($k in Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' -ErrorAction SilentlyContinue) {
    $pp = Get-ItemProperty $k.PSPath; if ($pp.DistributionName -eq $Distro) { return ($pp.BasePath -replace '^\\\\\?\\','') } }
  return $null
}
$applied = Join-Path $C '.storage-applied'
if ((Test-Path (Join-Path $C 'APPLY_STORAGE')) -and -not $jobBusy -and -not (Test-Path (Join-Path $C 'GAME_MODE'))) {
  $dest = $S['build_dir']; $cur = Distro-Base; $err = $null
  if ($dest -and $cur) {
    $dest = $dest.TrimEnd('\')
    Set-Content $MoveLock (Get-Date -Format o)
    try {
      if ($running) { Stop-Builder 'moving build storage' ; $running = $false }
      wsl --terminate $Distro 2>$null | Out-Null
      if ($dest -ne $cur.TrimEnd('\')) {
        $vhd = Get-Item (Join-Path $cur 'ext4.vhdx') -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force -Path $dest | Out-Null
        $free = ([IO.DriveInfo]::new([IO.Path]::GetPathRoot($dest))).AvailableFreeSpace
        if ($vhd -and $free -lt ($vhd.Length + 10GB)) { $err = "not enough free space on $dest ($([math]::Round($free/1GB)) GB free, need $([math]::Round($vhd.Length/1GB)+10) GB)" }
        elseif ((Get-ChildItem $dest -Filter *.vhdx -ErrorAction SilentlyContinue)) { $err = "$dest already holds a .vhdx; pick an empty folder" }
        else {
          Say "storage: moving $Distro disk $cur -> $dest ($([math]::Round($vhd.Length/1GB)) GB)"
          $r = Wsl-Out @('--manage', $Distro, '--move', $dest)
          if ($r[0] -ne 0) { $err = "move failed: $($r[1])" } else { Say "storage: moved to $dest" }
        }
      }
      if (-not $err) {
        # Windows can only resize a non-sparse VHDX: sparse off -> resize -> sparse back on
        $null = Wsl-Out @('--manage', $Distro, '--set-sparse', 'false')
        $r = Wsl-Out @('--manage', $Distro, '--resize', "$($capGb)GB")
        if ($r[0] -ne 0) { $err = "resize to $capGb GB failed: $($r[1])" } else { Say "storage: disk capped at $capGb GB" }
        $r = Wsl-Out @('--manage', $Distro, '--set-sparse', 'true')
        if ($r[0] -ne 0) { $r = Wsl-Out @('--manage', $Distro, '--set-sparse', 'true', '--allow-unsafe') }
        Say "storage: sparse -> $(if ($r[0] -eq 0) {'on'} else {'not set: ' + $r[1]})"
      }
    } finally { Remove-Item $MoveLock -ErrorAction SilentlyContinue }
  } else { $err = "no build_dir set or distro not registered" }
  if ($err) { Say "storage: $err"; Move-Item (Join-Path $C 'APPLY_STORAGE') (Join-Path $C 'APPLY_STORAGE.failed') -Force }
  else { Set-Content $applied "$dest|$capGb"; Remove-Item (Join-Path $C 'APPLY_STORAGE') }
}
# prune: every 10 min while the VM runs, right after a build finishes, or on PRUNE_NOW (never starts WSL for it)
$pruneMark = Join-Path $C '.last-prune'; $pruneSrc = Join-Path $Root 'moosenet-prune.sh'
$lastBusy = Join-Path $C '.last-build-busy'
$pruneDue = (-not (Test-Path $pruneMark)) -or (((Get-Date) - (Get-Item $pruneMark).LastWriteTime).TotalMinutes -ge 10) -or
  ((-not $jobBusy) -and (Test-Path $lastBusy) -and ((Get-Item $lastBusy).LastWriteTime -gt (Get-Item $pruneMark).LastWriteTime))
$pruneNow = Test-Path (Join-Path $C 'PRUNE_NOW')
if ($running -and (Test-Path $pruneSrc) -and ($pruneDue -or $pruneNow)) {
  $force = if ($pruneNow) { 'force' } else { '' }
  (Get-Content $pruneSrc -Raw) | wsl -d $Distro -u root -- sh -c "tr -d '\r' | sh -s -- $capGb $force" | Out-Null
  Set-Content $pruneMark (Get-Date -Format o)
  if ($pruneNow) { Remove-Item (Join-Path $C 'PRUNE_NOW'); Say 'prune: run on request' }
}
if ($want -and -not $watcher) {
  $L = Join-Path $Root 'ops\logs\builder-watcher.log'
  Start-Process wsl -ArgumentList '-d',$Distro,'-u','root','--','/opt/moosenet-watcher.sh',"$X" -WindowStyle Hidden `
    -RedirectStandardOutput $L -RedirectStandardError "$L.err"
  Say 'builder started'
}

# APERTURE_TDARR_GUARD_V1
# This all-ingress guard is paired with the Rust owner lease. Rust owner means
# no Controller fallback, even when the Rust actor is unhealthy or missing.
$tdOwnerLease = $null
try {
  if (-not ('ApertureLegacyOpsLease' -as [type])) { Add-Type -Path (Join-Path $Root 'ApertureLegacyOpsLease.cs') }
  $tdOwnerLease = New-Object ApertureLegacyOpsLease($C,[ApertureLegacyOpsLease+Resource]::Tdarr)
  if ($tdOwnerLease.Acquired -and ([ApertureLegacyOpsLease]::ReadOwner($C,[ApertureLegacyOpsLease+Resource]::Tdarr) -eq [ApertureLegacyOpsLease+Owner]::Go)) {
      # ---- Tdarr node (TDARR_ON, paused by GAME_MODE). Lowest priority: runs BelowNormal so games/builds win.
      $tdExe = Join-Path $Root 'tdarr\Tdarr_Node\Tdarr_Node.exe'
      # Tdarr only while the builder is idle (operator 2026-11-26 22:09 PT: "When dork slayer is not busy use it for tdarr"):
      # busy = a drop job is taken OR builder-owned cargo/rustc runs in WSL (LAN door jobs). Start after 10 idle minutes;
      # any new build stops Tdarr at once (Tdarr re-queues the file).
      $buildBusy = $jobBusy
      if (-not $buildBusy -and $running) { $n = (wsl -d $Distro -u root -- sh -c "pgrep -c -u builder -f 'cargo|rustc' || true") -replace "`0",''; $buildBusy = ([int]($n | Select-Object -First 1)) -gt 0 }
      $busyMark = Join-Path $C '.last-build-busy'
      if ($buildBusy) { Set-Content $busyMark (Get-Date -Format o) }
      $buildIdle = (-not $buildBusy) -and ((-not (Test-Path $busyMark)) -or (((Get-Date) - (Get-Item $busyMark).LastWriteTime).TotalMinutes -ge 10))
      $wantTd = (Test-Path (Join-Path $C 'TDARR_ON')) -and -not (Test-Path (Join-Path $C 'GAME_MODE')) -and $buildIdle
      if (Test-Path (Join-Path $C 'tdarr-stop-pending.json')) { throw 'Tdarr pending effect requires explicit recovery; no replay' }
      $td = Get-Process Tdarr_Node -ErrorAction SilentlyContinue
      if ($wantTd -and -not $td -and (Test-Path $tdExe)) {
        $p = Start-Process $tdExe -WorkingDirectory (Split-Path $tdExe) -WindowStyle Hidden -PassThru
        Start-Sleep -Seconds 2; try { $p.PriorityClass = 'BelowNormal' } catch {}
        Say 'tdarr node started'
      }
      if (-not $wantTd -and $td) {
        if (-not ('ApertureTdarrTree' -as [type])) { Add-Type -Path (Join-Path $Root 'ApertureTdarrTree.cs') }
        [ApertureTdarrTree]::StopOwned($tdExe)
        Say "tdarr node stopped ($(if (Test-Path (Join-Path $C 'GAME_MODE')) {'GAME_MODE'} elseif (-not $buildIdle) {'builder busy'} else {'TDARR_ON absent'}))"
      }
      
  }
} catch { Say 'Tdarr owner observation failed; no fallback action' }
finally { if ($null -ne $tdOwnerLease) { $tdOwnerLease.Dispose() } }
