# chilli-cli, the session host and the window together, above all the rules for typing into a session.
#   powershell -NoProfile -File scripts\test-agent-cli.ps1 [-Shots <folder>] [-Exe <Chilli.exe of another build>]
param([string]$Shots = "", [string]$Exe = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name agentcli -Config @{ help = @{ tourDone = $true }; agent = @{ uiControl = $true; uiScreenshot = $true } } -NeedsCli -Exe $Exe -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-agent-cli-ui.js"
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "AGENT CLI"
