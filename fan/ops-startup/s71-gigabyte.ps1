$log = 'B:\MooseNet\node\ops\logs\s71-gigabyte.log'; Start-Transcript -Path $log -Force | Out-Null
try { Stop-Service GigabyteUpdateService -Force -ErrorAction Stop; Set-Service GigabyteUpdateService -StartupType Disabled; "GIGABYTE Update Service: stopped + disabled" } catch { "update svc: $($_.Exception.Message)" }
$entries = Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall','HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall' | ForEach-Object { Get-ItemProperty $_.PSPath } | Where-Object { $_.DisplayName -in @('APP Center','@BIOS') }
foreach ($e in $entries) {
  $u = "" + $e.UninstallString; "== $($e.DisplayName): $u"
  if ($u -match '^(?i)msiexec') { $guid = [regex]::Match($u, '\{[0-9A-F-]+\}').Value; Start-Process msiexec.exe -ArgumentList "/x $guid" -WindowStyle Normal; "opened MSI uninstall $guid" }
  else { $m = [regex]::Match($u, '^"([^"]+)"\s*(.*)$'); if ($m.Success) { Start-Process $m.Groups[1].Value -ArgumentList $m.Groups[2].Value -WindowStyle Normal } else { Start-Process $u -WindowStyle Normal }; "opened uninstaller" }
  Start-Sleep 3
}
"done"; Stop-Transcript | Out-Null
