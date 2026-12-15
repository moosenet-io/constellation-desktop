# Build every MooseNet fan/light/input/deck binary into *.new.exe (no swaps). Usage: build-all.ps1 [-Root B:\MooseNet\fan]
param([string]$Root = 'B:\MooseNet\fan', [string[]]$Only = @(), [switch]$NoSign)
$bin = "$Root\bin"; $csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'; $fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'; $ico = "$Root\assets\fan-cool.ico"
$fxFiles = @("$Root\src\CanvasFx.cs", "$Root\src\FxExtra.cs") + (Get-ChildItem "$Root\src\fx" -Filter *.cs -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
$jobs = [ordered]@{
  'MooseNetLight' = @('/target:winexe', "/r:$bin\HidSharp.dll", '/r:System.Core.dll', '/r:System.Management.dll', '/r:System.Drawing.dll', "$Root\src\Light.cs", "$Root\src\RamDev.cs", "$Root\src\GpuDev.cs", "$Root\src\GpuDirector.cs", "$Root\src\AppSets.cs", "$Root\src\DeckCanvas.cs") + $fxFiles
  'FanApp'        = @('/target:winexe', '/nowarn:169,649', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', "/r:$fx\System.Windows.Forms.DataVisualization.dll", '/r:System.Core.dll', "$Root\src\FanApp.cs", "$Root\src\FanWidget.cs", "$Root\src\FanFlyout.cs")
  'MooseNetInput' = @('/target:winexe', "/r:$bin\HidSharp.dll", '/r:System.Core.dll', "$Root\src\PadEngine.cs", "$Root\src\PadHook.cs")
  'MooseNetDeck'  = @('/target:winexe', '/main:DeckEngine', "/r:$bin\HidSharp.dll", '/r:System.Core.dll', '/r:System.Drawing.dll', "$Root\src\DeckEngine.cs", "$Root\src\PadEngine.cs", "$Root\src\PadHook.cs")
  'MooseNetDeckHost' = @('/target:winexe', '/main:DeckHost', "/r:$bin\HidSharp.dll", '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', "/r:$fx\System.Web.Extensions.dll", "/r:$fx\WPF\PresentationCore.dll", "/r:$fx\WPF\WindowsBase.dll", '/r:System.Xaml.dll', "$Root\src\DeckHost.cs", "$Root\src\DeckGadget.cs", "$Root\src\ConstellationPc.cs", "$Root\src\SvgLite.cs", "$Root\src\DeckCanvas.cs", "$Root\src\DeckNative.cs", "$Root\src\HueNative.cs", "$Root\src\SpotifyNative.cs", "$Root\src\DeckMedia.cs", "$Root\src\StreamNative.cs", "$Root\src\FlightShow.cs", "$Root\src\Constellation.cs", "$Root\src\ConstellationDesk.cs", "$Root\src\ConstellationApps.cs", "$Root\src\TwitchNative.cs", "$Root\src\ShowRunner.cs", '/r:System.Xml.dll', "$Root\src\PadEngine.cs", "$Root\src\PadHook.cs")
  'SsTool'        = @('/target:exe', "/r:$bin\HidSharp.dll", '/r:System.Core.dll', "$Root\src\SsTool.cs")
}
foreach ($k in $jobs.Keys) {
  if ($Only.Count -and $Only -notcontains $k) { continue }
  $a = @('/nologo', '/platform:x64', '/optimize+', "/win32icon:$ico", "/out:$bin\$k.new.exe") + $jobs[$k]
  & $csc @a 2>&1 | Where-Object { $_ -match 'error' }
  $rc = $LASTEXITCODE; "$k rc=$rc"
  # 2026-12-10: every build output is signed (MooseNet Code Signing). Unsigned fresh builds get quarantined by Bitdefender.
  if ($rc -eq 0 -and -not $NoSign) { & powershell -NoProfile -ExecutionPolicy Bypass -File 'B:\MooseNet\node\signing\sign.ps1' "$bin\$k.new.exe" }
}
