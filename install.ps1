# Pulse — install (per user, no admin needed)
$ErrorActionPreference = 'Stop'

$here = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Pulse'
$exe  = Join-Path $here 'Pulse.exe'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

Write-Host ''
Write-Host '  Pulse — a clean hardware monitor' -ForegroundColor Cyan
Write-Host ''

if (-not (Test-Path $exe)) {
    if (Test-Path $csc) {
        Write-Host '  Building from source...'
        & $csc /nologo /target:winexe /optimize+ /out:$exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll (Join-Path $here 'src\Pulse.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    } else {
        throw 'Pulse.exe not found and no C# compiler available.'
    }
}

Get-Process Pulse -ErrorAction SilentlyContinue | Stop-Process -Force

New-Item -ItemType Directory -Force -Path $dest | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $dest 'fonts') | Out-Null

Copy-Item $exe $dest -Force
if (Test-Path (Join-Path $here 'fonts')) {
    Get-ChildItem (Join-Path $here 'fonts') -Filter *.ttf | ForEach-Object { Copy-Item $_.FullName (Join-Path $dest 'fonts') -Force }
}
Copy-Item (Join-Path $here 'watch.ps1') $dest -Force

Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Pulse' -Value ('"' + (Join-Path $dest 'Pulse.exe') + '"')

$watch = Join-Path $dest 'watch.ps1'
$arg = '-NoProfile -WindowStyle Hidden -File "' + $watch + '"'
$act = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $arg
$trg = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 3) -RepetitionDuration (New-TimeSpan -Days 3650)
$set = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 2)
$prn = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName 'PulseWatchdog' -Action $act -Trigger $trg -Settings $set -Principal $prn -Force | Out-Null

Start-Process (Join-Path $dest 'Pulse.exe')

Write-Host '  Installed to ' -NoNewline
Write-Host $dest -ForegroundColor Green
Write-Host '  Starts with Windows. A watchdog restarts it if it ever stops.'
Write-Host ''
Write-Host '  Uninstall: .\uninstall.ps1' -ForegroundColor DarkGray
Write-Host ''
