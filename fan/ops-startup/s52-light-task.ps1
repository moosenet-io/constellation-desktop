$log = 'B:\MooseNet\node\ops\logs\s52-light-task.log'; Start-Transcript -Path $log -Force | Out-Null
$a = New-ScheduledTaskAction -Execute 'B:\MooseNet\fan\bin\MooseNetLight.exe' -WorkingDirectory 'B:\MooseNet\fan\bin'
$t = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$p = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest
$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4
Register-ScheduledTask -TaskPath '\MooseNet\' -TaskName 'Light' -Action $a -Trigger $t -Principal $p -Settings $s -Description 'MooseNet lighting engine (elevated for RAM SMBus)' -Force | Out-Null
"task: " + (Get-ScheduledTask -TaskPath '\MooseNet\' -TaskName 'Light').State
"done"; Stop-Transcript | Out-Null
