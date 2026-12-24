# Options only a launcher may set (--dangerously-skip-permissions, --add-dir), from the page to the arguments Claude receives.
# claude is a .cmd wrapper like the one of npm, so cmd.exe reads the arguments again; tests\fake-claude-echo.js records them.
#   powershell -NoProfile -File scripts\test-launcher-options.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$folder = New-ScratchFolder "launcher-options"
foreach ($name in "setlist app", "shared assets", "tour-2027", "a&mkdir PWNED", "it's (x86) & mkdir PWNED2") {
  New-Item -ItemType Directory -Force (Join-Path $folder $name) | Out-Null
}
New-DemoFile $folder "notes.txt" "not a folder"

$wrapper = Join-Path $RepoRoot ".test-profile\launcheroptions\bin\claude.cmd"
if ($wrapper -match " ") { throw "The path of the stand-in claude must have no spaces: it is typed unquoted into PowerShell" }
$test = New-WindowTest -Name launcheroptions -OwnTranscripts -Shots $Shots -Config @{
  notifyOnIdle = $false
  help = @{ tourDone = $true }
  claude = @{ command = $wrapper }
}
New-Item -ItemType Directory -Force (Split-Path -Parent $wrapper) | Out-Null
Set-Content -Encoding ASCII $wrapper "@node `"$(Join-Path $TestsFolder 'fake-claude-echo.js')`" %*"
try {
  Start-TestWindow $test -Cwd $folder
  $log = Join-Path $test.Data "local\logs\launcher-audit.log"
  Invoke-WindowTest $test "test-launcher-options-ui.js" @("--fx", $folder, "--proj", $test.Transcripts, "--log", $log)
} finally {
  Stop-TestWindow $test
}
$created = @(Get-ChildItem -Recurse -Directory -Filter "PWNED*" $folder) + @(Get-ChildItem -Directory -Filter "PWNED*" $env:USERPROFILE)
Write-CheckResult "a hostile folder name never ran a command" ($created.Count -eq 0) (($created | ForEach-Object { $_.FullName }) -join ", ")
Complete-WindowTest "LAUNCHER OPTIONS"
