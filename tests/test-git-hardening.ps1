# A cloned repo can make a plain "git status" run a program. Shows for each way that the plain command does run it and that
# Chilli's own command does not. Throwaway repos in the temp folder only.
#   powershell -NoProfile -File tests\test-git-hardening.ps1
# "plain" is a git command line without Chilli's protection. "Chilli" runs app\GitSafe.cs itself through the C# test program
# ("gitstatus <folder>").
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$scratch = Join-Path $env:TEMP ("chilli-git-test-" + [guid]::NewGuid().ToString("N"))
$script:failed = $false
$env:GIT_OPTIONAL_LOCKS = "0"
$env:GIT_TERMINAL_PROMPT = "0"
# Turns off hooks and fsmonitor, but not filters.
$partlyProtected = @(
  "-c", "core.fsmonitor=false", "-c", "core.hooksPath=NUL", "-c", "protocol.ext.allow=never", "-c", "core.pager=cat",
  "--no-optional-locks"
)

function Get-TestProgram {
  return Get-ChildItem (Join-Path $root "tests\cs\bin") -Recurse -Filter SafeTests.dll -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
}

# Git without its output: the steps that make a repo print warnings.
function Invoke-Git([string]$Repo, [string[]]$Arguments, [string[]]$Options = @()) {
  $ErrorActionPreference = "Continue"
  & git @Options -C $Repo @Arguments 2>&1 | Out-Null
}

function New-Repo([string]$Name) {
  $path = Join-Path $scratch $Name
  New-Item -ItemType Directory $path | Out-Null
  Invoke-Git $path @("init", "-q")
  Invoke-Git $path @("config", "user.email", "t@example.invalid")
  Invoke-Git $path @("config", "user.name", "t")
  return $path
}

function Set-RepoFile([string]$Repo, [string]$Name, [string]$Text) { Set-Content (Join-Path $Repo $Name) $Text }

function Save-Commit([string]$Repo) {
  Invoke-Git $Repo @("add", "-A")
  Invoke-Git $Repo @("commit", "-qm", "test")
}

# Same size and content but another time, so git must read the file again.
function Update-FileTime([string]$Repo, [string]$Name) {
  (Get-Item (Join-Path $Repo $Name)).LastWriteTime = (Get-Date).AddMinutes((Get-Random -Minimum 1 -Maximum 500))
}

# The programs of the repos leave files named marker-*.
function Clear-Marker([string]$Repo) { Get-ChildItem $Repo -Filter "marker-*" | Remove-Item }
function Test-Marker([string]$Repo, [string]$Filter = "marker-*") { return @(Get-ChildItem $Repo -Filter $Filter).Count -gt 0 }

function Get-ChilliStatus([string]$Repo) { return (& dotnet $testProgram.FullName gitstatus $Repo) -join "`n" }

function Write-Case([string]$Name, [bool]$Plain, [bool]$Chilli, [bool]$Works) {
  $passed = $Plain -and -not $Chilli -and $Works
  $result = if ($passed) { "PASS" } else { "FAIL" }
  Write-Host "$result $Name  (plain ran it: $Plain, Chilli ran it: $Chilli, status works: $Works)"
  if (-not $passed) { $script:failed = $true }
}

