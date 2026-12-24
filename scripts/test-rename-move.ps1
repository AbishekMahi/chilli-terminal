# Renaming and moving sessions and groups in every tab position, wide and narrow.
#   powershell -NoProfile -File scripts\test-rename-move.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = New-ScratchFolder "rename-move"
$test = New-WindowTest -Name renamemove -Config @{ notifyOnIdle = $false; help = @{ tourDone = $true } } -Shots $Shots
try {
  Start-TestWindow $test -Cwd $folder
  Invoke-WindowTest $test "test-rename-move-ui.js" @("--fx", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "RENAME AND MOVE"
