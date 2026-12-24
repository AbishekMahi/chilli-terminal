# The task queue with a stand-in agent (tests\fake-claude-queue.js), also after the window was closed and opened again.
#   powershell -NoProfile -File scripts\test-queue.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name queue -FakeClaude "fake-claude-queue.js" -Shots $Shots -Config @{ notify = @{ toast = $false } }
try {
  Start-TestWindow $test -Cwd $test.Work -Width 1440
  Invoke-WindowTest $test "test-queue-ui.js" @("--work", $test.Work, "--phase", "1")
  # The window closes, the session host keeps the sessions.
  Close-TestWindow $test
  Start-TestWindow $test -Cwd $test.Work -Width 1440
  Invoke-WindowTest $test "test-queue-ui.js" @("--work", $test.Work, "--phase", "2")
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "QUEUE"
