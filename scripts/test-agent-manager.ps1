# One agent starts, reads and answers others with chilli-cli, all switches on.
#   powershell -NoProfile -File scripts\test-agent-manager.ps1 [-Shots <folder>] [-Exe <Chilli.exe of another build>]
param([string]$Shots = "", [string]$Exe = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$agent = @{ uiControl = $true; uiType = $true; uiAnswer = $true; uiRead = $true }
$test = New-WindowTest -Name agentmanager -FakeClaude "fake-claude-perm.js" -Config @{ agent = $agent } -NeedsCli -Exe $Exe -Shots $Shots
try {
  Start-TestWindow $test -Cwd $test.Work -Width 1440
  Invoke-WindowTest $test "test-agent-manager-ui.js" @("--work", $test.Work, "--data", $test.Data, "--cli", $test.Cli, "--narrow", "1")
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "AGENT MANAGER"
