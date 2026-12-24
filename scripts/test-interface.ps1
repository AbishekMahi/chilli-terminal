# Tooltips, menus, the session list and palette by keyboard, settings, notifications, contrast, many sessions.
#   powershell -NoProfile -File scripts\test-interface.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = Join-Path (New-ScratchFolder "interface") "webshop"
New-Item -ItemType Directory -Force (Join-Path $folder "tests") | Out-Null
New-DemoFile $folder "README.md" "# Webshop`r`n`r`nA small sample project."
New-DemoFile $folder "src\cart.js" "export const total = items => items.reduce((sum, item) => sum + item.price * item.qty, 0);"
New-DemoFile $folder "docs\checkout-notes.md" "# Checkout notes`r`n`r`n- VAT is added in the last step"
New-DemoFile $folder "docs\prices.csv" "name,price,qty`r`nMug,12.50,2`r`nPoster,18.00,1"
New-DemoFile $folder "deploy.ps1" "Write-Host 'deploy'"
Copy-Item (Join-Path $RepoRoot "web\assets\logo-256.png") (Join-Path $folder "docs\logo.png")
$test = New-WindowTest -Name interface -FakeClaude "fake-claude.js" -OwnTranscripts -Config @{ startDir = $folder; help = @{ tourDone = $true } } -Shots $Shots
try {
  Start-TestWindow $test -Width 1440
  Invoke-WindowTest $test "test-interface-ui.js" @("--demo", $folder)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "INTERFACE"
