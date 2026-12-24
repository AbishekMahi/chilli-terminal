# The rules for typing into a session, enforced by the real session host for every program that talks to its pipe: chilli-cli and
# raw requests, with a stand-in window (tests\fake-ui-pipe.js) that says what the session shows. No window is opened.
#   powershell -NoProfile -File scripts\test-cli-fence.ps1
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "cli-test.ps1")

$name = "uiclihost"
$data = Join-Path $RepoRoot ".test-profile\$name"
$work = Join-Path $data "work"
New-Item -ItemType Directory -Force $work | Out-Null
$installed = New-FakeInstallation (Join-Path $data "install")
$script:cli = $installed.Cli

function Set-FakeWindow([hashtable]$Settings) { $null = Send-PipeRequest "Chilli.ui.$name" @{ op = "_ctl"; set = $Settings } }
function Send-ToHost([hashtable]$Request) { return Send-PipeRequest "Chilli.cli.$name" $Request }

Set-CliProfile $name
if (Test-Pipe "Chilli.cli.$name") { throw "A host for profile $name is already running" }
try {
  $fakeWindow = Start-FakePipe $installed.FakeExe $name "--serve ui --all-known"
  $null = Start-Hidden $installed.Exe "--daemon"
  Wait-Pipe "Chilli.ui.$name"
  Wait-Pipe "Chilli.cli.$name"

  $r = Invoke-CliJson @("new", "--cwd", $work, "--name", "fence host test")
  Write-CheckResult "new shell session (not fenced: new never types)" ($r.Code -eq 0) $r.Text
  $hid = [int]$r.Json.data.id
  $null = Invoke-CliJson @("wait", "$hid", "--match", "PS ", "--timeout", "20")
  $r = Invoke-CliJson @("send", "$hid", "Write-Output ('host' + '-fence-ok')", "--enter")
  $w = Invoke-CliJson @("wait", "$hid", "--match", "host-fence-ok", "--timeout", "15")
  Write-CheckResult "window says known + not asking -> CLI send is typed" (
    $r.Code -eq 0 -and $w.Code -eq 0
  ) ($r.Text + $w.Text)
  $r = Invoke-CliJson @("send", "$hid", "1..3 | % { Write-Output ('tick' + `$_); Start-Sleep -Milliseconds 150 }", "--enter")
  $j = Send-ToHost @{ op = "send"; id = $hid; text = "x" }
  Write-CheckResult "output still arriving -> fence_unavailable 'still changing' (window says not asking)" (
    $j.ok -eq $false -and $j.error -eq "fence_unavailable" -and $j.data.message -match "still changing"
  ) ($j | ConvertTo-Json -Compress)
  $r = Invoke-CliJson @("send", "$hid", "Write-Output ('after' + '-settle')", "--enter")
  $w = Invoke-CliJson @("wait", "$hid", "--match", "after-settle", "--timeout", "15")
  Write-CheckResult "chilli-cli send waits for the output to settle and then types" (
    $r.Code -eq 0 -and $w.Code -eq 0
  ) ($r.Text + $w.Text)
  Start-Sleep -Milliseconds 1200
  Set-FakeWindow @{ fence = @{ "$hid" = @{ kind = "shell"; known = $true; asking = $true } } }
  $r = Invoke-CliJson @("send", "$hid", "x")
  Write-CheckResult "CLI send while asking -> session_asking, exit 3" (
    $r.Code -eq 3 -and $r.Json.error -eq "session_asking"
  ) $r.Text
  $requests = @(
    @{ l = "text"; text = "Write-Output ('leak' + '-a')`r" }
    @{ l = "keys enter"; keys = @("enter") }
    @{ l = "enter"; enter = $true }
    @{ l = "keys ctrl-c"; keys = @("ctrl-c") }
    @{ l = "text + enter"; text = "Write-Output ('leak' + '-b')"; enter = $true }
  )
  foreach ($req in $requests) {
    $lab = $req.l
    $req.Remove("l")
    $req.op = "send"
    $req.id = $hid
    $j = Send-ToHost $req
    Write-CheckResult ("raw pipe client (no CLI), asking: " + $lab + " -> session_asking") (
      $j.ok -eq $false -and $j.error -eq "session_asking"
    ) ($j | ConvertTo-Json -Compress)
  }
  Start-Sleep 1
  $c = Invoke-CliJson @("capture", "$hid", "--lines", "40")
  Write-CheckResult "nothing from the refused raw sends reached the terminal" (
    $c.Code -eq 0 -and (($c.Json.data.lines -join "`n") -notmatch "leak-")
  )
  $cases = @(
    @{ name = "known=false"; set = @{ fence = @{ "$hid" = @{ known = $false } } } }
    @{ name = "asking not a boolean"; set = @{ fence = @{ "$hid" = @{ known = $true; asking = "no" } } } }
    @{ name = "garbage reply"; set = @{ fence = @{}; uiMode = "garbage" } }
    @{ name = "reply over 256 KB"; set = @{ uiMode = "huge" } }
    @{ name = "slow window"; set = @{ uiMode = "slow" } }
    @{ name = "window down"; set = @{ uiMode = "down" } }
  )
  foreach ($case in $cases) {
    Set-FakeWindow $case.set
    Start-Sleep -Milliseconds 700
    $j = Send-ToHost @{ op = "send"; id = $hid; text = "Write-Output ('leak' + '-c')"; enter = $true }
    $inTime = $case.name -ne "slow window" -or $j.ms -lt 2500
    Write-CheckResult "raw client, $($case.name) -> fence_unavailable, without waiting long" (
      $j.ok -eq $false -and $j.error -eq "fence_unavailable" -and $inTime
    ) (($j | ConvertTo-Json -Compress) + " ms=" + $j.ms)
  }
  # wrong server identity: the window pipe served by node.exe from its own folder (not Chilli.exe next to the host)
  Stop-Tree $fakeWindow.Id
  Start-Sleep -Milliseconds 500
  $impostor = Start-FakePipe $NodeExe $name "--serve ui --all-known --enabled"
  Wait-Pipe "Chilli.ui.$name"
  $j = Send-ToHost @{ op = "send"; id = $hid; text = "Write-Output ('leak' + '-d')"; enter = $true }
  Write-CheckResult "impostor window (node.exe) says not asking -> still fence_unavailable" (
    $j.ok -eq $false -and $j.error -eq "fence_unavailable" -and $j.data.message -match "not served by Chilli"
  ) ($j | ConvertTo-Json -Compress)
  $c = Invoke-CliJson @("capture", "$hid", "--lines", "40")
  Write-CheckResult "no refused input ever reached the terminal" (($c.Json.data.lines -join "`n") -notmatch "leak-")
  # type-ahead guard and window-pipe client check
  Stop-Tree $impostor.Id
  Start-Sleep -Milliseconds 500
  $null = Start-FakePipe $installed.FakeExe $name "--serve ui --all-known"
  Wait-Pipe "Chilli.ui.$name"
  Start-Sleep 1
  $requests = @(
    @{ l = "two Enters"; text = "x"; keys = @("enter", "enter") }
    @{ l = "Enter in the middle"; text = "a`rb" }
    @{ l = "ESC in text"; text = "a$([char]27)[2J" }
    @{ l = "9 keys"; keys = @("up", "up", "up", "up", "up", "up", "up", "up", "up") }
  )
  foreach ($req in $requests) {
    $lab = $req.l
    $req.Remove("l")
    $req.op = "send"
    $req.id = $hid
    $j = Send-ToHost $req
    Write-CheckResult ("type-ahead guard refuses " + $lab) (
      $j.ok -eq $false -and $j.error -eq "bad_request"
    ) ($j | ConvertTo-Json -Compress)
  }
  # a script connecting to the host's window pipe and sending an input frame is dropped before any frame is read
  $refLog = Join-Path $env:CHILLI_DATA_DIR "local\window-pipe-refused.log"
  if (Test-Path $refLog) { Remove-Item $refLog }
  $wp = New-Object System.IO.Pipes.NamedPipeClientStream(".", "Chilli.daemon.$name", [System.IO.Pipes.PipeDirection]::InOut)
  $wp.Connect(3000)
  $payload = [Text.Encoding]::UTF8.GetBytes("Write-Output ('leak' + '-w')`r")
  $frame = New-Object byte[] (9 + $payload.Length)
  $frame[0] = [byte][char]'I'
  [BitConverter]::GetBytes([int]$hid).CopyTo($frame, 1)
  [BitConverter]::GetBytes([int]$payload.Length).CopyTo($frame, 5)
  $payload.CopyTo($frame, 9)
  try { $wp.Write($frame, 0, $frame.Length); $wp.Flush() } catch { }
  Start-Sleep 1
  $wp.Dispose()
  $c = Invoke-CliJson @("capture", "$hid", "--lines", "40")
  Write-CheckResult "powershell on the window pipe cannot type ('I' frame dropped, refusal logged)" (
    ($c.Json.data.lines -join "`n") -notmatch "leak-w" -and (Test-Path $refLog) -and ((Get-Content -Raw $refLog) -match "not Chilli.exe")
  )
  # created first: an empty host with no window exits
  $ids = @(1..5 | ForEach-Object { (Invoke-CliJson @("new", "--cwd", $work)).Json.data.id })
  $k = @(@($hid) + $ids | ForEach-Object { (Invoke-CliJson @("kill", [string]$_)).Json.error })
  $k = $k[1..5]
  Write-CheckResult "kill is rate limited (the 6th kill in a minute: rate_limited)" (
    $k[-1] -eq "rate_limited" -and @($k | Where-Object { $_ -eq "rate_limited" }).Count -eq 1
  ) ($k -join ",")
} finally {
  Stop-Started
}
Complete-WindowTest "CLI FENCE"
