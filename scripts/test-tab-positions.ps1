# The tab strip on each side with a split, the explorer and the viewer; the read-only view of scripts; split zoom.
#   powershell -NoProfile -File scripts\test-tab-positions.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = New-ScratchFolder "tab-positions"
$test = New-WindowTest -Name tabpositions -Renderer dom -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-tab-positions-ui.js" (@("--phase", "main") + "--fx", $folder)
  # The window closes, the session host keeps the sessions.
  Close-TestWindow $test
  Start-TestWindow $test
  Invoke-WindowTest $test "test-tab-positions-ui.js" (@("--phase", "reopen") + "--fx", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "TAB POSITIONS"
