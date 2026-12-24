# The help panel: the first tour, search, links into it from the page and from the command line.
#   powershell -NoProfile -File scripts\test-help.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = Join-Path (New-ScratchFolder "help") "demo-project"
New-DemoFile $folder "README.md" "# Demo project`r`n`r`nA sample folder for the help test."
New-DemoFile $folder "src\app.js" "console.log('hello');"
New-DemoFile $folder "docs\notes.md" "Notes"
$test = New-WindowTest -Name help -FakeClaude "fake-claude.js" -OwnTranscripts -Config @{ startDir = $folder } -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-help-ui.js" @("--phase", "fresh")
  Close-TestWindow $test
  Start-TestWindow $test
  Invoke-WindowTest $test "test-help-ui.js" @("--phase", "main")
  Invoke-ChilliCommand $test @("--action", "help:splits")
  Start-QuietSleep 1
  Invoke-WindowTest $test "test-help-ui.js" @("--phase", "cli")
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "HELP"
