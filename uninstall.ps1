# Pulse — uninstall
$ErrorActionPreference = 'SilentlyContinue'

Get-Process Pulse | Stop-Process -Force
Unregister-ScheduledTask -TaskName 'PulseWatchdog' -Confirm:$false
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Pulse'
Remove-Item (Join-Path $env:LOCALAPPDATA 'Programs\Pulse') -Recurse -Force
if ($args -contains '--all') {
    Remove-Item (Join-Path $env:APPDATA 'Pulse') -Recurse -Force
    Write-Host 'Settings removed too.'
}
Write-Host 'Pulse uninstalled.'
