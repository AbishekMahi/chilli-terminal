# The small notice at the edge of the window, wide and narrow.
#   powershell -NoProfile -File scripts\test-toast.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name toast -FakeClaude "fake-claude.js" -Config @{ help = @{ tourDone = $true } } -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-toast-ui.js" @("--tag", "1400")
  Set-TestWindowSize $test 400 860
  Start-QuietSleep 2
  Invoke-WindowTest $test "test-toast-ui.js" @("--tag", "400")
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "TOAST"
