# Web links in the terminal and in the viewer, the built-in browser and what goes to the default browser.
#   powershell -NoProfile -File scripts\test-links.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$sitePort = 9583
$test = New-WindowTest -Name browser -Renderer dom -Shots $Shots -Config @{ help = @{ tourDone = $true }; ui = @{ explorer = $false } }
# Addresses for the default browser go to this file; no browser opens.
$env:CHILLI_TEST_OPENLOG = Join-Path $test.Data "opened.txt"
$site = Start-Process node -ArgumentList "`"$(Join-Path $TestsFolder 'preview-server.js')`"", $sitePort -PassThru -WindowStyle Hidden
try {
  Start-TestWindow $test -Width 1440
  Invoke-WindowTest $test "test-links-ui.js" @("--site", "http://127.0.0.1:$sitePort", "--log", $env:CHILLI_TEST_OPENLOG)
} finally {
  Stop-Tree $site.Id
  Stop-TestWindow $test
}
Complete-WindowTest "LINKS"
