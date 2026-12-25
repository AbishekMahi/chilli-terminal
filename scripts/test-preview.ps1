# The preview of a local site, with the engine shared with the window and with its own.
#   powershell -NoProfile -File scripts\test-preview.ps1 [-Shots <folder>] [-Memory] [-Only shared|separate|sessions]
# -Memory also checks that closed previews give their memory back (two minutes for each engine).
param([string]$Shots = "", [switch]$Memory, [ValidateSet("", "shared", "separate", "sessions")][string]$Only = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$sitePort = 9412
function Invoke-Phase($Test, [string]$Phase, [string]$Engine) {
  Invoke-WindowTest $Test "test-preview-ui.js" @("--phase", $Phase, "--site", "http://127.0.0.1:$sitePort", "--engine", $Engine)
}

$site = Start-Process node -ArgumentList "`"$(Join-Path $TestsFolder 'preview-server.js')`"", $sitePort -PassThru -WindowStyle Hidden
try {
  if ($Only -in "", "sessions") {
    $test = New-WindowTest -Name preview -Shots $Shots
    try {
      Start-TestWindow $test
      Invoke-WindowTest $test "test-preview-sessions-ui.js" @("--site", "http://127.0.0.1:$sitePort")
    } finally {
      Stop-TestWindow $test
    }
  }
  foreach ($engine in "shared", "separate") {
    if ($Only -and $Only -ne $engine) { continue }
    $test = New-WindowTest -Name preview -Shots $Shots -Config @{ preview = @{ engine = $engine } }
    try {
      Start-TestWindow $test
      if ($Memory) { Invoke-Phase $test "ram" $engine }
      Invoke-Phase $test "smoke" $engine
      if ($engine -eq "shared") {
        Set-TestWindowSize $test 420 860
        Start-QuietSleep 2
        Invoke-Phase $test "narrow" $engine
      }
    } finally {
      Stop-TestWindow $test
    }
  }
} finally {
  Stop-Tree $site.Id
}
Complete-WindowTest "PREVIEW"
