# Runs every test that needs a window, one after the other, only while nobody uses the PC (scripts\quiet.ps1). Each test writes
# one line to the results file. When the user is back it stops and cleans up; started again, it skips the tests that already
# have a PASS or FAIL for the same program code. Build first: dotnet build app\Chilli.csproj -c Release -o out
#   powershell -NoProfile -File scripts\run-window-tests.ps1 -List    what would run; nothing is started
#   powershell -NoProfile -File scripts\run-window-tests.ps1          run or continue
#   -Wait             wait until the PC was untouched for 10 minutes, also after each interruption, instead of ending
#   -Only awake,help   only these         -Retry   the failed ones again         -Fresh   all again
#   -Setup            also the setup program (builds two setup files first, about 4 GB of disk writes)
#   -Real             also the watcher with the real, signed-in Claude Code (a few short prompts on a cheap model)
#   -Results <file>   default: chilli-window-tests\results.txt in the temp folder
# Exit code: 0 all passed, 1 something failed, 3 not finished (the user is back, or was not away long enough).
param(
  [string]$Results = (Join-Path $env:TEMP "chilli-window-tests\results.txt"),
  [string[]]$Only = @(),
  [switch]$Setup,
  [switch]$Real,
  [switch]$List,
  [switch]$Wait,
  [switch]$Retry,
  [switch]$Fresh
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "quiet.ps1")

$MinFreeGB = 2.5   # other programs need memory too
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "out"
$profiles = Join-Path $root ".test-profile"
$logs = Join-Path $profiles "window-tests"

function New-TestEntry([string]$Name, [int]$Minutes = 15) {
  [pscustomobject]@{ Name = $Name; File = "test-$Name.ps1"; Minutes = $Minutes }
}

$all = @(
  New-TestEntry "start"
  New-TestEntry "awake"
  New-TestEntry "needs-you"
  New-TestEntry "queue"
  New-TestEntry "watcher" 25
  New-TestEntry "links"
  New-TestEntry "signin"
  New-TestEntry "preview" 25
  New-TestEntry "preview-full" 240
  New-TestEntry "interface"
  New-TestEntry "activity"
  New-TestEntry "help"
  New-TestEntry "splits"
  New-TestEntry "open-as-split"
  New-TestEntry "split-editor"
  New-TestEntry "layout-panels"
  New-TestEntry "tab-positions"
  New-TestEntry "terminal-features" 25
  New-TestEntry "viewer-header"
  New-TestEntry "path-links"
  New-TestEntry "rename-move" 25
  New-TestEntry "launcher-options"
  New-TestEntry "first-message"
  New-TestEntry "toast"
  New-TestEntry "cli-window"
  New-TestEntry "agent-pipe" 25
  New-TestEntry "agent-manager" 25
  New-TestEntry "agent-cli" 25
  New-TestEntry "phone" 25
  New-TestEntry "machines"   # needs the WSL distribution of scripts\test-machines-server.sh
)
# Window scripts that are not in the list; tests\test-window-scripts.js checks that every one is in one of the two.
$left = [ordered]@{
  "test-needs-you-real.ps1" = "uses the signed-in Claude Code: start it by hand"
  "test-watcher-real.ps1" = "only with -Real: prompts of the signed-in Claude Code"
  "test-setup.ps1" = "only with -Setup"
  "shoot.ps1" = "makes the README pictures"
}
if ($Real) { $all += New-TestEntry "watcher-real" 25 }
if ($Setup) { $all += New-TestEntry "setup" 60 }

$Only = @($Only | ForEach-Object { $_ -split "," } | Where-Object { $_ })
foreach ($name in $Only) {
  if ($all.Name -notcontains $name) { throw "No such test: $name" }
}
if ($Only.Count) { $all = @($all | Where-Object { $Only -contains $_.Name }) }

