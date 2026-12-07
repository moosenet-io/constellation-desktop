$root = 'B:\MooseNet\audio'; New-Item -ItemType Directory -Force "$root\bin","$root\state" | Out-Null
Copy-Item 'B:\MooseNet\fan\bin\HidSharp.dll' "$root\bin\HidSharp.dll" -Force
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$out = "$root\bin\MooseNetAudio.new.exe"
& $csc /nologo /target:winexe /optimize+ "/win32icon:$root\art\mixer.ico" /out:$out "/r:$root\bin\HidSharp.dll" /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$fx\System.Web.Extensions.dll" "$root\src\AudioCore.cs" "$root\src\AudioApp.cs" "$root\src\AudioUi.cs" 2>&1 | Select-Object -First 30
"rc=$LASTEXITCODE"
