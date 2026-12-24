# Shows the private memory (what each process really owns) of one Chilli: the window, its WebView2 processes and the session
# host. Programs inside the sessions are listed apart and not counted. Read-only: no process is stopped, trimmed or changed.
#   powershell -NoProfile -File scripts\measure-ram.ps1 [-ExePath <Chilli.exe>] [-Json <file>]
# -ExePath: which Chilli; without it the install this script is in (..\bin\Chilli.exe). -Json: also saves the numbers.
# To compare two settings, open the same tabs, leave the window alone for 60 s, and run this once for each.
param(
  [string]$ExePath = (Join-Path (Split-Path -Parent $PSScriptRoot) "bin\Chilli.exe"),
  [string]$Json = ""
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

# What part of Chilli a process is; empty for a program inside a session.
function Get-ChilliPart($Process) {
  $commandLine = [string]$Process.CommandLine
  if ($Process.Name -eq "Chilli.exe") {
    if ($commandLine -match "--daemon") { return "Session host (daemon)" }
    return "Window"
  }
  if ($Process.Name -ne "msedgewebview2.exe") { return "" }
  if ($commandLine -notmatch "--type=([\w-]+)") { return "WebView2 browser" }
  switch ($Matches[1]) {
    "gpu-process" { return "WebView2 GPU" }
    "crashpad-handler" { return "WebView2 crashpad" }
    default { return "WebView2 $_" }
  }
}

function ConvertTo-Megabyte([double]$Bytes) { return [Math]::Round($Bytes / 1MB, 1) }

function Get-Sum([object[]]$Rows, [string]$Property) {
  $sum = 0
  foreach ($row in $Rows) { $sum += $row.$Property }
  return [Math]::Round($sum, 1)
}

$ExePath = [IO.Path]::GetFullPath($ExePath)
$all = @(Get-CimInstance Win32_Process)
$children = @{}
foreach ($process in $all) {
  $parent = [int]$process.ParentProcessId
  if (-not $children.ContainsKey($parent)) { $children[$parent] = New-Object Collections.ArrayList }
  [void]$children[$parent].Add($process)
}

$queue = New-Object Collections.Queue
foreach ($process in $all) {
  if ($process.Name -eq "Chilli.exe" -and $process.ExecutablePath -ieq $ExePath) { $queue.Enqueue($process) }
}
if (-not $queue.Count) {
  Write-Host "No Chilli.exe running from $ExePath"
  exit 1
}

$rows = New-Object Collections.ArrayList
$seen = @{}
while ($queue.Count) {
  $process = $queue.Dequeue()
  $id = [int]$process.ProcessId
  if ($seen.ContainsKey($id)) { continue }
  $seen[$id] = $true
  $part = Get-ChilliPart $process
  $memory = Get-Process -Id $id -ErrorAction SilentlyContinue   # it may have ended meanwhile
  [void]$rows.Add([pscustomobject]@{
    Part = if ($part) { $part } else { "session: $($process.Name)" }
    PID = $id
    PrivateMB = if ($memory) { ConvertTo-Megabyte $memory.PrivateMemorySize64 } else { 0 }
    WorkingSetMB = if ($memory) { ConvertTo-Megabyte $memory.WorkingSet64 } else { 0 }
    Chilli = [bool]$part
  })
  if ($children.ContainsKey($id)) {
    foreach ($child in $children[$id]) { $queue.Enqueue($child) }
  }
}

$own = @($rows | Where-Object { $_.Chilli })
$sessions = @($rows | Where-Object { -not $_.Chilli })
$private = Get-Sum $own "PrivateMB"
$workingSet = Get-Sum $own "WorkingSetMB"
Write-Host "Chilli: $ExePath"
$own | Sort-Object Part | Format-Table Part, PID, PrivateMB, WorkingSetMB -AutoSize | Out-String | Write-Host
Write-Host "CHILLI TOTAL: $private MB private, $workingSet MB working set, $($own.Count) processes"
if ($sessions.Count) {
  Write-Host "Sessions (not counted): $($sessions.Count) processes, $(Get-Sum $sessions 'PrivateMB') MB private"
}
if ($Json) {
  $result = [pscustomobject]@{
    exe = $ExePath
    at = (Get-Date).ToString("s")
    totalPrivateMB = $private
    totalWorkingSetMB = $workingSet
    parts = $own
    sessions = $sessions
  }
  $result | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 $Json
}
