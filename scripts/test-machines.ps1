# My machines: an SSH server on this PC, in the throw-away WSL distribution of scripts\test-machines-server.sh.
#   powershell -NoProfile -File scripts\test-machines.ps1 [-Shots <folder>] [-Exe <Chilli.exe of another build>]
param([string]$Shots = "", [string]$Exe = "")
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "window-test.ps1")
Assert-UserAway

# The profile name is short because ssh cuts the key path in its question to 100 bytes, and Chilli then refuses to answer.
$distro = "chilli-ssh-test"
$test = New-WindowTest -Name ssh -NeedsCli -Exe $Exe -Shots $Shots -FakeClaude "fake-claude-perm.js" -Config @{
  agent = @{ uiControl = $true; uiRead = $true }
}
$env:CHILLI_SSH_CONFIG = Join-Path $test.Data "ssh_config"
Set-Content -Encoding ASCII $env:CHILLI_SSH_CONFIG "Host labbox`n HostName 127.0.0.1`n Port 22922`n User notmux`n"

$sshd = "-d", $distro, "-u", "root", "--", "/usr/sbin/sshd", "-D", "-e", "-o", "LogLevel=DEBUG1"
$log = Join-Path $test.Data "sshd.log"
$server = Start-Process wsl.exe -ArgumentList $sshd -WindowStyle Hidden -PassThru -RedirectStandardError $log
Start-Sleep -Seconds 4
if ($server.HasExited) { throw "The WSL distribution $distro is missing (scripts\test-machines-server.sh)" }
try {
  Start-TestWindow $test -Cwd $test.Work
  Invoke-WindowTest $test "test-machines-ui.js" @("--work", $test.Work, "--cli", $test.Cli)
} finally {
  Stop-TestWindow $test
  & wsl.exe --terminate $distro | Out-Null
}
Complete-WindowTest "MACHINES"
