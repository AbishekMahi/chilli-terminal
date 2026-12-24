# The steps every window test shares: a fresh isolated profile, a hidden window of the build in out\, the test file, the end.
# Dot-source it. The names and ports of the profiles are in tests\test-profile.js.
#   Assert-UserAway
#   $test = New-WindowTest -Name splits -Shots $Shots
#   try { Start-TestWindow $test; Invoke-WindowTest $test "test-splits-ui.js" } finally { Stop-TestWindow $test }
#   Complete-WindowTest "SPLITS"
. (Join-Path $PSScriptRoot "quiet.ps1")

$RepoRoot = Split-Path -Parent $PSScriptRoot
$TestsFolder = Join-Path $RepoRoot "tests"
$script:windowTestFailed = $false

# The Chilli processes of exactly this program file: Window, Host or All.
function Get-ChilliProcess([string]$Exe, [ValidateSet("All", "Window", "Host")][string]$Kind = "All") {
  $found = @(Get-CimInstance Win32_Process -Filter "Name='Chilli.exe'" | Where-Object { $_.ExecutablePath -ieq $Exe })
  if ($Kind -eq "All") { return $found }
  return @($found | Where-Object { ($_.CommandLine -match "--daemon") -eq ($Kind -eq "Host") })
}

# A demo file, with its folders.
function New-DemoFile([string]$Folder, [string]$Name, [string]$Text) {
  $path = Join-Path $Folder $Name
  New-Item -ItemType Directory -Force (Split-Path -Parent $path) | Out-Null
  [IO.File]::WriteAllText($path, $Text + "`r`n", (New-Object Text.UTF8Encoding $true))
}

# An empty folder below the temp folder.
function New-ScratchFolder([string]$Name) {
  $path = Join-Path $env:TEMP "chilli-test-$Name"
  if (Test-Path $path) { Remove-Item $path -Recurse -Force }
  New-Item -ItemType Directory -Force $path | Out-Null
  return $path
}

