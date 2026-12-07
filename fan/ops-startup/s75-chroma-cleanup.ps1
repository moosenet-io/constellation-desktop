$log = 'B:\MooseNet\node\ops\logs\s75-chroma-cleanup.log'; Start-Transcript -Path $log -Force | Out-Null
$arch = 'B:\MooseNet\rgb\razer-backup\chroma-sdk-removed-1206'; New-Item -ItemType Directory -Force -Path $arch | Out-Null
$svcs = 'Razer Chroma SDK Diagnostic Service','Razer Chroma SDK Server','Razer Chroma SDK Service','Razer Chroma Stream Server'
foreach ($s in $svcs) {
  reg export "HKLM\SYSTEM\CurrentControlSet\Services\$s" "$arch\svc-$($s -replace ' ','_').reg" /y | Out-Null
  try { Stop-Service $s -Force -ErrorAction SilentlyContinue } catch { }
  $r = & sc.exe delete "$s" 2>&1; "delete service ${s}: $r"
}
foreach ($d in 'C:\Program Files (x86)\Razer Chroma SDK','C:\Program Files (x86)\Razer','C:\Program Files\Razer') {
  if (Test-Path $d) { $dest = Join-Path $arch ((Split-Path $d -Parent).Replace(':','').Replace('\','_') + '_' + (Split-Path $d -Leaf))
    try { robocopy $d $dest /E /MOVE /NFL /NDL /NJH /NJS /NP | Out-Null; if (Test-Path $d) { Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue }; "moved $d -> $dest (exists after: $(Test-Path $d))" } catch { "move ${d}: $($_.Exception.Message)" } }
}
"done"; Stop-Transcript | Out-Null
