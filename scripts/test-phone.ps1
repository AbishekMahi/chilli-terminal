# Phone access: the page in phone-sized headless browsers against an isolated window. Only this PC, no address on the internet.
# The browsers come from playwright-core: PW_CORE is its folder when Node cannot find it, PW_EXE one Chromium program.
#   powershell -NoProfile -File scripts\test-phone.ps1 [-Shots <folder>] [-Browsers chromium,webkit,firefox]
param([string]$Shots = "", [string[]]$Browsers = @("chromium", "webkit", "firefox"))
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$wanted = @($Browsers -split ",")
# PW_EXE is a Chromium program, so it must not be used for the other two.
$chromium = "$env:PW_EXE"
$env:PW_EXE = ""
$finder = @'
let browsers;
try { browsers = require(process.env.PW_CORE || 'playwright-core'); } catch { process.exit(0); }
for (const name of process.argv.slice(1)) {
  try { if (require('fs').existsSync(browsers[name].executablePath())) console.log(name); } catch { }
}
'@
$installed = @(& node -e $finder @wanted)
if ($chromium -and $installed -notcontains "chromium") { $installed = @("chromium") + $installed }
if ($installed -notcontains "chromium") {
  Write-Host "PHONE: FAIL: no Chromium for playwright-core (set PW_CORE or PW_EXE)"
  exit 1
}
foreach ($name in $wanted) {
  if ($installed -notcontains $name) { Write-Host "not installed, skipped: $name" }
}

$test = New-WindowTest -Name phone -FakeClaude "fake-claude.js" -OwnTranscripts -Shots $Shots
try {
  Start-TestWindow $test
  Invoke-WindowTest $test "test-remote-http.js"
  Invoke-WindowTest $test "test-remote-http.js" @("--phase", "audit")
  foreach ($name in $installed) {
    $env:PW_EXE = if ($name -eq "chromium") { $chromium } else { "" }
    Invoke-WindowTest $test "test-phone-ui.js" @("--browser", $name)
  }
  $env:PW_EXE = $chromium
  Invoke-WindowTest $test "test-phone-answers.js" @("--work", $test.Work)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "PHONE"
