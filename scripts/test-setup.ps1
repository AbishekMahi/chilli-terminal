# The setup program: install, update while a session runs, go back, repair, uninstall, the plain zip. Everything is redirected
# into a scratch folder. Builds two setup files first, unless -NoBuild says they are there.
#   powershell -NoProfile -File scripts\test-setup.ps1 [-Shots <folder>] [-NoBuild]
param([string]$Shots = "", [switch]$NoBuild, [string]$OldVersion = "1.5.0", [string]$NewVersion = "1.5.1")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

function Get-SetupProcess {
  $folder = Join-Path $env:PUBLIC "chilli-setup-test\*"
  return @(Get-CimInstance Win32_Process -Filter "Name='Chilli.exe'" | Where-Object { $_.ExecutablePath -like $folder })
}

if (@(Get-SetupProcess).Count) { throw "A setup test is already running" }
$oldFolder = Join-Path $RepoRoot "out-setup-old"
$newFolder = Join-Path $RepoRoot "out-setup-new"
if (-not $NoBuild) {
  while ((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory -lt 3MB) {   # the value is in KB: 3 GB
    Write-Host "Waiting for 3 GB of free memory"
    Start-Sleep -Seconds 30
  }
  & (Join-Path $PSScriptRoot "build-release.ps1") -Version $OldVersion -Out $oldFolder
  & (Join-Path $PSScriptRoot "build-release.ps1") -Version $NewVersion -Out $newFolder
}
$arguments = @(
  (Join-Path $TestsFolder "test-setup-ui.js"), "--v1", $OldVersion, "--v2", $NewVersion,
  "--old", (Join-Path $oldFolder "Chilli-$OldVersion-Setup.exe"),
  "--new", (Join-Path $newFolder "Chilli-$NewVersion-Setup.exe"),
  "--zip", (Join-Path $oldFolder "Chilli-$OldVersion-win-x64.zip")
)
if ($Shots) { $arguments += "--shots", $Shots }
try {
  Invoke-Quiet "node.exe" $arguments
  if ($LASTEXITCODE) { $script:windowTestFailed = $true }
} finally {
  foreach ($left in @(Get-SetupProcess)) { Stop-Tree $left.ProcessId }
}
Complete-WindowTest "SETUP"
