# Controller.ps1 -- runs every minute (Task Scheduler, hidden) and makes reality match the flag files in ops\control:
#   RUNNER_OFF  present -> Ops-Runner stopped   (absent -> kept running)
#   BUILDER_ON  present -> build watcher running (absent -> builder stopped safely)
#   GAME_MODE   present -> builder stopped safely, whatever BUILDER_ON says (your "I want to play" switch)
#   APPLY_WSLCONFIG present -> restart WSL to apply new caps, but only when no build job is in progress
#   FULL_MODE   present -> Full Power: the build VM gets every logical CPU and all RAM but 6 GB (while you're away).
#                 Removing it restores the caps saved when it was turned on. Both changes apply only when no job runs.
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
$runner = Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object { $_.CommandLine -match 'Ops-Runner\.ps1' }
$runnerScript = Get-Item (Join-Path $Root 'Ops-Runner.ps1')
$trayRunner = Join-Path $C 'RUNNER_IN_TRAY'
if ((Test-Path $trayRunner) -and (((Get-Date) - (Get-Item $trayRunner).LastWriteTime).TotalMinutes -lt 3)) {
  # Constellation Desktop (2026-12-06+) runs the ops runner itself, hidden: retire the old Ops-Runner.ps1 window once idle.
  if ($runner -and -not (Test-Path (Join-Path $C '.busy'))) { $runner | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }; Say 'old Ops-Runner window stopped (runner lives in the tray now)' }
} elseif (Test-Path (Join-Path $C 'RUNNER_OFF')) {
  if ($runner) { $runner | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }; Say 'runner stopped (RUNNER_OFF)' }
} else {
  # exactly one runner: a second copy runs every inbox script twice (seen 2026-11-29)
  if (@($runner).Count -gt 1) { $keep = $runner | Sort-Object CreationDate | Select-Object -First 1; $runner | Where-Object { $_.ProcessId -ne $keep.ProcessId } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }; $runner = $keep; Say 'runner: stopped a duplicate copy' }
  if ($runner -and -not (Test-Path (Join-Path $C '.busy'))) {
    $started = $runner | ForEach-Object { $_.CreationDate } | Sort-Object | Select-Object -First 1
    if ($runnerScript.LastWriteTime -gt $started) { $runner | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }; $runner = $null; Say 'runner restarted to load a newer Ops-Runner.ps1' }
  }
  if (-not $runner) {
    Start-Process powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$($runnerScript.FullName)`"" -WindowStyle Minimized -WorkingDirectory $Root
    Say 'runner started'
  }
}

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
# ---- Full Power (FULL_MODE)
$cfg = Join-Path $env:USERPROFILE '.wslconfig'; $saved = Join-Path $C 'wslconfig.normal'
# WSL's swap file goes next to the VM disk (default is %TEMP% on C:)
$SwapDir = Get-Setting 'build_dir'; $SwapLine = ''
if ($SwapDir -and (Test-Path $SwapDir)) { $SwapLine = "swapFile=$((Join-Path $SwapDir 'swap.vhdx') -replace '\\','\\')`n" }
$cur = if (Test-Path $cfg) { (Get-Content $cfg -Raw) -replace "`r",'' } else { '' }
if (Test-Path (Join-Path $C 'FULL_MODE')) {
  $cs = Get-CimInstance Win32_ComputerSystem
  $cpu = $cs.NumberOfLogicalProcessors
  $gb = [math]::Max(8, [int][math]::Floor($cs.TotalPhysicalMemory / 1GB) - 6)
  $full = "[wsl2]`nprocessors=$cpu`nmemory=${gb}GB`nswap=8GB`n$SwapLine"
  if ($cur -ne $full) {
    if (-not (Test-Path $saved)) { [IO.File]::WriteAllText($saved, $cur) }
    [IO.File]::WriteAllText($cfg, ($full -replace "`n","`r`n"))
    New-Item -ItemType File -Force (Join-Path $C 'APPLY_WSLCONFIG') | Out-Null
    Say "full power on: .wslconfig -> $cpu threads / ${gb} GB (applies when no job runs)"
  }
} elseif (Test-Path $saved) {
  $norm = ([IO.File]::ReadAllText($saved)) -replace "`r",''
  if ($cur -ne $norm) {
    if ($norm) { [IO.File]::WriteAllText($cfg, ($norm -replace "`n","`r`n")) } else { Remove-Item $cfg -ErrorAction SilentlyContinue }
    New-Item -ItemType File -Force (Join-Path $C 'APPLY_WSLCONFIG') | Out-Null
    Say 'full power off: normal caps restored (applies when no job runs)'
  }
  Remove-Item $saved
}
if ($ExchWant -and ($ExchWant.TrimEnd('\') -ne $Exch.TrimEnd('\')) -and -not (Test-Path (Join-Path $C 'APPLY_WSLCONFIG'))) { New-Item -ItemType File -Force (Join-Path $C 'APPLY_WSLCONFIG') | Out-Null; Say "exchange move to $ExchWant queued (applies when no job runs)" }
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
$td = Get-Process Tdarr_Node -ErrorAction SilentlyContinue
if ($wantTd -and -not $td -and (Test-Path $tdExe)) {
  $p = Start-Process $tdExe -WorkingDirectory (Split-Path $tdExe) -WindowStyle Hidden -PassThru
  Start-Sleep -Seconds 2; try { $p.PriorityClass = 'BelowNormal' } catch {}
  Say 'tdarr node started'
}
if (-not $wantTd -and $td) {
  & taskkill /T /F /IM Tdarr_Node.exe | Out-Null; & taskkill /F /IM Tdarr_Node_Runtime.exe 2>$null | Out-Null; Get-Process -Name 'ffmpeg','HandBrakeCLI' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Root*" } | Stop-Process -Force
  Say "tdarr node stopped ($(if (Test-Path (Join-Path $C 'GAME_MODE')) {'GAME_MODE'} elseif (-not $buildIdle) {'builder busy'} else {'TDARR_ON absent'}))"
}
