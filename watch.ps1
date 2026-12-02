if (-not (Get-Process Pulse -ErrorAction SilentlyContinue)) {
    Start-Process (Join-Path $env:LOCALAPPDATA 'Programs\Pulse\Pulse.exe')
}
