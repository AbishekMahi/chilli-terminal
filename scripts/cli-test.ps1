# The steps the chilli-cli tests share: running chilli-cli, talking to its pipes directly, and a folder in which a stand-in
# window (tests\fake-ui-pipe.js) is trusted by the same rules as a real one. Dot-source it. No window is opened.
. (Join-Path $PSScriptRoot "window-test.ps1")
# An answer may lack a field: that is a failed check, not an error of the script.
Set-StrictMode -Version 1.0

$FakePipeScript = Join-Path $TestsFolder "fake-ui-pipe.js"
$NodeExe = (Get-Command node -CommandType Application | Select-Object -First 1).Source
$script:cli = ""
$script:startedProcesses = New-Object Collections.Generic.List[int]

# Chilli and its CLI trust a program only by its exact path: Chilli.exe in the same folder, or in another version folder of
# the same installation. So the real build goes into one version folder and node.exe, named Chilli.exe, into another.
function New-FakeInstallation([string]$Folder) {
  $build = Join-Path $RepoRoot "out"
  if (-not (Test-Path (Join-Path $build "chilli-cli.exe"))) {
    throw "Build first: dotnet build tools\chilli-cli\chilli-cli.csproj -c Release -o out"
  }
  if (Test-Path $Folder) { Remove-Item $Folder -Recurse -Force }
  $real = Join-Path $Folder "versions\real\bin"
  $fake = Join-Path $Folder "versions\fake\bin"
  New-Item -ItemType Directory -Force $real, $fake | Out-Null
  Set-Content -Encoding ASCII (Join-Path $Folder "current.txt") "real"
  Copy-Item (Join-Path $build "*") $real -Recurse
  Copy-Item $NodeExe (Join-Path $fake "Chilli.exe")
  return [pscustomobject]@{
    Exe = Join-Path $real "Chilli.exe"
    Cli = Join-Path $real "chilli-cli.exe"
    FakeExe = Join-Path $fake "Chilli.exe"
  }
}

# Starts a program without a window; Stop-Started ends it.
function Start-Hidden([string]$File, [string]$Arguments) {
  $process = Start-Process -FilePath $File -ArgumentList $Arguments -WindowStyle Hidden -PassThru
  $script:startedProcesses.Add($process.Id)
  return $process
}

function Start-FakePipe([string]$File, [string]$Name, [string]$More = "") {
  return Start-Hidden $File "`"$FakePipeScript`" --profile $Name $More"
}

function Stop-Started {
  foreach ($id in $script:startedProcesses) { Stop-Tree $id }
  $script:startedProcesses.Clear()
}

function Set-CliProfile([string]$Name) {
  $env:CHILLI_PROFILE = $Name
  $env:CHILLI_DATA_DIR = Join-Path $RepoRoot ".test-profile\$Name"
  New-Item -ItemType Directory -Force $env:CHILLI_DATA_DIR | Out-Null
}

# Runs chilli-cli: Code (exit code), Text (what it printed), Ms (how long it took).
function Invoke-Cli([string[]]$Arguments) {
  $before = $ErrorActionPreference
  $ErrorActionPreference = "Continue"
  $watch = [Diagnostics.Stopwatch]::StartNew()
  $text = & $script:cli @Arguments 2>&1 | Out-String
  $code = $LASTEXITCODE
  $ErrorActionPreference = $before
  return [pscustomobject]@{ Code = $code; Text = $text.Trim(); Ms = $watch.ElapsedMilliseconds; Json = $null }
}

function Invoke-CliJson([string[]]$Arguments) {
  $result = Invoke-Cli ($Arguments + "--json")
  try { $result.Json = $result.Text | ConvertFrom-Json } catch { $result.Json = $null }
  return $result
}

function Test-Pipe([string]$Name) {
  return [bool]@([IO.Directory]::GetFiles("\\.\pipe\") | Where-Object { $_ -eq "\\.\pipe\$Name" }).Count
}

function Wait-Pipe([string]$Name) {
  for ($i = 0; $i -lt 100; $i++) {
    if (Test-Pipe $Name) { return }
    Start-Sleep -Milliseconds 100
  }
  throw "The pipe $Name did not appear"
}

# A pipe server that never answers; the caller disposes of it.
function New-SilentPipe([string]$Name, [int]$Instances = 1) {
  $server = New-Object IO.Pipes.NamedPipeServerStream($Name, [IO.Pipes.PipeDirection]::InOut, $Instances,
    [IO.Pipes.PipeTransmissionMode]::Byte, [IO.Pipes.PipeOptions]::Asynchronous)
  $null = $server.BeginWaitForConnection($null, $null)
  return $server
}

# Sends one line to a pipe and returns the answer: what a program that is not chilli-cli could do.
function Send-PipeLine([string]$Name, [string]$Line) {
  $pipe = New-Object IO.Pipes.NamedPipeClientStream(".", $Name, [IO.Pipes.PipeDirection]::InOut)
  try {
    $pipe.Connect(3000)
    $writer = New-Object IO.StreamWriter($pipe)
    $writer.AutoFlush = $true
    $writer.WriteLine($Line)
    return (New-Object IO.StreamReader($pipe)).ReadLine()
  } finally {
    $pipe.Dispose()
  }
}

function Send-PipeRequest([string]$Name, $Request) {
  $watch = [Diagnostics.Stopwatch]::StartNew()
  $answer = Send-PipeLine $Name ($Request | ConvertTo-Json -Compress -Depth 6) | ConvertFrom-Json
  $answer | Add-Member ms $watch.ElapsedMilliseconds
  return $answer
}
