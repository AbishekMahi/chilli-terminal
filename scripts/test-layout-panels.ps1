# Tab strip, splits, the Activity view, the editor and the Changes panel together.
#   powershell -NoProfile -File scripts\test-layout-panels.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = New-ScratchFolder "layout-panels"
$test = New-WindowTest -Name layoutpanels -FakeClaude "fake-claude.js" -OwnTranscripts -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-layout-panels-ui.js" (@("--phase", "main") + "--fx", $folder + "--projects", $test.Transcripts)
  # The window closes, the session host keeps the sessions.
  Close-TestWindow $test
  Start-TestWindow $test
  Invoke-WindowTest $test "test-layout-panels-ui.js" (@("--phase", "reopen") + "--fx", $folder + "--projects", $test.Transcripts)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "LAYOUT PANELS"
