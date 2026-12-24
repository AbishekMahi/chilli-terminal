# Split panes: use, after the window was opened again, after all sessions ended.
#   powershell -NoProfile -File scripts\test-splits.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name splits -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-splits-ui.js" @("--phase", "core")
  # The window closes, the session host keeps the sessions.
  Close-TestWindow $test
  Start-TestWindow $test
  Invoke-WindowTest $test "test-splits-ui.js" @("--phase", "restored")
  # All sessions end: the next start restores the layout from tabs.json.
  Stop-TestWindow $test
  Start-TestWindow $test
  Invoke-WindowTest $test "test-splits-ui.js" @("--phase", "stopped")
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "SPLITS"
