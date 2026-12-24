# The watcher answers the real, signed-in Claude Code: a few short prompts on a cheap model.
#   powershell -NoProfile -File scripts\test-watcher-real.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

# A Claude started by another Claude behaves differently.
Get-ChildItem Env: | Where-Object { $_.Name -match "^(CLAUDE|AI_AGENT)" } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
$claude = @{ command = "claude --model haiku --permission-mode default --setting-sources project --strict-mcp-config" }
$agent = @{ uiControl = $true; uiType = $true; uiAnswer = $true; uiRead = $true }
$test = New-WindowTest -Name watcherreal -NeedsCli -Config @{ claude = $claude; agent = $agent } -Shots $Shots
try {
  Start-TestWindow $test -Cwd $test.Work -Width 1440
  Invoke-WindowTest $test "test-watcher-real-ui.js" @("--work", $test.Work, "--cli", $test.Cli)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "WATCHER, REAL CLAUDE"