# Results belong to the code they were made with: the committed app\, web\ and test files plus the built program.
function Get-CodeId {
  $dll = Join-Path $out "Chilli.dll"
  if (-not (Test-Path $dll)) { return "" }
  $trees = foreach ($folder in "app", "web", "tests", "scripts") { git -C $root rev-parse "HEAD:$folder" }
  $text = ($trees -join "") + (Get-FileHash $dll -Algorithm SHA256).Hash
  $hash = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::ASCII.GetBytes($text))
  return -join ($hash[0..3] | ForEach-Object { $_.ToString("x2") })
}

$code = Get-CodeId
$done = @{}
if ($code -and -not $Fresh -and (Test-Path $Results)) {
  foreach ($line in Get-Content -Encoding UTF8 $Results) {
    if ($line -match '^(PASS|FAIL|STOP)\s+(\S+)\s.*\[(\w+)\]' -and $Matches[3] -eq $code) { $done[$Matches[2]] = $Matches[1] }
  }
}
$todo = @($all | Where-Object {
    $state = $done[$_.Name]
    -not ($state -eq "PASS" -or ($state -eq "FAIL" -and -not $Retry))
  })

if ($List) {
  foreach ($test in $all) {
    $state = if ($todo -contains $test) { "to do" } else { $done[$test.Name] }
    "{0,-5} {1,-18} {2}" -f $state, $test.Name, $test.File
  }
  ""
  "Not run by this script:"
  foreach ($file in $left.Keys) { "      {0,-26} {1}" -f $file, $left[$file] }
  exit 0
}
if (-not $code) { throw "Build first: dotnet build app\Chilli.csproj -c Release -o out" }

