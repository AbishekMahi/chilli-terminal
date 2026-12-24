# The editor while a split is shown, dragging a session from the tab strip onto a pane, unsaved edits.
#   powershell -NoProfile -File scripts\test-split-editor.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = New-ScratchFolder "split-editor"
$test = New-WindowTest -Name spliteditor -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-split-editor-ui.js" (@("--phase", "combo") + "--fx", $folder)
  # The window closes, the session host keeps the sessions.
  Close-TestWindow $test
  Start-TestWindow $test
  Invoke-WindowTest $test "test-split-editor-ui.js" (@("--phase", "reopen") + "--fx", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "SPLIT EDITOR"
