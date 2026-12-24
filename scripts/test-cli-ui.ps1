# chilli-cli ui ... and the rules for typing in chilli-cli send, against a stand-in window and a stand-in session host
# (tests\fake-ui-pipe.js), so that every request and every refusal can be seen. No window is opened.
#   powershell -NoProfile -File scripts\test-cli-ui.ps1
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "cli-test.ps1")

$name = "uicli"
$data = Join-Path $RepoRoot ".test-profile\$name"
$work = Join-Path $data "work"
New-Item -ItemType Directory -Force $work | Out-Null
$installed = New-FakeInstallation (Join-Path $data "install")
$script:cli = $installed.Cli

# The stand-in host answers "_ctl" requests of the test on its own pipe.
function Set-Fake([hashtable]$Settings) { $null = Send-PipeRequest "Chilli.cli.$name" @{ op = "_ctl"; set = $Settings } }
function Reset-Fake { $null = Send-PipeRequest "Chilli.cli.$name" @{ op = "_ctl"; reset = $true } }
function Get-FakeLog([string]$ProfileName) { return (Send-PipeRequest "Chilli.cli.$ProfileName" @{ op = "_ctl" }).data.log }
function Get-LastRequest { return @((Get-FakeLog $name).ui)[-1] }
function Get-SendCount { return @((Get-FakeLog $name).sends).Count }

