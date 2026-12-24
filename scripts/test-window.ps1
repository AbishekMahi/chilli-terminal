# Sets the size of one test window, found by the full path of its program. It stays where the program put it: off-screen, not
# active (app\TestWindow.cs). Never touches an installed Chilli.
#   powershell -NoProfile -File scripts\test-window.ps1 -Exe <out\Chilli.exe> [-Width 1400] [-Height 900]
#   -Visible   only for a window started with scripts\test-instance.ps1 -Visible: on the screen, in front
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [int]$Width = 1400,
  [int]$Height = 900,
  [switch]$Visible
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$Exe = [IO.Path]::GetFullPath($Exe)
if ($Exe -match '\\bin\\[^\\]+$') { throw "Refusing to touch an installed Chilli" }

if (-not ("ChilliTest.Placement" -as [type])) {
  Add-Type -Namespace ChilliTest -Name Placement -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
'@
}
$ShowNoActivate = 4
$ShowRestore = 9
$FlagShow = 0x0040
$FlagNoActivate = 0x0010
$OffScreenLeft = -20000
$BelowOthers = [IntPtr]1

$window = Get-CimInstance Win32_Process -Filter "Name='Chilli.exe'" |
  Where-Object { $_.ExecutablePath -ieq $Exe -and $_.CommandLine -notmatch "--daemon" } |
  Select-Object -First 1
if (-not $window) { throw "No test window running from $Exe" }
$handle = (Get-Process -Id $window.ProcessId).MainWindowHandle
if ($handle -eq [IntPtr]::Zero) { throw "Window handle not found" }

if ($Visible) {
  [void][ChilliTest.Placement]::ShowWindow($handle, $ShowRestore)
  [void][ChilliTest.Placement]::SetWindowPos($handle, [IntPtr]::Zero, 40, 40, $Width, $Height, $FlagShow)
  [void][ChilliTest.Placement]::SetForegroundWindow($handle)
} else {
  [void][ChilliTest.Placement]::ShowWindow($handle, $ShowNoActivate)
  [void][ChilliTest.Placement]::SetWindowPos($handle, $BelowOthers, $OffScreenLeft, 0, $Width, $Height, $FlagShow -bor $FlagNoActivate)
}
Write-Host "Window $($window.ProcessId) -> ${Width}x${Height}"
