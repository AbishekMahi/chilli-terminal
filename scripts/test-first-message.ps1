# First messages for Claude with quotes, shell characters and other scripts arrive once, whole and as one paste, and never on
# the command line. tests\fake-claude-echo.js records what it receives.
#   powershell -NoProfile -File scripts\test-first-message.ps1
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

# Characters outside ASCII are written as codes: Windows PowerShell reads this file with the code page of the PC.
$curly = "it's $([char]0x2018)curly$([char]0x2019) $([char]0x201C)double$([char]0x201D)"
$tamil = -join (0x0BB5, 0x0BA3, 0x0B95, 0x0BCD, 0x0B95, 0x0BAE, 0x0BCD | ForEach-Object { [char]$_ })
$messages = @(
  'say "hi" & calc & "bye"'
  'a|b > out.txt < in.txt'
  '^caret ^& %PATH% %USERPROFILE%'
  '--dangerously-skip-permissions'
  "line one`nline two"
  $curly
  "$tamil unicode"
  'x" ; Start-Process calc ; "y $(calc)'
  ('long ' + ('0123456789abcdef' * 512))
)
$commandLineMessage = '100% & | < > ^ done -- not a flag'

$test = New-WindowTest -Name firstmessage -FakeClaude "fake-claude-echo.js" -OwnTranscripts -Config @{ help = @{ tourDone = $true } }
try {
  Start-TestWindow $test
  # The page quotes a message as web\launchers.js does: every quote character doubled. The script goes through a file because
  # Windows PowerShell breaks quotes in the arguments of a program.
  $list = [regex]::Replace(($messages | ConvertTo-Json -Compress), '[^\x00-\x7F]', { param($m) '\u{0:x4}' -f [int][char]$m.Value })
  $folder = $test.Work.Replace("\", "\\")
  $script = @"
(() => {
  const quote = s => "'" + s.replace(/['\u2018\u2019\u201A\u201B]/g, q => q + q) + "'";
  const messages = $list;
  for (const m of messages) newTab("claude", { cwd: "$folder", args: "--model opus " + quote(m) });
  return messages.length;
})()
"@
  $scriptFile = Join-Path $test.Data "open-tabs.js"
  [IO.File]::WriteAllText($scriptFile, $script)
  $opened = Invoke-Quiet "node.exe" @((Join-Path $TestsFolder "cdp.js"), "evalfile", $scriptFile, "--port", $test.Port)
  Write-Host "opened $opened Claude tabs"
  Invoke-ChilliCommand $test @("--claude", "--cwd", "`"$($test.Work)`"", "--prompt", "`"$commandLineMessage`"")
  Start-QuietSleep 25

  $received = @(Get-ChildItem $test.Transcripts -Filter "received-*.bin" |
    ForEach-Object { [IO.File]::ReadAllText($_.FullName, [Text.Encoding]::UTF8) })
  $commandLines = @(Get-ChildItem $test.Transcripts -Filter "argv-*.json" | ForEach-Object { Get-Content -Raw $_.FullName }) -join "`n"
  $expected = $messages.Count + 1
  Write-CheckResult "every Claude tab started ($expected)" ($received.Count -eq $expected) $received.Count

  $escape = [char]27
  foreach ($message in $messages + $commandLineMessage) {
    $label = if ($message.Length -gt 40) { $message.Substring(0, 40) + "... ($($message.Length))" } else { $message }
    $pasted = "$escape[200~" + $message.Replace("`n", "`r") + "$escape[201~`r"
    $arrived = @($received | Where-Object { $_ -ceq $pasted }).Count
    Write-CheckResult "arrived once, whole, as one paste and Enter: $label" ($arrived -eq 1) "$arrived times"
    $start = ($message -split "`n")[0]
    $start = $start.Substring(0, [Math]::Min(30, $start.Length))
    Write-CheckResult "not on the command line: $label" (-not $commandLines.Contains($start))
  }
  Write-CheckResult "options still reach Claude" ($commandLines -match '"--model","opus"')
  Write-CheckResult "a message never becomes an option" ($commandLines -notmatch "dangerously")
  $calculators = @(Get-Process -Name calc, CalculatorApp -ErrorAction SilentlyContinue |
    Where-Object { $_.StartTime -gt (Get-Date).AddMinutes(-3) })
  Write-CheckResult "no program was started by a message" ($calculators.Count -eq 0)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "FIRST MESSAGE"
