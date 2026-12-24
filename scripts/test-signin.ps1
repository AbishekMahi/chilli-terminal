# Staying signed in to a site in the preview: kept, shown, deleted, also after a crash in the middle of deleting.
#   powershell -NoProfile -File scripts\test-signin.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$sitePort = 9584
$test = New-WindowTest -Name browser -Renderer dom -Shots $Shots
$env:CHILLI_TEST_OPENLOG = Join-Path $test.Data "opened.txt"
$env:CHILLI_TEST_COOKIES = Join-Path $test.Data "cookies-export.txt"

function Invoke-Phase([string]$Phase) {
  Invoke-WindowTest $test "test-signin-ui.js" @("--phase", $Phase, "--site", "http://127.0.0.1:$sitePort")
}

$site = Start-Process node -ArgumentList "`"$(Join-Path $TestsFolder 'login-server.js')`"", $sitePort -PassThru -WindowStyle Hidden
try {
  Start-TestWindow $test -Width 1440
  Invoke-Phase "main"
  # The window closes with the preview open.
  Close-TestWindow $test
  Start-TestWindow $test -Width 1440
  Invoke-Phase "reopen"
  Close-TestWindow $test
  # What a crash in the middle of deleting leaves behind.
  Set-Content (Join-Path $test.Data "local\preview-signins.delete") ""
  Start-TestWindow $test -Width 1440
  Invoke-Phase "crashed"
  Set-TestWindowSize $test 400 860
  Start-QuietSleep 2
  Invoke-Phase "narrow"
} finally {
  Stop-Tree $site.Id
  Stop-TestWindow $test
}
Complete-WindowTest "SIGN-IN"
