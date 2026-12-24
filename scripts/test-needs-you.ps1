# The list of sessions that wait for the user, with stand-in agents (tests\fake-agent.js) that are named claude.exe and codex.exe.
#   powershell -NoProfile -File scripts\test-needs-you.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name needsyou -Shots $Shots
$node = (Get-Command node.exe).Source
Copy-Item $node (Join-Path $test.Work "claude.exe")
Copy-Item $node (Join-Path $test.Work "codex.exe")
Copy-Item (Join-Path $TestsFolder "fake-agent.js") $test.Work
try {
  Start-TestWindow $test -Cwd $test.Work -Width 1440
  Invoke-WindowTest $test "test-needs-you-ui.js" @("--work", $test.Work)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "NEEDS YOU"
