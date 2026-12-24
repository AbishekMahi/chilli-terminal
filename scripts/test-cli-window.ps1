# chilli-cli next to an open window: its sessions become tabs, sizes, typing, and after the window was opened again.
#   powershell -NoProfile -File scripts\test-cli-window.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$test = New-WindowTest -Name cli -NeedsCli -Shots $Shots -Config @{ help = @{ tourDone = $true }; agent = @{ uiControl = $true } }
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-cli-window-ui.js" @("--phase", "main")
  # The window ends without a goodbye; the session host keeps the sessions.
  foreach ($window in @(Get-ChilliProcess $test.Exe "Window")) { Stop-Process -Id $window.ProcessId -Force }
  Start-QuietSleep 2
  Start-TestWindow $test
  Invoke-WindowTest $test "test-cli-window-ui.js" @("--phase", "reopen")
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "CLI WINDOW"
