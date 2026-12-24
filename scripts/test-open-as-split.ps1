# New sessions as a split: the setting and the command line option --split.
#   powershell -NoProfile -File scripts\test-open-as-split.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name opensplit -FakeClaude "fake-claude.js" -OwnTranscripts -Config @{ help = @{ tourDone = $true }; ui = @{ explorer = $false } } -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-open-as-split-ui.js" @("--phase", "page")
  Invoke-WindowTest $test "test-open-as-split-ui.js" @("--phase", "prep")
  Invoke-ChilliCommand $test @("--claude", "--cwd", $env:SystemRoot, "--name", "cli-real", "--split", "right")
  Invoke-WindowTest $test "test-open-as-split-ui.js" @("--phase", "cli")
  Invoke-WindowTest $test "test-open-as-split-ui.js" @("--phase", "prep")
  Invoke-ChilliCommand $test @("--cwd", $env:SystemRoot, "--name", "cli-bad", "--split", "sideways")
  Invoke-WindowTest $test "test-open-as-split-ui.js" @("--phase", "clibad")
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "OPEN AS SPLIT"
