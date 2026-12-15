# APERTURE_LEGACY_OPS_GUARD_V1 -- source candidate; no new claim when Rust owns ops.
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Ops = Join-Path $Root 'ops'; $C = Join-Path $Ops 'control'
if (-not ('ApertureLegacyOpsLease' -as [type])) { Add-Type -Path (Join-Path $Root 'ApertureLegacyOpsLease.cs') }
if ([ApertureLegacyOpsLease]::ReadOwner($C) -ne [ApertureLegacyOpsLease+Owner]::Go) { exit }
$In=Join-Path $Ops 'inbox';$Done=Join-Path $Ops 'done';$Logs=Join-Path $Ops 'logs'
New-Item -ItemType Directory -Force -Path $In,$Done,$Logs,$C | Out-Null
$stdin=Join-Path $Ops 'empty-stdin.txt';if(-not(Test-Path -LiteralPath $stdin)){New-Item -ItemType File -Path $stdin | Out-Null}
$TimeoutMin=45
while($true){
  if(Test-Path -LiteralPath (Join-Path $Ops 'STOP')){break}
  $owner=[ApertureLegacyOpsLease]::ReadOwner($C)
  if($owner -eq [ApertureLegacyOpsLease+Owner]::Rust){break}
  if($owner -eq [ApertureLegacyOpsLease+Owner]::Go){
    Get-ChildItem -LiteralPath $In -Filter *.ps1 | Sort-Object Name | ForEach-Object {
      $job=$_;$lease=$null;$scriptLock=$null;$busyCreated=$false;$completed=$false
      try{
        $lease=New-Object ApertureLegacyOpsLease($C)
        if(-not $lease.Acquired){return}
        if([ApertureLegacyOpsLease]::ReadOwner($C) -ne [ApertureLegacyOpsLease+Owner]::Go){return}
        $busy=Join-Path $C '.busy'
        if((Test-Path -LiteralPath (Join-Path $C 'RUNNER_OFF')) -or (Test-Path -LiteralPath $busy)){return}
        $name=$job.BaseName;$receipt=Join-Path $Done "$name.json";$dest=Join-Path $Done $job.Name
        if($job.Name.Contains("`r") -or $job.Name.Contains("`n") -or -not(Test-Path -LiteralPath $job.FullName) -or (Test-Path -LiteralPath $receipt) -or (Test-Path -LiteralPath $dest)){return}
        # Immutable source read lease through execution. Another consumer must
        # revalidate after acquiring the owner lease, never use a stale directory list.
        $scriptLock=[IO.File]::Open($job.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
        $hash=[Security.Cryptography.SHA256]::Create();try{$sha=[BitConverter]::ToString($hash.ComputeHash($scriptLock)).Replace('-','').ToLowerInvariant()}finally{$hash.Dispose()}
        $busyFile=New-Object IO.FileStream($busy,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
        try{$bytes=[Text.Encoding]::UTF8.GetBytes($job.Name);$busyFile.Write($bytes,0,$bytes.Length);$busyFile.Flush($true)}finally{$busyFile.Dispose()};$busyCreated=$true
        $log=Join-Path $Logs "$name.log";$t0=Get-Date
        "$(Get-Date -Format o) RUN $($job.Name) sha=$sha" | Add-Content -LiteralPath (Join-Path $Logs 'runner.log')
        $p=Start-Process powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$($job.FullName)`"" -WorkingDirectory $Root -RedirectStandardOutput $log -RedirectStandardError "$log.err" -RedirectStandardInput $stdin -WindowStyle Hidden -PassThru
        $null=$p.Handle;$rc=$null;$deadline=(Get-Date).AddMinutes($TimeoutMin)
        while(-not $p.WaitForExit(2000)){
          if(Test-Path -LiteralPath (Join-Path $C 'CANCEL')){Remove-Item -LiteralPath (Join-Path $C 'CANCEL');& taskkill /T /F /PID $p.Id | Out-Null;$rc='cancelled';break}
          if((Get-Date)-gt $deadline){& taskkill /T /F /PID $p.Id | Out-Null;$rc='timeout';break}
        }
        if(-not $p.WaitForExit(2000)){throw 'Child exit unconfirmed; busy tombstone retained'}
        if($null -eq $rc){$rc=$p.ExitCode}
        $secs=[int]((Get-Date)-$t0).TotalSeconds
        $json=@{name=$job.Name;sha256=$sha;rc="$rc";secs=$secs;ended=(Get-Date -Format o)}|ConvertTo-Json
        $temp=Join-Path $Done ([IO.Path]::GetRandomFileName());$stream=[IO.File]::Open($temp,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$bytes=[Text.Encoding]::UTF8.GetBytes($json);$stream.Write($bytes,0,$bytes.Length);$stream.Flush($true)}finally{$stream.Dispose()}
        [IO.File]::Move($temp,$receipt) # no overwrite; a receipt collision prevents replay
        $scriptLock.Dispose();$scriptLock=$null
        [IO.File]::Move($job.FullName,$dest) # no overwrite
        Remove-Item -LiteralPath $busy;$completed=$true
        "$(Get-Date -Format o) DONE $($job.Name) rc=$rc secs=$secs" | Add-Content -LiteralPath (Join-Path $Logs 'runner.log')
      }catch{
        # Never clear .busy after an ambiguous start/effect/receipt error.
        "$(Get-Date -Format o) legacy ops job unavailable; refresh/reconcile before retry" | Add-Content -LiteralPath (Join-Path $Logs 'runner.log')
      }finally{if($null -ne $scriptLock){$scriptLock.Dispose()};if($null -ne $lease){$lease.Dispose()}}
    }
  }
  Start-Sleep -Seconds 5 # existing legacy inbox cadence; Rust runner is event-driven
}
