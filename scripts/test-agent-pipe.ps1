# The pipe on which an agent controls the window: switched off, switched on, a narrow window, cmd.exe as the shell.
#   powershell -NoProfile -File scripts\test-agent-pipe.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

function Invoke-Phase($Test, [string]$Phase) {
  Invoke-WindowTest $Test "test-agent-pipe-ui.js" @("--phase", $Phase, "--work", $Test.Work, "--data", $Test.Data)
}

$agent = @{ uiControl = $true; uiScreenshot = $true }
$off = @{ uiControl = $false; uiScreenshot = $false }   # both are on unless the user switches them off
$test = New-WindowTest -Name agentpipe -FakeClaude "fake-claude-env.js" -Shots $Shots -Config @{ agent = $off }
try {
  Start-TestWindow $test
  Invoke-Phase $test "off"
} finally {
  Stop-TestWindow $test
}

$test = New-WindowTest -Name agentpipe -FakeClaude "fake-claude-env.js" -Shots $Shots -Config @{ agent = $agent }
try {
  Start-TestWindow $test
  Invoke-Phase $test "on"
  Set-TestWindowSize $test 420 860
  Start-QuietSleep 2
  Invoke-Phase $test "narrow"
} finally {
  Stop-TestWindow $test
}
$pathFile = Join-Path $test.Data "shot-path.txt"
$recorded = Test-Path $pathFile
Write-CheckResult "a screenshot path was recorded" $recorded
if ($recorded) {
  $picture = (Get-Content -Raw $pathFile).Trim()
  Write-CheckResult "the screenshot file is deleted when the window closes" (-not (Test-Path $picture)) $picture
}

$test = New-WindowTest -Name agentpipecmd -FakeClaude "fake-claude-env.js" -Shots $Shots -Config @{ agent = $agent; shell = "cmd.exe" }
try {
  Start-TestWindow $test
  Invoke-Phase $test "cmd"
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "AGENT PIPE"
