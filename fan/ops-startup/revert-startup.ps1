# Undo the 2026-12-06 startup cleanup. Run as admin.
$bk = 'B:\MooseNet\rgb\startup-backup\20261206'
reg import "$bk\hkcu-run.reg"; reg import "$bk\hkcu-startupapproved.reg"
reg import "$bk\hklm-run.reg"; reg import "$bk\hklm-startupapproved.reg"
Get-ChildItem "$bk\startup-folder" -Filter *.lnk | Copy-Item -Destination "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\"
Import-Csv "$bk\services-original.csv" | ForEach-Object { $m = @{Auto='Automatic';Manual='Manual';Disabled='Disabled'}[$_.StartMode]; Set-Service -Name $_.Name -StartupType $m }
Get-ChildItem "$bk\tasks" -Filter *.xml | ForEach-Object { $x = [xml](Get-Content $_.FullName -Raw); $uri = $x.Task.RegistrationInfo.URI; if ($uri) { $path = ($uri.Substring(0, $uri.LastIndexOf('\') + 1)); $name = $uri.Substring($uri.LastIndexOf('\') + 1); Enable-ScheduledTask -TaskPath $path -TaskName $name } }
"reverted - reboot to apply"
