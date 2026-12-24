# "While you were away" and keep awake.
#   powershell -NoProfile -File scripts\test-away.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = New-ScratchFolder "away"
foreach ($name in "setlist-app", "tour-site", "encore-api", "stage-tools") {
  New-Item -ItemType Directory -Force (Join-Path $folder $name) | Out-Null
}
foreach ($name in "stage-tools", "setlist-app") { git -C (Join-Path $folder $name) init -q }
$test = New-WindowTest -Name away -FakeClaude "fake-claude-away.js" -OwnTranscripts -Renderer dom -Shots $Shots
try {
  Start-TestWindow $test -Cwd (Join-Path $folder "stage-tools") -Width 1440
  Invoke-WindowTest $test "test-away-ui.js" @("--fx", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "AWAY"