Set-CliProfile $name
if (Test-Pipe "Chilli.cli.$name") { throw "A server for profile $name is already running" }
try {
  $null = Start-FakePipe $installed.FakeExe $name
  Wait-Pipe "Chilli.ui.$name"

  # Switch off.
  $r = Invoke-CliJson @("ui", "enabled")
  Write-CheckResult "ui enabled (switch off): exit 0, enabled false, app/version" (
    $r.Code -eq 0 -and $r.Json.data.enabled -eq $false -and $r.Json.data.appVersion -eq "1.4.0"
  ) $r.Text
  $r = Invoke-Cli @("ui", "enabled")
  Write-CheckResult "ui enabled (human): 'Let an agent control the window: off'" (
    $r.Code -eq 0 -and $r.Text -match "control the window: off"
  ) $r.Text
  $r = Invoke-Cli @("ui", "state")
  Write-CheckResult "ui state while off: exit 3, friendly 'switch on ... in Settings'" (
    $r.Code -eq 3 -and $r.Text -match "disabled: switch on 'Let an agent control the window' in Settings"
  ) $r.Text
  $r = Invoke-CliJson @("ui", "split", "3", "--below")
  Write-CheckResult "ui split while off: --json error disabled, exit 3" ($r.Code -eq 3 -and $r.Json.error -eq "disabled") $r.Text
  $r = Invoke-Cli @("ui")
  Write-CheckResult "bare 'ui' prints the ui usage (exit 1)" ($r.Code -eq 1 -and $r.Text -match "chilli-cli ui split") $r.Text
  $r = Invoke-Cli @("ui", "help")
  Write-CheckResult "ui help (exit 0)" ($r.Code -eq 0 -and $r.Text -match "close-pane") $r.Text
  Set-Fake @{ enabled = $true }

  # State.
  $r = Invoke-CliJson @("ui", "state")
  Write-CheckResult "ui state --json: ok, 3 tabs, 1 view, active 3, panels" (
    $r.Code -eq 0 -and
    $r.Json.ok -and
    @($r.Json.data.tabs).Count -eq 3 -and
    $r.Json.data.activeTab -eq 3 -and
    $r.Json.data.views[0].tree.type -eq "split" -and
    $r.Json.data.panels.viewer.open
  ) $r.Text.Substring(0, [Math]::Min(300, $r.Text.Length))
  Write-CheckResult "ui state --json: one line in the CLI's shape {ok,error,data}" (
    $r.Text -notmatch "`n" -and $r.Text.StartsWith('{"ok":true,"error":null,"data":')
  )
  $r = Invoke-Cli @("ui", "state")
  $tree = $r.Text -replace "`r", ""
  Write-CheckResult "ui state (human): indented tree with split right 60% / split down 50% / panes" (
    $r.Code -eq 0 -and
    $tree -match "(?m)^    split right 60%$" -and
    $tree -match "(?m)^      pane 3$" -and
    $tree -match "(?m)^      split down 50%$" -and
    $tree -match "(?m)^        pane 7$"
  ) $r.Text
  Write-CheckResult "ui state (human): tabs with active marker, flags, group, panels" (
    $tree -match "(?m)^  \* \[3\] agent  \(claude, busy, pinned, view 1, group: Web shop\)" -and
    $tree -match "(?m)^  viewer: open$" -and
    $tree -match "(?m)^    \* folder  app"
  ) $r.Text
  Write-CheckResult "ui state (human): escape sequences in names are neutralised" (
    $r.Text -notmatch [char]27 -and $r.Text -match "build\?\[31mRED"
  ) $r.Text

  # Actions: exact requests reach the window.
  $r = Invoke-CliJson @("ui", "split", "3", "--below")
  $q = Get-LastRequest
  Write-CheckResult "ui split 3 --below -> {op:split, session:3, side:down, kind:shell}" (
    $r.Code -eq 0 -and
    $r.Json.data.newSession -ge 100 -and
    $q.op -eq "split" -and
    $q.session -eq 3 -and
    $q.side -eq "down" -and
    $q.kind -eq "shell" -and
    $null -eq $q.cwd
  ) $r.Text
  $r = Invoke-Cli @("ui", "split", "3", "--right", "--kind", "claude", "--cwd", $work)
  $q = Get-LastRequest
  Write-CheckResult "ui split --right --kind claude --cwd: prints the new id, full cwd sent" (
    $r.Code -eq 0 -and $r.Text -match "^\d+$" -and $q.side -eq "right" -and $q.kind -eq "claude" -and $q.cwd -eq $work
  ) $r.Text
  $requests = @((Get-FakeLog $name).ui).Count
  $wrong = 0
  $badUsages = @(
    , @("split", "3")
    , @("split", "3", "--right", "--below")
    , @("split", "3", "--down")
    , @("split", "--right")
    , @("split", "x", "--right")
    , @("split", "3", "--right", "--kind", "cmd")
    , @("split", "3", "--right", "--cwd", "\\server\share")
    , @("split", "3", "--right", "--cwd", (Join-Path $work "nope"))
    , @("focus")
    , @("move", "3")
    , @("move", "3", "--index", "1", "--none")
    , @("move", "3", "--target", "5")
    , @("move", "3", "--target", "5", "--edge", "diagonal")
    , @("move", "3", "--index", "-1")
    , @("rename", "3")
    , @("rename", "3", ("a" + [char]27 + "[31mb"))
    , @("rename", "3", ("x" * 201))
    , @("rename-group", "A")
    , @("group", "3")
    , @("group", "3", "G", "--none")
    , @("open-file", "\\server\share\a.txt")
    , @("open-file", (Join-Path $work "missing.txt"))
    , @("open-file", $work, "--line", "0")
    , @("panel", "preview", "on")
    , @("panel", "explorer", "yes")
    , @("processes", "x")
    , @("nosuch")
    , @("state", "extra")
  )
  foreach ($bad in $badUsages) {
    $r = Invoke-CliJson (@("ui") + $bad)
    if ($r.Code -ne 1 -or $r.Json.error -ne "bad_request") {
      $wrong++
      Write-CheckResult ("bad usage refused: ui " + ($bad -join " ")) $false $r.Text
    }
  }
  Write-CheckResult "bad usages: bad_request, exit 1, nothing sent to the window" (
    $wrong -eq 0 -and @((Get-FakeLog $name).ui).Count -eq $requests
  )
  $r = Invoke-CliJson @("ui", "focus", "5")
  $q = Get-LastRequest
  Write-CheckResult "ui focus 5" ($r.Code -eq 0 -and $q.op -eq "focus" -and $q.session -eq 5) $r.Text
  $r = Invoke-CliJson @("ui", "focus", "99")
  Write-CheckResult "ui focus unknown id: no_such_session, exit 1" ($r.Code -eq 1 -and $r.Json.error -eq "no_such_session") $r.Text
  $r = Invoke-CliJson @("ui", "move", "5", "--target", "3", "--edge", "top")
  $q = Get-LastRequest
  Write-CheckResult "ui move --target --edge" ($r.Code -eq 0 -and $q.target -eq 3 -and $q.edge -eq "top") $r.Text
  $r = Invoke-CliJson @("ui", "move", "5", "--index", "0")
  $q = Get-LastRequest
  Write-CheckResult "ui move --index 0" ($r.Code -eq 0 -and $q.index -eq 0) $r.Text
  $r = Invoke-CliJson @("ui", "move", "5", "--group", "Web shop")
  $q = Get-LastRequest
  Write-CheckResult "ui move --group NAME" ($r.Code -eq 0 -and $q.group -eq "Web shop") $r.Text
  $r = Invoke-CliJson @("ui", "move", "5", "--none")
  $q = Get-LastRequest
  Write-CheckResult "ui move --none sends group null" (
    $r.Code -eq 0 -and ($q.PSObject.Properties.Name -contains "group") -and $null -eq $q.group
  ) $r.Text
  $r = Invoke-CliJson @("ui", "close-pane", "5")
  $q = Get-LastRequest
  Write-CheckResult "ui close-pane" ($r.Code -eq 0 -and $q.op -eq "close-pane" -and $q.session -eq 5) $r.Text
  $r = Invoke-CliJson @("ui", "rename", "5", "build and test")
  $q = Get-LastRequest
  Write-CheckResult "ui rename with spaces" ($r.Code -eq 0 -and $q.name -eq "build and test") $r.Text
  $r = Invoke-CliJson @("ui", "rename-group", "Web shop", "Launch")
  $q = Get-LastRequest
  Write-CheckResult "ui rename-group" ($r.Code -eq 0 -and $q.group -eq "Web shop" -and $q.name -eq "Launch") $r.Text
  $r = Invoke-CliJson @("ui", "rename-group", "Nope", "X")
  Write-CheckResult "ui rename-group unknown: no_such_group, exit 1" ($r.Code -eq 1 -and $r.Json.error -eq "no_such_group") $r.Text
  $r = Invoke-CliJson @("ui", "group", "5", "Tools")
  $q = Get-LastRequest
  Write-CheckResult "ui group ID NAME" ($r.Code -eq 0 -and $q.group -eq "Tools") $r.Text
  $r = Invoke-CliJson @("ui", "group", "5", "--none")
  $q = Get-LastRequest
  Write-CheckResult "ui group ID --none sends group null" (
    $r.Code -eq 0 -and ($q.PSObject.Properties.Name -contains "group") -and $null -eq $q.group
  ) $r.Text
  $f = Join-Path $work "notes.md"
  Set-Content $f "# notes"
  $r = Invoke-CliJson @("ui", "open-file", $f, "--line", "5", "--editor")
  $q = Get-LastRequest
  Write-CheckResult "ui open-file --line --editor: full path, mode editor, line 5" (
    $r.Code -eq 0 -and $q.path -eq $f -and $q.mode -eq "editor" -and $q.line -eq 5
  ) $r.Text
  $r = Invoke-CliJson @("ui", "open-file", $work)
  $q = Get-LastRequest
  Write-CheckResult "ui open-file FOLDER: mode viewer" ($r.Code -eq 0 -and $q.path -eq $work -and $q.mode -eq "viewer") $r.Text
  $r = Invoke-CliJson @("ui", "panel", "explorer", "off")
  $q = Get-LastRequest
  Write-CheckResult "ui panel explorer off" ($r.Code -eq 0 -and $q.name -eq "explorer" -and $q.open -eq $false) $r.Text
  $r = Invoke-Cli @("ui", "processes")
  Write-CheckResult "ui processes (human): child tree, image names, no escapes" (
    $r.Code -eq 0 -and
    $r.Text -match "session 3  pwsh.exe  pid 4003" -and
    $r.Text -match "(?m)^  node.exe  pid 5003  parent 4003" -and
    $r.Text -notmatch [char]27
  ) $r.Text
  $r = Invoke-CliJson @("ui", "processes", "5")
  $q = Get-LastRequest
  Write-CheckResult "ui processes 5 --json" (
    $r.Code -eq 0 -and $q.session -eq 5 -and $r.Json.data.sessions[0].process.children[0].name -eq "node.exe"
  ) $r.Text
  $r = Invoke-Cli @("ui", "screenshot", "--full-page")
  $q = Get-LastRequest
  Write-CheckResult "ui screenshot --full-page: path and size" (
    $r.Code -eq 0 -and $q.fullPage -eq $true -and $r.Text -match "shot-1\.png  2800x1800"
  ) $r.Text
  # window-side refusals -> exit 3 / 1
  foreach ($c in @(@("refused", 3), @("rate_limited", 3), @("window_busy", 3), @("internal", 1))) {
    Set-Fake @{ force = @{ "close-pane" = $c[0] } }
    $r = Invoke-CliJson @("ui", "close-pane", "3")
    Write-CheckResult ("window answers " + $c[0] + ": exit " + $c[1]) (
      $r.Code -eq $c[1] -and $r.Json.error -eq $c[0] -and $r.Json.data.message -eq "forced by the test"
    ) $r.Text
  }
  Set-Fake @{ force = @{} }

  # The fence (3 = claude, 5 = shell on the fake host).
  Reset-Fake
  $r = Invoke-CliJson @("send", "3", "hello", "--enter")
  Write-CheckResult "fence: window says asking=false -> send reaches the host" ($r.Code -eq 0 -and (Get-SendCount) -eq 1) $r.Text
  Set-Fake @{ fence = @{ "3" = @{ kind = "claude"; known = $true; asking = $true }; "5" = @{ kind = "shell"; known = $true; asking = $true } } }
  foreach ($v in @(@("3", "y"), @("3", "--enter"), @("3", "--keys", "enter"), @("3", "--keys", "down,enter"), @("3", "1", "--enter"), @("5", "y", "--enter"))) {
    $r = Invoke-CliJson (@("send") + $v)
    Write-CheckResult ("fence: asking=true refuses send " + ($v -join " ") + " (exit 3, session_asking)") (
      $r.Code -eq 3 -and $r.Json.error -eq "session_asking" -and $r.Json.data.message -match "answer it yourself in the window"
    ) $r.Text
  }
  $r = Invoke-Cli @("send", "3", "y")
  Write-CheckResult "fence: human message on stderr" (
    $r.Code -eq 3 -and $r.Text -match "session_asking: input is refused while session 3 waits for a permission prompt"
  ) $r.Text
  Write-CheckResult "fence: none of the refused sends reached the host" ((Get-SendCount) -eq 1)
  $r = Invoke-CliJson @("send", "3", "y", "--force")
  $r2 = Invoke-CliJson @("send", "3", "y", "--no-fence")
  Write-CheckResult "no override flag: --force / --no-fence are bad_request, nothing sent" (
    $r.Code -eq 1 -and $r.Json.error -eq "bad_request" -and $r2.Code -eq 1 -and (Get-SendCount) -eq 1
  ) $r.Text
  $env:CHILLI_FENCE = "off"
  $env:CHILLI_UNFENCED = "1"
  $r = Invoke-CliJson @("send", "3", "y")
  Remove-Item Env:\CHILLI_FENCE, Env:\CHILLI_UNFENCED
  Write-CheckResult "no override variable: still session_asking" ($r.Code -eq 3 -and $r.Json.error -eq "session_asking") $r.Text
  Reset-Fake
  Set-Fake @{ fence = @{ "3" = @{ kind = "claude"; known = $true; asking = $true } } }
  $null = Invoke-CliJson @("list")
  $null = Invoke-CliJson @("status")
  Write-CheckResult "list/status are not fenced (no fence request to the window)" (
    @((Get-FakeLog $name).ui | Where-Object { $_.op -eq "fence" }).Count -eq 0
  )
  Set-Fake @{ fence = @{ "3" = @{ kind = "claude"; known = $false }; "5" = @{ known = $false } } }
  $r = Invoke-CliJson @("send", "3", "x")
  Write-CheckResult "fence: window does not know a claude session -> fence_unavailable (exit 3)" (
    $r.Code -eq 3 -and $r.Json.error -eq "fence_unavailable"
  ) $r.Text
  $r = Invoke-CliJson @("send", "5", "x")
  Write-CheckResult "fence: window does not know a SHELL session -> also refused (a shell tab can run claude)" (
    $r.Code -eq 3 -and $r.Json.error -eq "fence_unavailable" -and (Get-SendCount) -eq 0
  ) $r.Text
  Set-Fake @{ fence = @{ "3" = @{ kind = "claude"; known = $true; asking = "yes" } } }
  $r = Invoke-CliJson @("send", "3", "x")
  Write-CheckResult "fence: malformed asking value counts as unknown -> refused" (
    $r.Code -eq 3 -and $r.Json.error -eq "fence_unavailable"
  ) $r.Text
  Set-Fake @{ fence = @{}; enabled = $false }
  $r = Invoke-CliJson @("send", "3", "x")
  Write-CheckResult "fence works with the control switch OFF (asking=false -> allowed)" ($r.Code -eq 0 -and (Get-SendCount) -eq 1) $r.Text
  $r = Invoke-CliJson @("send", "999", "x")
  Write-CheckResult "send to an id the host does not know: no_such_session (exit 1)" (
    $r.Code -eq 1 -and $r.Json.error -eq "no_such_session" -and (Get-SendCount) -eq 1
  ) $r.Text
  # window unreachable / hostile
  foreach ($mode in @("down", "garbage", "notproto", "huge", "slow")) {
    Set-Fake @{ uiMode = $mode }
    if ($mode -eq "down") { Start-Sleep -Milliseconds 300 }
    $before = Get-SendCount
    $r = Invoke-CliJson @("send", "3", "x")
    Write-CheckResult ("fence: window " + $mode + " + claude session -> fence_unavailable, nothing sent") (
      $r.Code -eq 3 -and $r.Json.error -eq "fence_unavailable" -and (Get-SendCount) -eq $before
    ) ($r.Text + " ms=" + $r.Ms)
    $r = Invoke-CliJson @("send", "5", "x")
    Write-CheckResult ("fence: window " + $mode + " + shell session -> also fence_unavailable") (
      $r.Code -eq 3 -and $r.Json.error -eq "fence_unavailable" -and (Get-SendCount) -eq $before
    ) $r.Text
    $r = Invoke-CliJson @("ui", "state")
    $exp = @{ down = @("no_window", 1); garbage = @("bad_response", 1); notproto = @("bad_response", 1); huge = @("bad_response", 1); slow = @("timeout", 2) }[$mode]
    Write-CheckResult ("ui state with window " + $mode + ": " + $exp[0] + ", exit " + $exp[1] + ", no crash") (
      $r.Code -eq $exp[1] -and $r.Json.error -eq $exp[0]
    ) ($r.Text + " ms=" + $r.Ms)
    if ($mode -eq "slow") { Write-CheckResult "slow window: the CLI gives up after about 5 s" ($r.Ms -lt 8000 -and $r.Ms -ge 4500) ("ms=" + $r.Ms) }
  }
  Set-Fake @{ uiMode = "normal" }
  Wait-Pipe "Chilli.ui.$name"
  $r = Invoke-CliJson @("ui", "enabled")
  Write-CheckResult "window back: ui works again" ($r.Code -eq 0) $r.Text

  # Impostor window: the right pipe name served by node.exe (not the Chilli.exe next to the CLI).
  $impostor = "uicliimp"
  $null = Start-FakePipe $installed.FakeExe $impostor "--serve host"
  $null = Start-FakePipe $NodeExe $impostor "--serve ui --enabled"
  Wait-Pipe "Chilli.ui.$impostor"
  Wait-Pipe "Chilli.cli.$impostor"
  Set-CliProfile $impostor
  $r = Invoke-CliJson @("ui", "state")
  Write-CheckResult "impostor window (node.exe serves Chilli.ui): untrusted_window, refused" (
    $r.Code -eq 1 -and $r.Json.error -eq "untrusted_window" -and $r.Json.data.message -match "not by"
  ) $r.Text
  $r = Invoke-CliJson @("send", "3", "x")
  Write-CheckResult "impostor window says asking=false: claude send still refused (fence_unavailable)" (
    $r.Code -eq 3 -and $r.Json.error -eq "fence_unavailable" -and @((Get-FakeLog $impostor).sends).Count -eq 0
  ) $r.Text
  $r = Invoke-CliJson @("send", "5", "x")
  Write-CheckResult "impostor window: shell send refused too" (
    $r.Code -eq 3 -and $r.Json.error -eq "fence_unavailable" -and @((Get-FakeLog $impostor).sends).Count -eq 0
  ) $r.Text
  $env:CHILLI_PROFILE = "bad name!"
  $r = Invoke-CliJson @("ui", "state")
  Write-CheckResult "a bad profile name is refused before any pipe" ($r.Json.error -eq "bad_profile") $r.Text
} finally {
  Stop-Started
}
Complete-WindowTest "CLI UI"
