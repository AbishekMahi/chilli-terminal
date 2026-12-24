# Keep awake.
#   powershell -NoProfile -File scripts\test-awake.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = New-ScratchFolder "awake"
foreach ($name in "setlist-app", "tour-site", "encore-api", "stage-tools") {
  New-Item -ItemType Directory -Force (Join-Path $folder $name) | Out-Null
}
$test = New-WindowTest -Name awake -FakeClaude "fake-claude-awake.js" -Renderer dom -Shots $Shots
try {
  Start-TestWindow $test -Cwd (Join-Path $folder "stage-tools") -Width 1440
  Invoke-WindowTest $test "test-awake-ui.js" @("--fx", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "AWAKE"
