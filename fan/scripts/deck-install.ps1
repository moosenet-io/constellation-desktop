# Build MooseNetDeckHost, back up the user's Stream Deck profiles, install the generated MooseNet Home profile, restart the deck host.
$Root='B:\MooseNet\fan'; $bin="$Root\bin"; $txt = Get-Content "$Root\scripts\build-all.ps1" -Raw
$head = $txt.Substring(0, $txt.IndexOf('foreach ($k in $jobs.Keys)')) -replace '(?m)^\s*param\(.*\)\s*$',''; Invoke-Expression $head
$a = @('/nologo', '/platform:x64', '/optimize+', "/win32icon:$ico", "/out:$bin\MooseNetDeckHost.new.exe") + $jobs['MooseNetDeckHost']; & $csc @a 2>&1 | Where-Object { $_ -match 'error' }; "build rc=$LASTEXITCODE"
if ($LASTEXITCODE -ne 0) { return }
$pv = "$env:APPDATA\Elgato\StreamDeck\ProfilesV3"; $bk = "$Root\archive\profiles-backup-$(Get-Date -Format MMdd-HHmm)"
New-Item -ItemType Directory -Force $bk | Out-Null; robocopy $pv $bk /E /NFL /NDL /NJH /NJS /R:0 /W:0 | Out-Null; "backup: " + (Get-ChildItem $bk -Directory).Count + " profiles -> $bk"
$cm = "$pv\DFDA256F-FEE7-4F4C-A4E3-DF19E3A9A29C.sdProfile\manifest.json"; $j = Get-Content $cm -Raw
if ($j -match '"Name":\s*"Home"') { ($j -replace '"Name":\s*"Home"','"Name":"Classic Home"') | Set-Content $cm -Encoding UTF8 -NoNewline; 'classic renamed' } else { 'classic name: ' + ([regex]::Match($j,'"Name":\s*"[^"]*"').Value) }
$new = Get-ChildItem "$Root\deck\profile-src" -Directory | Select-Object -First 1
if (Test-Path "$pv\$($new.Name)") { Move-Item "$pv\$($new.Name)" "$bk\$($new.Name)-prev" -Force }
Copy-Item $new.FullName "$pv\$($new.Name)" -Recurse -Force; "installed $($new.Name)"
for ($i=0; $i -lt 20 -and (Get-Process MooseNetDeckHost -ErrorAction SilentlyContinue); $i++) { New-Item -ItemType File -Force "$Root\state\deck-quit" | Out-Null; Start-Sleep 1 }
Remove-Item "$Root\state\deck-quit" -ErrorAction SilentlyContinue
if (Get-Process MooseNetDeckHost -ErrorAction SilentlyContinue) { Move-Item "$bin\MooseNetDeckHost.exe" "$bin\locked-old\MooseNetDeckHost-$(Get-Date -Format HHmmss).exe" -Force } else { Copy-Item "$bin\MooseNetDeckHost.exe" "$bin\MooseNetDeckHost.prev.exe" -Force }
Move-Item "$bin\MooseNetDeckHost.new.exe" "$bin\MooseNetDeckHost.exe" -Force; 'swapped'
Start-Process "$bin\MooseNetDeckHost.exe"; Start-Sleep 20
Get-Content "$Root\logs\deck.log" -Tail 15 | Where-Object { $_ -match 'profiles:|rror|profile ' } | ForEach-Object { $_.Substring(0, [Math]::Min(500, $_.Length)) }
New-Item -ItemType File -Force "$Root\state\deck-dump" | Out-Null; Start-Sleep 5; Get-Content "$Root\state\deck-status.txt" -ErrorAction SilentlyContinue
