# chilli-cli against a real session host without a window, on the isolated profile "cli": who may serve the pipe, sessions,
# typing, waiting, reading the screen, and requests chilli-cli itself would never send.
# The host types only when the window says that the session asks nothing, so a stand-in window answers here; the rules for
# typing are tested in scripts\test-cli-ui.ps1.
#   powershell -NoProfile -File scripts\test-cli.ps1
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "cli-test.ps1")

$name = "cli"
$data = Join-Path $RepoRoot ".test-profile\$name"
$work = Join-Path $data "work"
New-Item -ItemType Directory -Force $work | Out-Null
$installed = New-FakeInstallation (Join-Path $data "install")
$script:cli = $installed.Cli
$impostor = Join-Path $env:TEMP "chilli-cli-impostor-$PID"

function Start-SessionHost([string]$Exe) { $null = Start-Hidden $Exe "--daemon" }

try {
  # Who may serve the pipe.
  Set-CliProfile "cliabsent"
  $r = Invoke-CliJson @("list")
  Write-CheckResult "no host: no_daemon, exit 1" ($r.Code -eq 1 -and $r.Json.error -eq "no_daemon") $r.Text

  $old = New-SilentPipe "Chilli.daemon.cliold"
  Set-CliProfile "cliold"
  $r = Invoke-CliJson @("list")
  $old.Dispose()
  Write-CheckResult "older host (no CLI pipe): host_too_old, exit 1" ($r.Code -eq 1 -and $r.Json.error -eq "host_too_old") $r.Text

  $fake = New-SilentPipe "Chilli.cli.clifake"
  Set-CliProfile "clifake"
  $r = Invoke-CliJson @("list")
  $fake.Dispose()
  Write-CheckResult "pipe served by a program that is not Chilli: untrusted_host" (
    $r.Code -eq 1 -and $r.Json.error -eq "untrusted_host"
  ) $r.Text

  # A real Chilli.exe in another folder: the path counts, not what the file says about itself.
  Copy-Item (Join-Path $RepoRoot "out") $impostor -Recurse
  Set-CliProfile "cliimp"
  Start-SessionHost (Join-Path $impostor "Chilli.exe")
  Wait-Pipe "Chilli.cli.cliimp"
  $r = Invoke-CliJson @("list")
  Write-CheckResult "a real Chilli.exe in another folder: untrusted_host, nothing sent" (
    $r.Code -eq 1 -and $r.Json.error -eq "untrusted_host" -and $r.Json.data.message -match "not by"
  ) $r.Text

  # Another program took the pipe name first: the host must not share it.
  $squatter = New-SilentPipe "Chilli.cli.clisquat" 4
  Set-CliProfile "clisquat"
  $reason = Join-Path $env:CHILLI_DATA_DIR "local\cli-pipe-error.txt"
  if (Test-Path $reason) { Remove-Item $reason }
  Start-SessionHost $installed.Exe
  for ($i = 0; $i -lt 30 -and -not (Test-Path $reason); $i++) { Start-Sleep -Milliseconds 500 }
  $r = Invoke-CliJson @("list")
  Write-CheckResult "taken CLI pipe: the host does not share the name and says why" (
    (Test-Path $reason) -and ((Get-Content -Raw $reason) -match "already taken")
  )
  Write-CheckResult "taken CLI pipe: the CLI refuses that program" ($r.Code -eq 1 -and $r.Json.error -eq "untrusted_host") $r.Text
  $squatter.Dispose()

  # The isolated host with the stand-in window.
  Set-CliProfile $name
  $null = Start-FakePipe $installed.FakeExe $name "--serve ui --all-known"
  Start-SessionHost $installed.Exe
  Wait-Pipe "Chilli.ui.$name"
  Wait-Pipe "Chilli.cli.$name"
  $r = Invoke-CliJson @("status")
  Write-CheckResult "status: answered by the host of this profile" ($r.Code -eq 0 -and $r.Json.data.profile -eq $name) $r.Text
  if ($r.Json.data.profile -ne $name) { throw "Not the host of profile $name" }

  $r = Invoke-CliJson @("new", "--cwd", $work, "--name", "cli test", "--cols", "100", "--rows", "30")
  Write-CheckResult "new: shell session in the work folder" (
    $r.Code -eq 0 -and $r.Json.data.id -ge 1000000 -and $r.Json.data.cwd -eq $work
  ) $r.Text
  $id = [string]$r.Json.data.id
  $r = Invoke-CliJson @("wait", $id, "--match", "PS ", "--timeout", "20")
  Write-CheckResult "wait --match: prompt appears (exit 0)" ($r.Code -eq 0 -and $r.Json.data.reason -eq "match") $r.Text
  $r = Invoke-CliJson @("send", $id, "Write-Output ('chilli' + '-cli-' + 'ok')", "--enter")
  Write-CheckResult "send text --enter" ($r.Code -eq 0) $r.Text
  $r = Invoke-CliJson @("wait", $id, "--match", "chilli-cli-ok", "--timeout", "15")
  Write-CheckResult "wait --match: command output (exit 0)" ($r.Code -eq 0) $r.Text
  $r = Invoke-CliJson @("wait", $id, "--idle", "1", "--timeout", "10")
  Write-CheckResult "wait --idle 1 (exit 0, reason idle)" ($r.Code -eq 0 -and $r.Json.data.reason -eq "idle") $r.Text
  $r = Invoke-CliJson @("wait", $id, "--match", "chilli-cli-ok", "--new-only", "--timeout", "2")
  Write-CheckResult "wait --new-only ignores old output: timeout, exit 2" ($r.Code -eq 2 -and $r.Json.error -eq "timeout") $r.Text
  $r = Invoke-Cli @("wait", $id, "--match", "never-printed-xyz", "--timeout", "2")
  Write-CheckResult "wait timeout (plain output): exit 2" ($r.Code -eq 2) $r.Text
  $r = Invoke-CliJson @("capture", $id, "--lines", "20")
  Write-CheckResult "capture --lines 20: rendered text has the output" (
    $r.Code -eq 0 -and (($r.Json.data.lines -join "`n") -match "(?m)^chilli-cli-ok$") -and $r.Json.data.lines.Count -le 20
  ) $r.Text
  $r = Invoke-CliJson @("capture", $id, "--screen")
  Write-CheckResult "capture --screen: exactly 'rows' lines" (
    $r.Code -eq 0 -and $r.Json.data.lines.Count -eq $r.Json.data.rows
  ) ("count " + $r.Json.data.lines.Count)
  $r = Invoke-Cli @("capture", $id, "--lines", "5")
  Write-CheckResult "capture (plain text)" ($r.Code -eq 0 -and $r.Text.Length -gt 0) $r.Text
  $r = Invoke-CliJson @("send", $id, "Start-Sleep 30")
  $r = Invoke-CliJson @("send", $id, "--enter")
  Start-Sleep 1
  $r = Invoke-CliJson @("send", $id, "--keys", "ctrl-c")
  Write-CheckResult "send --keys ctrl-c" ($r.Code -eq 0) $r.Text
  $r = Invoke-CliJson @("wait", $id, "--idle", "1", "--timeout", "8")
  $r = Invoke-CliJson @("send", $id, "Write-Output ('after' + '-ctrl-c')", "--enter")
  $r = Invoke-CliJson @("wait", $id, "--match", "after-ctrl-c", "--timeout", "10")
  Write-CheckResult "ctrl-c interrupted the sleep (next command ran at once)" ($r.Code -eq 0 -and $r.Json.data.waited_s -lt 8) $r.Text
  $r = Invoke-CliJson @("send", $id, "--keys", "nosuchkey")
  Write-CheckResult "send unknown key: bad_key, exit 1" ($r.Code -eq 1 -and $r.Json.error -eq "bad_key") $r.Text
  $r = Invoke-CliJson @("resize", $id, "90", "25")
  Write-CheckResult "resize (no window attached): applied" ($r.Code -eq 0 -and $r.Json.data.cols -eq 90) $r.Text
  $r = Invoke-CliJson @("list")
  Write-CheckResult "list --json has the session with its new size" (
    $r.Code -eq 0 -and @($r.Json.data | Where-Object { [string]$_.id -eq $id -and $_.cols -eq 90 -and $_.alive }).Count -eq 1
  ) $r.Text
  # 75 KB as UTF-8, but within the 32,767 characters of a command line.
  $big = ([string][char]0x0BB5) * 25000
  $r = Invoke-CliJson @("send", $id, $big)
  Write-CheckResult "send over 64 KiB: too_large" (
    $r.Code -eq 1 -and $r.Json.error -eq "too_large"
  ) $r.Text.Substring(0, [Math]::Min(200, $r.Text.Length))
  $r = Invoke-CliJson @("new", "--cwd", "\\server\share")
  Write-CheckResult "new --cwd UNC refused: bad_cwd" ($r.Code -eq 1 -and $r.Json.error -eq "bad_cwd") $r.Text
  $r = Invoke-CliJson @("new", "--cwd", (Join-Path $work "does-not-exist"))
  Write-CheckResult "new --cwd missing folder: bad_cwd" ($r.Code -eq 1 -and $r.Json.error -eq "bad_cwd") $r.Text
  $r = Invoke-CliJson @("new", "--kind", "cmd /c calc")
  Write-CheckResult "new --kind other than shell|claude refused" ($r.Code -eq 1) $r.Text
  $r = Invoke-CliJson @("new", "--name", "bad`r`nname", "--cwd", $work)
  Write-CheckResult "new --name with control characters refused" ($r.Code -eq 1) $r.Text
  $r = Invoke-CliJson @("send", "999", "x")
  Write-CheckResult "unknown id: no_such_session, exit 1" ($r.Code -eq 1 -and $r.Json.error -eq "no_such_session") $r.Text
  $r = Invoke-CliJson @("wait", $id)
  Write-CheckResult "wait without --match/--idle: bad_request" ($r.Code -eq 1 -and $r.Json.error -eq "bad_request") $r.Text

  # A session that ends.
  $r = Invoke-CliJson @("new", "--cwd", $work)
  $id2 = [string]$r.Json.data.id
  $r = Invoke-CliJson @("wait", $id2, "--match", "PS ", "--timeout", "20")
  $r = Invoke-CliJson @("send", $id2, "exit", "--enter")
  $r = Invoke-CliJson @("wait", $id2, "--match", "never-printed-xyz", "--timeout", "15")
  Write-CheckResult "session ended during wait: session_exited, exit 1" ($r.Code -eq 1 -and $r.Json.error -eq "session_exited") $r.Text
  $r = Invoke-CliJson @("send", $id2, "x")
  Write-CheckResult "send to an ended session: session_exited" ($r.Code -eq 1 -and $r.Json.error -eq "session_exited") $r.Text
  $r = Invoke-CliJson @("kill", $id2)

  # Requests chilli-cli would never send.
  $pipe = "Chilli.cli.$name"
  $s = Send-PipeLine $pipe '{"op":"new","kind":"shell","cwd":"\\\\?\\C:\\Windows"}'
  Write-CheckResult "pipe: device path cwd refused" ($s -match '"bad_cwd"') $s
  $s = Send-PipeLine $pipe '{"op":"new","kind":"shell","cmd":"calc.exe","cwd":"C:\\"}'
  $j = $s | ConvertFrom-Json
  if ($j.ok) { $null = Send-PipeLine $pipe ('{"op":"kill","id":' + $j.data.id + '}') }
  Write-CheckResult "pipe: a 'cmd' field is ignored (always the shell, never a command)" (
    $j.ok -and @(Get-CimInstance Win32_Process -Filter "Name='calc.exe' or Name='CalculatorApp.exe'" | Where-Object { $_.ParentProcessId -eq $j.data.pid }).Count -eq 0
  ) $s
  $s = Send-PipeLine $pipe 'not json'
  Write-CheckResult "pipe: garbage request answered with bad_request" ($s -match '"bad_request"') $s

  # Keeps the host alive: without a session it ends after 10 s.
  $keep = (Invoke-CliJson @("new", "--cwd", $work)).Json.data.id
  $r = Invoke-CliJson @("kill", $id)
  Write-CheckResult "kill" ($r.Code -eq 0 -and $r.Json.data.killed) $r.Text
  $r = Invoke-CliJson @("list")
  Write-CheckResult "killed session is gone from list" (@($r.Json.data | Where-Object { [string]$_.id -eq $id }).Count -eq 0) $r.Text
  $r = Invoke-CliJson @("send", $id, "x")
  Write-CheckResult "send after kill: no_such_session" ($r.Code -eq 1 -and $r.Json.error -eq "no_such_session") $r.Text

  if ($keep) { $null = Invoke-CliJson @("kill", [string]$keep) }
} finally {
  Stop-Started
  if (Test-Path $impostor) { Remove-Item $impostor -Recurse -Force -ErrorAction SilentlyContinue }
}
Complete-WindowTest "CLI"
