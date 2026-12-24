# The Activity view with a long transcript of the stand-in Claude (tests\fake-claude.js).
#   powershell -NoProfile -File scripts\test-activity.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$env:FAKE_CLAUDE_BULK = "700"
$folder = Join-Path (New-ScratchFolder "activity") "setlist-app"
New-Item -ItemType Directory -Force $folder | Out-Null
$test = New-WindowTest -Name activity -FakeClaude "fake-claude.js" -OwnTranscripts -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-activity-ui.js" @("--fx", $folder, "--projects", $test.Transcripts)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "ACTIVITY"
