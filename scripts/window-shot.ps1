# Picture of one test window as the screen would show it, with the preview's native child window, which a picture of the page
# does not contain. The window may be off-screen or behind others. Refuses an installed Chilli.
#   powershell -NoProfile -File scripts\window-shot.ps1 -Exe <out\Chilli.exe> -Out shot.png
param([Parameter(Mandatory = $true)][string]$Exe, [Parameter(Mandatory = $true)][string]$Out)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$Exe = [IO.Path]::GetFullPath($Exe)
if ($Exe -match '\\bin\\[^\\]+$') { throw "Refusing to touch an installed Chilli" }

Add-Type -AssemblyName System.Drawing
Add-Type -Namespace ChilliTest -Name Picture -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
'@
$RenderFullContent = 2
# Real pixel sizes on a scaled display, else the picture is cut off.
[void][ChilliTest.Picture]::SetProcessDPIAware()

$window = Get-CimInstance Win32_Process -Filter "Name='Chilli.exe'" |
  Where-Object { $_.ExecutablePath -ieq $Exe -and $_.CommandLine -notmatch "--daemon" } |
  Select-Object -First 1
if (-not $window) { throw "No test window running from $Exe" }
$handle = (Get-Process -Id $window.ProcessId).MainWindowHandle

$rect = New-Object ChilliTest.Picture+Rect
[void][ChilliTest.Picture]::GetWindowRect($handle, [ref]$rect)
$bitmap = New-Object System.Drawing.Bitmap ($rect.Right - $rect.Left), ($rect.Bottom - $rect.Top)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$target = $graphics.GetHdc()
[void][ChilliTest.Picture]::PrintWindow($handle, $target, $RenderFullContent)
$graphics.ReleaseHdc($target)
$graphics.Dispose()
$bitmap.Save([IO.Path]::GetFullPath($Out), [System.Drawing.Imaging.ImageFormat]::Png)
$bitmap.Dispose()
Write-Host "Window $($window.ProcessId) -> $Out"