New-Item -ItemType Directory $scratch | Out-Null
try {
  $testProgram = Get-TestProgram
  $source = Get-Item (Join-Path $root "app\GitSafe.cs")
  if (-not $testProgram -or $testProgram.LastWriteTime -lt $source.LastWriteTime) {
    & dotnet build (Join-Path $root "tests\cs") -c Release -nologo -v q | Out-Null
    $testProgram = Get-TestProgram
  }
  git --version

  $repo = New-Repo "fsmonitor"
  Set-RepoFile $repo "a.txt" "x"
  Invoke-Git $repo @("config", "core.fsmonitor", "echo ran > marker-fsmonitor.txt; false")
  Invoke-Git $repo @("status", "--porcelain", "-b")
  $plain = Test-Marker $repo
  Clear-Marker $repo
  $status = Get-ChilliStatus $repo
  Write-Case "fsmonitor in .git/config" $plain (Test-Marker $repo) ($status -match "a.txt")

  # Filters. The content is as committed, so a working status shows only new.txt.
  $repo = New-Repo "filters"
  $programs = [ordered]@{
    "filter.evil.clean" = "echo clean >> marker-clean.txt; cat"
    "filter.evil.smudge" = "echo smudge >> marker-smudge.txt; cat"
    "filter.evilp.process" = "echo proc >> marker-process.txt; exit 1"
    "filter.evili.clean" = "echo info >> marker-infoattr.txt; cat"
    "diff.evil.textconv" = "echo tc >> marker-textconv.txt; cat"
    "diff.external" = "echo ext >> marker-extdiff.txt"
  }
  foreach ($name in $programs.Keys) { Invoke-Git $repo @("config", $name, $programs[$name]) }
  Set-RepoFile $repo ".gitattributes" "*.txt filter=evil diff=evil`n*.md filter=evilp`n"
  Set-RepoFile $repo "a.txt" "hello"
  Set-RepoFile $repo "b.md" "# hi"
  Set-RepoFile $repo "c.dat" "data"
  Save-Commit $repo
  New-Item -ItemType Directory -Force (Join-Path $repo ".git\info") | Out-Null
  Set-RepoFile $repo ".git\info\attributes" "*.dat filter=evili"
  Set-RepoFile $repo "new.txt" "untracked"
  $cases = @(
    @{ Name = "clean filter in .gitattributes"; File = "a.txt"; Marker = "marker-clean.txt" }
    @{ Name = "process filter in .gitattributes"; File = "b.md"; Marker = "marker-process.txt" }
    @{ Name = "filter only in .git/info/attributes"; File = "c.dat"; Marker = "marker-infoattr.txt" }
  )
  foreach ($case in $cases) {
    Clear-Marker $repo
    Update-FileTime $repo $case.File
    Invoke-Git $repo @("status", "--porcelain", "-b") $partlyProtected
    $plain = Test-Marker $repo $case.Marker
    Clear-Marker $repo
    Update-FileTime $repo $case.File
    $status = Get-ChilliStatus $repo
    Write-Case $case.Name $plain (Test-Marker $repo) ($status -match "\?\? new.txt")
  }

  # "status" runs neither diff textconv nor diff.external, not even the plain one.
  Clear-Marker $repo
  Update-FileTime $repo "a.txt"
  Invoke-Git $repo @("status", "--porcelain", "-b") $partlyProtected
  Update-FileTime $repo "a.txt"
  $null = Get-ChilliStatus $repo
  if ((Test-Marker $repo "marker-textconv.txt") -or (Test-Marker $repo "marker-extdiff.txt")) {
    Write-Host "FAIL a status ran diff textconv or diff.external"
    $script:failed = $true
  } else {
    Write-Host "PASS a status runs neither diff textconv nor diff.external"
  }

  $source = New-Repo "source"
  Set-RepoFile $source "s.txt" "hi"
  Save-Commit $source
  $parent = New-Repo "parent"
  Invoke-Git $parent @("submodule", "add", "-q", $source, "sub") @("-c", "protocol.file.allow=always")
  Save-Commit $parent
  $sub = Join-Path $parent "sub"
  Invoke-Git $sub @("config", "user.email", "t@example.invalid")
  Invoke-Git $sub @("config", "user.name", "t")
  Invoke-Git $sub @("config", "filter.evil.clean", "echo sub >> marker-sub.txt; cat")
  Set-RepoFile $sub ".gitattributes" "* filter=evil"
  Save-Commit $sub
  Save-Commit $parent
  Set-RepoFile $parent "new.txt" "untracked"
  Clear-Marker $sub
  Update-FileTime $sub "s.txt"
  Invoke-Git $parent @("status", "--porcelain", "-b") $partlyProtected
  $plain = Test-Marker $sub
  Clear-Marker $sub
  Update-FileTime $sub "s.txt"
  $status = Get-ChilliStatus $parent
  Write-Case "filter in a submodule's own config" $plain (Test-Marker $sub) ($status -match "\?\? new.txt")
} finally {
  Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failed) {
  Write-Host "FAIL"
  exit 1
}
Write-Host "PASS"
