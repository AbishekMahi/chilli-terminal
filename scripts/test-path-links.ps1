# File paths in the terminal: links, the hover card, folders in the viewer and the page theme.
#   powershell -NoProfile -File scripts\test-path-links.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = Join-Path (New-ScratchFolder "path-links") "setlist-app"
$previews = Join-Path $folder "exports\previews"
New-Item -ItemType Directory -Force (Join-Path $previews "festival-season-2026-headliners-and-support-acts\final-running-order") | Out-Null
Copy-Item (Join-Path $RepoRoot "web\assets\logo-256.png") (Join-Path $previews "poster-draft.png")
New-DemoFile $previews "running-order.md" "# Running order`r`n1. Opening act 19:00`r`n2. Headliner 21:00"
New-DemoFile $folder "exports\tour-2026.csv" "date,city,venue`r`n2026-01-10,Chennai,Music Academy"
$test = New-WindowTest -Name pathlinks -Config @{ notifyOnIdle = $false; help = @{ tourDone = $true } } -Shots $Shots
try {
  Start-TestWindow $test -Cwd $folder
  Invoke-WindowTest $test "test-path-links-ui.js" @("--fx", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "PATH LINKS"
