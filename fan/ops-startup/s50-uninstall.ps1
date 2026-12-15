# Uninstall the apps MooseNet has replaced (operator asked 2026-12-06 16:01 PT). Deck runtime copied to B:\MooseNet\fan\deck-runtime first.
$log = 'B:\MooseNet\node\ops\logs\s50-uninstall.log'; Start-Transcript -Path $log -Force | Out-Null
function Un($name, $file, $argl, $wait) {
  "== $name"; try { $p = Start-Process -FilePath $file -ArgumentList $argl -PassThru -WindowStyle Hidden
    if ($p.WaitForExit($wait * 1000)) { "exit code $($p.ExitCode)" } else { "still running after $wait s (installer window may need a click)" } } catch { "failed: $($_.Exception.Message)" }
}
# stop running pieces first (by name, vendor apps only)
foreach ($pn in 'StreamDeck','ElgatoAudioControlServer','ElgatoAudioControlServerWatcher','RazerAppEngine','RazerCortex','SignalRgb','SignalRgbLauncher') { Get-Process -Name $pn -ErrorAction SilentlyContinue | ForEach-Object { try { Stop-Process -Id $_.Id -Force; "stopped $pn $($_.Id)" } catch { } } }
Un 'Elgato Stream Deck' 'msiexec.exe' '/x {FD329464-01A3-4C4E-8F6D-D762207F1C78} /qn /norestart /l*v B:\MooseNet\node\ops\logs\streamdeck-uninstall-msi.log' 300
Un 'Razer Cortex' 'C:\Windows\Installer\Razer\installer2\App\RazerInstaller.exe' '/uninstall true' 300
Un 'Razer Synapse + Chroma' 'C:\WINDOWS\Installer\Razer\Installer2\App\RazerInstaller.exe' '/uninstall true' 300
"== remaining entries"
Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall','HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall' | ForEach-Object { $q = Get-ItemProperty $_.PSPath; if ($q.DisplayName -match 'Razer|Elgato|Stream Deck|Cortex|Chroma') { "  still installed: $($q.DisplayName)" } }
"done"; Stop-Transcript | Out-Null
