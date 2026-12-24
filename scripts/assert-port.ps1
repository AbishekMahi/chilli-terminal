# Checks that the test port belongs only to the one test window of -Exe, so that a test never drives another window by mistake.
#   powershell -NoProfile -File scripts\assert-port.ps1 -Exe <out\Chilli.exe> -Port 9381 [-Free]
#   -Free: only check that nothing listens on the port yet (before the window is started).
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [Parameter(Mandatory = $true)][int]$Port,
  [switch]$Free
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$Exe = [IO.Path]::GetFullPath($Exe)
$listeners = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
if ($Free) {
  if ($listeners.Count) { throw "Port $Port is already in use (process $($listeners[0].OwningProcess))" }
  return
}

$windows = @(Get-CimInstance Win32_Process -Filter "Name='Chilli.exe'" |
  Where-Object { $_.ExecutablePath -ieq $Exe -and $_.CommandLine -notmatch "--daemon" })
if ($windows.Count -ne 1) { throw "Expected exactly one test window from $Exe, found $($windows.Count)" }
if (-not $listeners.Count) { throw "Nothing listens on port $Port" }
foreach ($listener in $listeners) {
  $process = Get-CimInstance Win32_Process -Filter "ProcessId=$($listener.OwningProcess)"
  if (-not $process -or $process.ParentProcessId -ne $windows[0].ProcessId) {
    throw "Port $Port is not this test window's (process $($listener.OwningProcess))"
  }
}
Write-Host "Port $Port belongs to test window $($windows[0].ProcessId)"
