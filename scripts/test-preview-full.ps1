# Every command of "chilli-cli preview" against real pages, and the tabs after a restart of the window.
#   powershell -NoProfile -File scripts\test-preview-full.ps1
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name preview -NeedsCli
function Invoke-Phase([string]$Phase) {
  Invoke-WindowTest $test "test-preview-full-ui.js" @("--phase", $Phase, "--cli", $test.Cli, "--work", $test.Work)
}
try {
  Start-TestWindow $test -Cwd $test.Work
  Invoke-Phase "all"
  Close-TestWindow $test
  Start-TestWindow $test
  Invoke-Phase "again"
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "PREVIEW FULL"
