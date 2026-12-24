# Find, notifications, copying, typing with an input method, workspaces, the tab strip and folder watching.
#   powershell -NoProfile -File scripts\test-terminal-features.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

foreach ($file in "test-terminal-features-ui.js", "test-workspaces-ui.js", "test-tab-strip-ui.js", "test-folder-watch-ui.js") {
  $test = New-WindowTest -Name features -FakeClaude "fake-claude.js" -OwnTranscripts -Shots $Shots
  try {
    Start-TestWindow $test
    Write-Host "== $file"
    Invoke-WindowTest $test $file
  } finally {
    Stop-TestWindow $test
  }
}
Complete-WindowTest "TERMINAL FEATURES"
