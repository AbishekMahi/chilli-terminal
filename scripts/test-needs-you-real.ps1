# The list of sessions that wait for the user, with the real, signed-in Claude Code: a few short prompts on a cheap model.
# Start it by hand.
#   powershell -NoProfile -File scripts\test-needs-you-real.ps1 [-Shots <folder>]
param([string]$Shots = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

# A Claude started by another Claude behaves differently.
Get-ChildItem Env: | Where-Object { $_.Name -match "^(CLAUDE|AI_AGENT)" } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
$claude = @{ command = "claude --model haiku --permission-mode default --setting-sources project --strict-mcp-config" }
$test = New-WindowTest -Name needsyoureal -Config @{ claude = $claude } -Shots $Shots
try {
  Start-TestWindow $test -Cwd $test.Work -Width 1440
  Invoke-WindowTest $test "test-needs-you-real-ui.js" @("--work", $test.Work)
} finally {
  Stop-TestWindow $test
}
Complete-WindowTest "NEEDS YOU, REAL CLAUDE"
