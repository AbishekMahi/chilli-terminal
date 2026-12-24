# Runs a build of Chilli next to an installed one, fully separate: its own window lock, session host, pipes, settings, tabs and
# WebView2 data below .test-profile\. It never connects to, reads or changes the installed Chilli or its sessions.
#   powershell -NoProfile -File scripts\test-instance.ps1 -Visible            start the test window on the screen
#   powershell -NoProfile -File scripts\test-instance.ps1                     the same, hidden off-screen
#   powershell -NoProfile -File scripts\test-instance.ps1 -Cwd C:\work        open a shell tab in a folder
#   powershell -NoProfile -File scripts\test-instance.ps1 -Stop               end the test window and its sessions
#   -Exe <Chilli.exe>  the build (default out\Chilli.exe)     -ProfileName <name>  (default test)     -Renderer webgl|dom
param(
  [string]$Exe = "",
  [Alias("Profile")][ValidatePattern('^[A-Za-z0-9]{1,16}$')][string]$ProfileName = "test",
  [string]$Cwd = "",
  [ValidateSet("", "webgl", "dom")][string]$Renderer = "",
  [switch]$Visible,
  [switch]$Stop
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
if (-not $Exe) { $Exe = Join-Path $root "out\Chilli.exe" }
if (-not (Test-Path $Exe)) { throw "Build first: dotnet build app\Chilli.csproj -c Release -o out" }

$data = Join-Path $root ".test-profile\$ProfileName"
$config = Join-Path $data "roaming\config.json"
New-Item -ItemType Directory -Force (Split-Path -Parent $config) | Out-Null
if (-not (Test-Path $config)) {
  '{ "theme": "chilli", "scrollback": 5000, "startPage": false, "engine": { "gpu": false, "renderer": "webgl" } }' |
    Set-Content -Encoding ASCII $config
}
if ($Renderer) {
  $settings = (Get-Content -Raw $config) -replace '"renderer"\s*:\s*"\w+"', "`"renderer`": `"$Renderer`""
  Set-Content -Encoding ASCII $config $settings
}

$env:CHILLI_PROFILE = $ProfileName
$env:CHILLI_DATA_DIR = $data
$env:CHILLI_TEST_VISIBLE = if ($Visible) { "1" } else { "" }
if ($Stop) {
  & $Exe --action quitAll
  Write-Host "Asked the '$ProfileName' test window to end its sessions and close."
  return
}
if (-not $Visible) {
  . (Join-Path $PSScriptRoot "quiet.ps1")
  if (-not (Test-HidesWindow $Exe)) { throw "This build cannot hide its test window; add -Visible to open it on the screen" }
}
if ($Cwd) { & $Exe --cwd $Cwd } else { & $Exe }
Write-Host "Started $Exe with profile '$ProfileName' (data in $data)."
