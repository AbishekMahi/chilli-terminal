# Builds the Windows downloads into .\dist (or -Out):
#   Chilli-<version>-Setup.exe      installs for one user, without administrator rights (tools\setup\Setup.cs)
#   Chilli-<version>-win-x64.zip    the same program to unpack and start
#   SHA256SUMS.txt                  their checksums; the updater in Chilli reads this file
# Both carry the .NET runtime. Both need the WebView2 Runtime, which is part of Windows 11.
#   powershell -NoProfile -File scripts\build-release.ps1 [-Version 1.2.3] [-Out <folder>]
param([string]$Version = "", [string]$Out = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$root = Split-Path -Parent $PSScriptRoot
$dist = if ($Out) { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out) } else { Join-Path $root "dist" }
$work = Join-Path $dist "work"
$appProject = Join-Path $root "app\Chilli.csproj"
$cliProject = Join-Path $root "tools\chilli-cli\chilli-cli.csproj"
$setupProject = Join-Path $root "tools\setup\Setup.csproj"
$cliStartProject = Join-Path $root "tools\cli-start\cli-start.csproj"

if (-not $Version) { $Version = ([xml](Get-Content -Raw -LiteralPath $appProject)).SelectSingleNode("//Version").InnerText }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "The version must look like 1.2.3, not '$Version'" }
$name = "Chilli-$Version-win-x64"
$zip = Join-Path $dist "$name.zip"
$setupExe = Join-Path $dist "Chilli-$Version-Setup.exe"

function Invoke-Checked([string]$program, [string[]]$arguments) {
  & $program @arguments
  if ($LASTEXITCODE -ne 0) { throw "$program $($arguments[0]) failed with exit code $LASTEXITCODE" }
}

# PathMap keeps the folder names of the build PC out of the programs
$common = @("-c", "Release", "-nologo", "-p:Version=$Version", "-p:DebugType=none", "-p:PathMap=$root=C:\chilli")

function Publish-Program([string]$project, [string]$to) {
  Invoke-Checked "dotnet" (@("publish", $project, "-r", "win-x64", "--self-contained", "true", "-o", $to,
    "-p:PublishReferencesDocumentationFiles=false",
    "-p:CustomAfterMicrosoftCommonTargets=$(Join-Path $root 'packaging\windows\slim.targets')") + $common)
}

# Compress-Archive in Windows PowerShell writes "\" into the names, which other unpackers take for a part of the file name
function Write-Zip([string]$folder, [string]$file) {
  $prefix = (Split-Path -Parent $folder).Length + 1
  $archive = [IO.Compression.ZipFile]::Open($file, "Create")
  try {
    foreach ($f in Get-ChildItem -LiteralPath $folder -Recurse -File) {
      $entry = $f.FullName.Substring($prefix).Replace("\", "/")
      [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, "Optimal")
    }
  } finally { $archive.Dispose() }
}

# only what an earlier run made: -Out may be a folder that holds other things
New-Item -ItemType Directory -Force $dist | Out-Null
Get-ChildItem -LiteralPath $dist | Where-Object { $_.Name -match '^(work|SHA256SUMS\.txt|Chilli-[\d.]+-(Setup\.exe|win-x64\.zip))$' } | Remove-Item -Recurse -Force
# a changed PathMap does not trigger a new compile, so a release never starts from an old one
foreach ($project in $appProject, $cliProject, $setupProject, $cliStartProject) {
  $old = Join-Path (Split-Path -Parent $project) "obj\Release"
  if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force }
}

# the manual inside chilli-cli has to match this version
if (Get-Command node -ErrorAction SilentlyContinue) { Invoke-Checked "node" @((Join-Path $root "scripts\gen-features.js")) }
else { Write-Warning "Node.js is not installed: the manual in chilli-cli is used as it is" }

$stage = Join-Path $work $name
$app = Join-Path $stage "app"
$bin = Join-Path $app "bin"
New-Item -ItemType Directory -Force $bin | Out-Null

Publish-Program $appProject $bin
Publish-Program $cliProject $bin
Copy-Item -LiteralPath (Join-Path $root "web") -Destination $app -Recurse
Copy-Item -LiteralPath (Join-Path $root "licenses") -Destination $app -Recurse
# the notices lie beside licenses\, so that their links work
foreach ($f in "chilli-status.js", "LICENSE", "THIRD-PARTY-NOTICES.md") { Copy-Item -LiteralPath (Join-Path $root $f) -Destination $app }

# the starter at the top of the package
Invoke-Checked "dotnet" (@("build", $setupProject, "-o", (Join-Path $work "starter")) + $common)
Copy-Item -LiteralPath (Join-Path $work "starter\Chilli.exe") -Destination $stage
Invoke-Checked "dotnet" (@("build", $cliStartProject, "-o", (Join-Path $work "cli-start")) + $common)
New-Item -ItemType Directory -Force (Join-Path $stage "cli") | Out-Null
Copy-Item -LiteralPath (Join-Path $work "cli-start\chilli-cli.exe") -Destination (Join-Path $stage "cli")
Copy-Item -Path (Join-Path $root "tools\setup\files\*") -Destination $stage
Copy-Item -LiteralPath (Join-Path $root "LICENSE") -Destination $stage

Get-ChildItem -LiteralPath $stage -Recurse -Force -File | Where-Object { $_.Name -eq ".DS_Store" -or $_.Extension -eq ".pdb" } | Remove-Item -Force
foreach ($f in "Chilli.exe", "README.txt", "app\bin\Chilli.exe", "app\web\index.html", "app\licenses", "cli\chilli-cli.exe") {
  if (-not (Test-Path -LiteralPath (Join-Path $stage $f))) { throw "The package has no $f" }
}
# it starts only when every runtime file named in its deps.json is in the package
$said = (Invoke-Checked (Join-Path $bin "chilli-cli.exe") @("--help")) -join "`n"
if ($said -notmatch "chilli-cli") { throw "The packaged chilli-cli does not work" }

Write-Zip $stage $zip
# the setup program is the starter with the whole zip inside
Invoke-Checked "dotnet" (@("build", $setupProject, "-o", (Join-Path $work "setup"), "-p:Payload=$zip") + $common)
Move-Item -LiteralPath (Join-Path $work "setup\Chilli.exe") -Destination $setupExe
Remove-Item -LiteralPath $work -Recurse -Force

# "\n" only: with "\r\n", "sha256sum -c" on Linux and Mac looks for a file name that ends in "\r"
$sums = foreach ($f in $setupExe, $zip) { "{0}  {1}" -f (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf) }
[IO.File]::WriteAllText((Join-Path $dist "SHA256SUMS.txt"), ($sums -join "`n") + "`n")
Get-Item -LiteralPath $setupExe, $zip | ForEach-Object { "{0}  {1:N1} MB" -f $_.FullName, ($_.Length / 1MB) }
