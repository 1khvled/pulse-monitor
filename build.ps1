$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$out = Join-Path $here 'Pulse.exe'
$src = Join-Path $here 'src\Pulse.cs'
& $csc /nologo /target:winexe /optimize+ /out:$out /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll $src
if ($LASTEXITCODE -eq 0) { Write-Host 'Built Pulse.exe' -ForegroundColor Green }
