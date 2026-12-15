# Steam friends playtime for the game zone's week widget (ce, 2026-12-15, operator 13:36 PT).
# NOT SCHEDULED: runs only after the operator approves the Infisical read. Secret by NAME only; the value never leaves memory.
# Reads:  Infisical secret (config: fan\config\steam-friends.ini -> secret_path, secret_name) through the pc-dork-slayer identity
#         Steam loginusers.vdf (who is signed in) ; Steam Web API: GetFriendList, GetPlayerSummaries, GetRecentlyPlayedGames
# Writes: fan\state\steam-friends.json (page data, no key) ; fan\state\steam-friends-snap.json (15 days of playtime totals, for per-day deltas)
# Steam only reports friends whose profile and game details are public; private friends are counted but show no playtime.
param([int]$MaxFriends = 40)
$ErrorActionPreference = 'Stop'; $key = $null
$Fan = 'B:\MooseNet\fan'; $Out = Join-Path $Fan 'state\steam-friends.json'; $SnapF = Join-Path $Fan 'state\steam-friends-snap.json'
function Save($o) { $tmp = "$Out.tmp"; [IO.File]::WriteAllText($tmp, ($o | ConvertTo-Json -Depth 8 -Compress)); Move-Item $tmp $Out -Force }
function H($o) { if ($o -is [hashtable]) { return $o }; $h = @{}; if ($o) { foreach ($pp in $o.PSObject.Properties) { $h[$pp.Name] = [int]$pp.Value } }; $h }
function Ini($k, $d) { try { foreach ($l in Get-Content (Join-Path $Fan 'config\steam-friends.ini')) { if ($l -match "^$k=(.*)$") { return $Matches[1].Trim() } } } catch {} $d }
try {
  . 'B:\MooseNet\tools\gitea-sync\PcSyncCommon.ps1'
  $c = Get-PcSyncConfig
  $sec = ConvertTo-SecureString $c.client_secret_dpapi
  $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
  $login = Invoke-RestMethod -Method Post -Uri "$($c.url)/api/v1/auth/universal-auth/login" -ContentType 'application/json' -Body (@{ clientId = $c.client_id; clientSecret = $plain } | ConvertTo-Json) -TimeoutSec 20; $plain = $null
  $sp = Ini 'secret_path' '/pc'; $sn = Ini 'secret_name' 'STEAM_WEB_API_KEY'
  $q = "workspaceId=$([uri]::EscapeDataString($c.project_id))&environment=$([uri]::EscapeDataString($c.environment))&secretPath=$([uri]::EscapeDataString($sp))"
  $key = (Invoke-RestMethod -Method Get -Uri "$($c.url)/api/v3/secrets/raw/$($sn)?$q" -Headers @{ Authorization = "Bearer $($login.accessToken)" } -TimeoutSec 20).secret.secretValue
  if (-not $key) { throw "secret $sn not readable at $sp" }
  # who is signed in to Steam on this PC
  $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam').SteamPath; $vdf = Get-Content -Raw (Join-Path $steam 'config\loginusers.vdf')
  $me = $null; foreach ($m in [regex]::Matches($vdf, '"(\d{17})"\s*\{([^}]*)\}')) { if ($m.Groups[2].Value -match '"MostRecent"\s*"1"') { $me = $m.Groups[1].Value } }
  if (-not $me) { throw 'no signed-in Steam account found' }
  $api = 'https://api.steampowered.com'
  $fl = (Invoke-RestMethod "$api/ISteamUser/GetFriendList/v1/?key=$key&steamid=$me&relationship=friend" -TimeoutSec 20).friendslist.friends
  $ids = @($fl | ForEach-Object { $_.steamid })
  $sum = @(); for ($i = 0; $i -lt $ids.Count; $i += 100) { $sum += (Invoke-RestMethod "$api/ISteamUser/GetPlayerSummaries/v2/?key=$key&steamids=$(($ids[$i..([Math]::Min($i+99,$ids.Count-1))]) -join ',')" -TimeoutSec 20).response.players }
  $sum = $sum | Sort-Object @{ e = { if ($_.gameid) { 0 } elseif ($_.personastate -gt 0) { 1 } else { 2 } } }, @{ e = { -[long]$_.lastlogoff } } | Select-Object -First $MaxFriends
  $today = (Get-Date).ToString('yyyy-MM-dd'); $snap = @{}; try { $j = Get-Content -Raw $SnapF | ConvertFrom-Json; foreach ($p in $j.PSObject.Properties) { $snap[$p.Name] = $p.Value } } catch {}
  $todaySnap = @{}; $friends = @()
  foreach ($p in $sum) {
    $recent = @(); if ($p.communityvisibilitystate -eq 3) { try { $recent = @((Invoke-RestMethod "$api/IPlayerService/GetRecentlyPlayedGames/v1/?key=$key&steamid=$($p.steamid)&count=8" -TimeoutSec 15).response.games) } catch {} }
    $tot = @{}; foreach ($g in $recent) { if ($g) { $tot["$($g.appid)"] = [int]$g.playtime_forever } }; $todaySnap[$p.steamid] = $tot
    $days = @{}; $dates = @($snap.Keys | Where-Object { $_ -lt $today } | Sort-Object)
    $chain = $dates + @($today); for ($k = 1; $k -lt $chain.Count; $k++) {
      $a = if ($chain[$k-1] -eq $today) { $tot } else { H $snap[$chain[$k-1]].$($p.steamid) }; $b = if ($chain[$k] -eq $today) { $tot } else { H $snap[$chain[$k]].$($p.steamid) }
      if ($a.Count -and $b.Count) { $m = 0; foreach ($n in $b.Keys) { if ($a.ContainsKey($n) -and $b[$n] -gt $a[$n]) { $m += $b[$n] - $a[$n] } }; $days[$chain[$k]] = $m } }
    $friends += [ordered]@{ name = $p.personaname; state = [int]$p.personastate; public = ($p.communityvisibilitystate -eq 3); game = $p.gameextrainfo; appid = $p.gameid
      recent = @($recent | Where-Object { $_ } | ForEach-Object { [ordered]@{ appid = "$($_.appid)"; name = $_.name; m2w = [int]$_.playtime_2weeks } }); days = $days }
  }
  $snap[$today] = $todaySnap; $keep = @{}; foreach ($d in ($snap.Keys | Sort-Object | Select-Object -Last 15)) { $keep[$d] = $snap[$d] }
  [IO.File]::WriteAllText("$SnapF.tmp", ($keep | ConvertTo-Json -Depth 6 -Compress)); Move-Item "$SnapF.tmp" $SnapF -Force
  $key = $null
  Save ([ordered]@{ ok = $true; at = [int][double]::Parse((Get-Date -UFormat %s)); count = $ids.Count; friends = $friends; history_days = $keep.Count })
} catch { $msg = $_.Exception.Message; if ($key) { $msg = $msg.Replace($key, '<key>') }; $key = $null; Save ([ordered]@{ ok = $false; at = [int][double]::Parse((Get-Date -UFormat %s)); error = $msg }) }