# Wipes the profile and writes its config.json. -Config adds to the settings or replaces them. -FakeClaude is a file of tests\ that
# plays Claude Code. -OwnTranscripts lets the window read transcripts from the profile and never from ~/.claude.
function New-WindowTest {
  param(
    [Parameter(Mandatory = $true)][string]$Name,
    [string]$Exe = "",
    [string]$Shots = "",
    [hashtable]$Config = @{},
    [ValidateSet("webgl", "dom")][string]$Renderer = "webgl",
    [string]$FakeClaude = "",
    [switch]$OwnTranscripts,
    [switch]$NeedsCli
  )
  $exePath = if ($Exe) { [IO.Path]::GetFullPath($Exe) } else { Join-Path $RepoRoot "out\Chilli.exe" }
  $cli = Join-Path (Split-Path $exePath) "chilli-cli.exe"
  if (-not (Test-Path $exePath)) { throw "Build first: dotnet build app\Chilli.csproj -c Release -o out" }
  if ($NeedsCli -and -not (Test-Path $cli)) { throw "Build first: dotnet build tools\chilli-cli\chilli-cli.csproj -c Release -o out" }
  if (-not (Test-HidesWindow $exePath)) { throw "This build cannot hide its test window" }
  if (@(Get-ChilliProcess $exePath).Count) { throw "A test window or host of $exePath is already running" }

  $port = [int](Invoke-Quiet "node.exe" @((Join-Path $TestsFolder "test-profile.js"), $Name))
  if (-not $port) { throw "Unknown test profile: $Name" }
  # The window of the last run may still be closing.
  for ($i = 0; $i -lt 20 -and @(Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue).Count; $i++) {
    Start-Sleep -Milliseconds 500
  }
  & (Join-Path $PSScriptRoot "assert-port.ps1") -Exe $exePath -Port $port -Free

  $data = Join-Path $RepoRoot ".test-profile\$Name"
  if (Test-Path $data) { Remove-Item $data -Recurse -Force }
  $work = Join-Path $data "work"
  $transcripts = Join-Path $data "claude-projects"
  New-Item -ItemType Directory -Force (Join-Path $data "roaming"), $work, $transcripts | Out-Null

  $settings = @{
    theme = "chilli"
    scrollback = 5000
    startPage = $false
    engine = @{
      gpu = $false
      renderer = $Renderer
      extraFlags = "--remote-debugging-port=$port --disable-backgrounding-occluded-windows"
    }
  }
  if ($FakeClaude) { $settings.claude = @{ command = "node `"$(Join-Path $TestsFolder $FakeClaude)`"" } }
  foreach ($key in $Config.Keys) { $settings[$key] = $Config[$key] }
  [IO.File]::WriteAllText((Join-Path $data "roaming\config.json"), ($settings | ConvertTo-Json -Depth 6))

  $env:CHILLI_PROFILE = $Name
  $env:CHILLI_DATA_DIR = $data
  $env:CHILLI_GUARD_EXE = $exePath   # tests\cdp.js refuses a port that is not this window's
  $env:CHILLI_CLAUDE_PROJECTS = if ($OwnTranscripts) { $transcripts } else { "" }
  if ($Shots) { New-Item -ItemType Directory -Force $Shots | Out-Null }
  return [pscustomobject]@{
    Name = $Name
    Port = $port
    Exe = $exePath
    Cli = $cli
    Data = $data
    Work = $work
    Transcripts = $transcripts
    Shots = $Shots
  }
}

function Set-TestWindowSize($Test, [int]$Width, [int]$Height) {
  & (Join-Path $PSScriptRoot "test-window.ps1") -Exe $Test.Exe -Width $Width -Height $Height | Out-Null
}

# Starts the program and waits until its page answers on the test port.
function Start-TestWindow($Test, [string]$Cwd = "", [int]$Width = 1400, [int]$Height = 900, [int]$Settle = 5) {
  $options = @{ WorkingDirectory = $Test.Data }
  if ($Cwd) { $options.ArgumentList = "--cwd", "`"$Cwd`"" }
  Start-Process -FilePath $Test.Exe @options
  $ready = $false
  for ($i = 0; $i -lt 60 -and -not $ready; $i++) {
    Start-QuietSleep 1
    $ready = [bool]@(Get-NetTCPConnection -State Listen -LocalPort $Test.Port -ErrorAction SilentlyContinue).Count
  }
  if (-not $ready) { throw "The test window did not open port $($Test.Port)" }
  Start-QuietSleep $Settle
  Set-TestWindowSize $Test $Width $Height
  & (Join-Path $PSScriptRoot "assert-port.ps1") -Exe $Test.Exe -Port $Test.Port
}

# Runs one file of tests\ against the window; a failure is remembered for Complete-WindowTest.
function Invoke-WindowTest($Test, [string]$File, [object[]]$Arguments = @()) {
  $all = @((Join-Path $TestsFolder $File)) + $Arguments
  if ($Test.Shots) { $all += "--shots", $Test.Shots }
  Invoke-Quiet "node.exe" $all
  if ($LASTEXITCODE) { $script:windowTestFailed = $true }
}

# Another start of the program with arguments, as a user types them; the open window takes them over.
function Invoke-ChilliCommand($Test, [string[]]$Arguments) {
  $process = Start-Process -FilePath $Test.Exe -ArgumentList $Arguments -PassThru
  $process.WaitForExit(15000) | Out-Null
}

function Wait-ChilliEnd([string]$Exe, [string]$Kind, [int]$Seconds) {
  for ($i = 0; $i -lt $Seconds -and @(Get-ChilliProcess $Exe $Kind).Count; $i++) { Start-Sleep -Seconds 1 }
}

# Closes the window; the session host keeps the sessions.
function Close-TestWindow($Test) {
  Invoke-Quiet "node.exe" @((Join-Path $TestsFolder "cdp.js"), "eval", "J({t:'quit'});true", "--port", $Test.Port) | Out-Null
  Wait-ChilliEnd $Test.Exe "Window" 20
  if (@(Get-ChilliProcess $Test.Exe "Window").Count) { throw "The test window did not close" }
}

# Ends the window, its host and all its sessions.
function Stop-TestWindow($Test) {
  if (@(Get-ChilliProcess $Test.Exe "Window").Count) {
    $process = Start-Process -FilePath $Test.Exe -ArgumentList "--action", "quitAll" -WindowStyle Hidden -PassThru
    $process.WaitForExit(20000) | Out-Null
    Wait-ChilliEnd $Test.Exe "All" 10
  }
  # A question on the screen can keep the window open: end what is left of this program file.
  foreach ($left in @(Get-ChilliProcess $Test.Exe)) { Stop-Tree $left.ProcessId }
}

# One result of a check made by the script itself.
function Write-CheckResult([string]$Name, $Passed, [string]$Detail = "") {
  if ($Passed) {
    Write-Host "PASS $Name"
  } else {
    Write-Host "FAIL $Name  $Detail"
    $script:windowTestFailed = $true
  }
}

function Complete-WindowTest([string]$Title) {
  if ($script:windowTestFailed) {
    Write-Host "${Title}: FAIL"
    exit 1
  }
  Write-Host "${Title}: PASS"
}
