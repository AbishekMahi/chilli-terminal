# The start page, missing agents, an update; the test starts its windows itself.
#   powershell -NoProfile -File scripts\test-start.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

$exe = Join-Path $RepoRoot "out\Chilli.exe"
if (-not (Test-Path $exe)) { throw "Build first: dotnet build app\Chilli.csproj -c Release -o out" }
if (@(Get-ChilliProcess $exe).Count) { throw "A test window or host of $exe is already running" }
$arguments = @((Join-Path $TestsFolder "test-start-ui.js"))
if ($Shots) { $arguments += "--shots", $Shots }
try {
  Invoke-Quiet "node.exe" $arguments
  if ($LASTEXITCODE) { $script:windowTestFailed = $true }
} finally {
  foreach ($left in @(Get-ChilliProcess $exe)) { Stop-Tree $left.ProcessId }
}
Complete-WindowTest "START"
