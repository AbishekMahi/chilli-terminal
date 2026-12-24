# Keeps window tests out of the user's way. Dot-source it, then call Assert-UserAway before anything is started:
# tests run only when mouse and keyboard were untouched for 10 minutes, at low priority, with hidden windows
# (app\TestWindow.cs), and stop as soon as the user is back.
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$QuietIdleSeconds = 600
$script:quietLastIdle = 0
$script:quietLastCheck = -1

if (-not ("Quiet.Idle" -as [type])) {
  Add-Type -Namespace Quiet -Name Idle -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct LastInput { public uint Size; public uint Time; }
[DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
public static double Seconds()
{
    LastInput info = new LastInput();
    info.Size = 8;
    if (!GetLastInputInfo(ref info)) return 0;
    return unchecked((uint)System.Environment.TickCount - info.Time) / 1000.0;
}
'@
}

# Everything started from here inherits the priority and the hidden window.
(Get-Process -Id $PID).PriorityClass = "BelowNormal"
$env:CHILLI_TEST_HIDDEN = "1"

function Assert-UserAway {
  $idle = [Quiet.Idle]::Seconds()
  if ($idle -lt $QuietIdleSeconds) {
    Write-Host "NOT RUN: the PC was used $([int]$idle) s ago (needs $QuietIdleSeconds s)"
    exit 3
  }
  $script:quietLastIdle = $idle
}

function Assert-StillAway {
  $idle = [Quiet.Idle]::Seconds()
  if ($idle -lt $script:quietLastIdle) { throw "Stopped: the user is back" }
  $script:quietLastIdle = $idle
}

function Start-QuietSleep([int]$Seconds) {
  for ($i = 0; $i -lt $Seconds; $i++) {
    Start-Sleep -Seconds 1
    Assert-StillAway
  }
}

# Does this build know the hidden test window? Its switch is a text in the program file.
function Test-HidesWindow([string]$Exe) {
  $dll = [IO.Path]::ChangeExtension($Exe, ".dll")
  if (-not (Test-Path $dll)) { return $false }
  $bytes = [IO.File]::ReadAllBytes($dll)
  foreach ($offset in 0, 1) {
    $text = [Text.Encoding]::Unicode.GetString($bytes, $offset, $bytes.Length - $offset)
    if ($text.IndexOf("CHILLI_TEST_VISIBLE", [StringComparison]::Ordinal) -ge 0) { return $true }
  }
  return $false
}

# Ends a program this script started, with everything that program started.
function Stop-Tree([int]$Id) {
  $before = $ErrorActionPreference
  $ErrorActionPreference = "SilentlyContinue"
  & "$env:SystemRoot\System32\taskkill.exe" /PID $Id /T /F 2>$null | Out-Null
  $ErrorActionPreference = $before
}

# Joins arguments the way Windows PowerShell does: empty ones dropped, quotes only around blanks.
function Join-Argument([object[]]$Arguments) {
  $kept = @($Arguments | ForEach-Object { $_ } | Where-Object { "$_" -ne "" })
  $quoted = $kept | ForEach-Object { if ("$_" -match '\s' -and "$_" -notmatch '^".*"$') { "`"$_`"" } else { "$_" } }
  return $quoted -join " "
}

# Runs a console program without a console window, passes its lines on and sets $LASTEXITCODE. Ends it when the user is back.
function Invoke-Quiet([string]$Exe, [object[]]$Arguments) {
  $info = New-Object Diagnostics.ProcessStartInfo $Exe, (Join-Argument $Arguments)
  $info.UseShellExecute = $false
  $info.CreateNoWindow = $true
  $info.RedirectStandardOutput = $true
  $info.RedirectStandardError = $true
  $info.StandardOutputEncoding = [Text.Encoding]::UTF8
  $info.StandardErrorEncoding = [Text.Encoding]::UTF8
  $info.WorkingDirectory = (Get-Location).ProviderPath
  $process = [Diagnostics.Process]::Start($info)
  try {
    $readers = @($process.StandardOutput, $process.StandardError)
    $pending = @($readers[0].ReadLineAsync(), $readers[1].ReadLineAsync())
    while ($pending[0] -or $pending[1]) {
      $done = [Threading.Tasks.Task]::WaitAny([Threading.Tasks.Task[]]@($pending | Where-Object { $_ }), 1000)
      foreach ($k in 0, 1) {
        if (-not $pending[$k] -or -not $pending[$k].IsCompleted) { continue }
        $line = $pending[$k].Result
        if ($null -eq $line) {
          $pending[$k] = $null
        } else {
          $line
          $pending[$k] = $readers[$k].ReadLineAsync()
        }
      }
      $second = (Get-Date).Second
      if ($done -lt 0 -or $second -ne $script:quietLastCheck) {
        $script:quietLastCheck = $second
        Assert-StillAway
      }
      # A program it left behind can still hold the output: do not wait for that.
      if ($done -lt 0 -and $process.HasExited) { break }
    }
    while (-not $process.WaitForExit(1000)) { Assert-StillAway }
    $global:LASTEXITCODE = $process.ExitCode
  } finally {
    if (-not $process.HasExited) { Stop-Tree $process.Id }
  }
}
