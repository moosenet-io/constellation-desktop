# Build FanCtl, FanApp and FanMon with the in-box .NET Framework 4.x C# compiler. Needs vendor\lhm\LibreHardwareMonitorLib.dll (v0.9.6) in <root>\bin.
param([string]$Root = 'B:\MooseNet\fan')
$bin = "$Root\bin"; $csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'; $fx = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
& $csc /nologo /target:exe /platform:x64 /optimize+ /out:"$bin\FanCtl.exe" /r:"$bin\LibreHardwareMonitorLib.dll" /r:System.ServiceProcess.dll "$Root\src\FanCtl.cs"
& $csc /nologo /target:exe /platform:x64 /optimize+ /out:"$bin\FanMon.exe" /r:"$bin\LibreHardwareMonitorLib.dll" "$Root\src\FanMon.cs"
& $csc /nologo /target:winexe /platform:x64 /optimize+ /win32icon:"$Root\assets\fan-cool.ico" /out:"$bin\FanApp.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:"$fx\System.Windows.Forms.DataVisualization.dll" /r:System.Core.dll "$Root\src\FanApp.cs" "$Root\src\FanWidget.cs"
& $csc /nologo /target:winexe /platform:x64 /optimize+ /win32icon:"$Root\assets\fan-cool.ico" /out:"$bin\MooseNetLight.exe" /r:"$bin\HidSharp.dll" /r:System.Core.dll /r:System.Drawing.dll "$Root\src\Light.cs" "$Root\src\RamDev.cs" "$Root\src\GpuDev.cs"
& $csc /nologo /target:winexe /platform:x64 /optimize+ /win32icon:"$Root\assets\fan-cool.ico" /out:"$bin\MooseNetInput.exe" /r:"$bin\HidSharp.dll" /r:System.Core.dll "$Root\src\PadEngine.cs"
& $csc /nologo /target:exe /platform:x64 /out:"$bin\RazerTool.exe" /r:"$bin\HidSharp.dll" "$Root\src\RazerTool.cs"
& $csc /nologo /target:exe /platform:x64 /out:"$bin\RawSpy.exe" /r:System.Windows.Forms.dll "$Root\src\RawSpy.cs"