# Only programs started from this folder's out\ or .test-profile\.
function Get-OwnProcess {
  @(Get-CimInstance Win32_Process -Filter "Name='Chilli.exe'" | Where-Object {
      $_.ExecutablePath -and (
        $_.ExecutablePath.StartsWith("$out\", "OrdinalIgnoreCase") -or $_.ExecutablePath.StartsWith("$profiles\", "OrdinalIgnoreCase"))
    })
}

function Stop-OwnProcess {
  for ($i = 0; $i -lt 8 -and @(Get-OwnProcess).Count; $i++) { Start-Sleep -Seconds 1 }
  foreach ($process in @(Get-OwnProcess)) { Stop-Tree $process.ProcessId }
}

# Somebody may be reading the results file.
function Add-Result([string]$Line) {
  Write-Host $Line
  for ($i = 0; ; $i++) {
    try {
      Add-Content -Encoding UTF8 $Results $Line -ErrorAction Stop
      return
    } catch {
      if ($i -ge 20) { throw }
      Start-Sleep -Milliseconds 500
    }
  }
}

function Get-FreeGB { (Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1MB }

function Wait-UserAway {
  while ([Quiet.Idle]::Seconds() -lt $QuietIdleSeconds -or (Get-FreeGB) -lt $MinFreeGB) {
    if (-not $Wait) { return $false }
    Start-Sleep -Seconds 20
  }
  return $true
}

# Runs one test and returns its state (PASS, FAIL, STOP) with one line about it.
function Invoke-TestScript($Test) {
  $log = Join-Path $logs "$($Test.Name).log"
  $errorLog = Join-Path $logs "$($Test.Name).err.log"
  $arguments = Join-Argument @("-NoProfile", "-File", (Join-Path $PSScriptRoot $Test.File))
  $idle = [Quiet.Idle]::Seconds()
  $watch = [Diagnostics.Stopwatch]::StartNew()
  $process = Start-Process powershell -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError $errorLog
  $null = $process.Handle   # else the exit code is lost
  $stopped = [pscustomobject]@{ State = "STOP"; Why = "the user is back; will run again" }
  try {
    while (-not $process.WaitForExit(1000)) {
      $now = [Quiet.Idle]::Seconds()
      if ($now -lt $idle) {
        [void]$process.WaitForExit(40000)   # the test sees it too and closes its own window
        return $stopped
      }
      $idle = $now
      if ($watch.Elapsed.TotalMinutes -gt $Test.Minutes) {
        return [pscustomobject]@{ State = "FAIL"; Why = "stopped after $($Test.Minutes) minutes" }
      }
    }
  } finally {
    if (-not $process.HasExited) { Stop-Tree $process.Id }
    Stop-OwnProcess
  }

  $lines = @(Get-Content -Encoding UTF8 $log -ErrorAction SilentlyContinue | Where-Object { $_.Trim() })
  $errors = @(Get-Content $errorLog -ErrorAction SilentlyContinue | Where-Object { $_.Trim() })
  if ($process.ExitCode -eq 3 -and ($lines -match '^NOT RUN')) { return $stopped }
  $counts = @($lines | Where-Object { $_ -match '\d+ (passed|failed)|\d+/\d+' })
  $why = if ($counts.Count) { $counts[-1] } elseif ($lines.Count) { $lines[-1] } else { "" }
  if ($process.ExitCode -eq 0) { return [pscustomobject]@{ State = "PASS"; Why = $why } }

  # The test may see the user first and end before this loop looks again.
  if (($lines + $errors) -match "Stopped: the user is back") { return $stopped }
  $failed = @($lines | Where-Object { $_ -match '^\s*FAIL' }).Count
  if ($failed) { $why = "$why; $failed FAIL lines" } elseif ($errors.Count) { $why = $errors[0] }
  return [pscustomobject]@{ State = "FAIL"; Why = $why }
}

function Format-Reason([string]$Text) {
  $short = ($Text -replace [regex]::Escape($root), "." -replace [regex]::Escape($env:USERPROFILE), "~").Trim()
  return $short.Substring(0, [Math]::Min(140, $short.Length))
}

# One run on the whole PC, also from another copy of the repository.
$lock = New-Object Threading.Mutex $false, "Local\Chilli.WindowTests"
$owned = $false
try { $owned = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $owned = $true }
if (-not $owned) {
  Write-Host "Another run of the window tests is active: not started"
  exit 3
}
$unfinished = $false
try {
  New-Item -ItemType Directory -Force (Split-Path -Parent $Results), $logs | Out-Null
  if (-not (Wait-UserAway)) {
    $idle = [int][Quiet.Idle]::Seconds()
    $free = [Math]::Round((Get-FreeGB), 1)
    Write-Host "NOT RUN: the PC was used $idle s ago (needs $QuietIdleSeconds s), $free GB memory free (needs $MinFreeGB). Nothing was started."
    exit 3
  }
  if (@(Get-OwnProcess).Count) { throw "A test window or host from this folder is already running" }
  $stamp = Get-Date -Format "yyyy-MM-dd HH:mm"
  Add-Content -Encoding UTF8 $Results "# $stamp  $(git -C $root rev-parse --short HEAD)  code [$code]  $($todo.Count) to do"

  $queue = New-Object Collections.Queue
  foreach ($test in $todo) { $queue.Enqueue($test) }
  while ($queue.Count) {
    if (-not (Wait-UserAway)) {
      $unfinished = $true
      break
    }
    $test = $queue.Peek()
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $result = Invoke-TestScript $test
    $time = Get-Date -Format "HH:mm"
    Add-Result ("{0}  {1,-18} {2,5} s  {3}  [{4}]  {5}" -f $result.State, $test.Name, [int]$watch.Elapsed.TotalSeconds, $time, $code, (Format-Reason $result.Why))
    if ($result.State -eq "STOP") {
      if ($Wait) { continue }
      $unfinished = $true
      break
    }
    [void]$queue.Dequeue()
    $done[$test.Name] = $result.State
  }
} finally {
  $lock.ReleaseMutex()
  $lock.Dispose()
}

$passed = @($all | Where-Object { $done[$_.Name] -eq "PASS" })
$failures = @($all | Where-Object { $done[$_.Name] -eq "FAIL" })
$summary = "$($passed.Count) of $($all.Count) passed, $($failures.Count) failed"
if ($failures.Count) { $summary += ": $($failures.Name -join ', ') (logs: .test-profile\window-tests)" }
Write-Host $summary
if ($unfinished) {
  Write-Host "Not finished: start it again to continue"
  exit 3
}
if ($failures.Count) { exit 1 }
exit 0
