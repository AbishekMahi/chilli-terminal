# The texts of all visible windows and controls of one process, a button press, or a picture drawn by the window itself
# (PrintWindow, so it works off-screen and shows nothing else of the desktop).
#   powershell -NoProfile -File tests\win-text.ps1 -ProcessId <id> [-Shot <file.png>]
#   ... -Click <text>                          presses the button with that text
#   ... -PlaceWidth <n> [-PlaceHeight <n>]     shows the window off-screen, behind everything, without focus; 1 keeps its size
param(
  [Parameter(Mandatory = $true)][int]$ProcessId,
  [string]$Shot = "",
  [int]$PlaceWidth = 0,
  [int]$PlaceHeight = 900,
  [string]$Click = ""
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

public static class WindowText {
  const int WM_GETTEXT = 0x0D, BM_CLICK = 0xF5, AbortIfHung = 2, MaxText = 4000, AnswerMs = 1000;
  const int ShowWithoutFocus = 4, RenderFullContent = 2, SmallestWidth = 100, OffScreenX = -3200, OffScreenY = 40;
  const uint NoActivate = 0x10;
  static readonly IntPtr Bottom = (IntPtr)1;

  delegate bool EnumProc(IntPtr window, IntPtr data);
  struct Rect { public int Left, Top, Right, Bottom; }

  [DllImport("user32")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
  [DllImport("user32")] static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr data);
  [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
  [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
  [DllImport("user32")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
  [DllImport("user32")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
  [DllImport("user32")] static extern bool ShowWindow(IntPtr window, int command);
  [DllImport("user32")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
  [DllImport("user32")] static extern bool PrintWindow(IntPtr window, IntPtr target, int flags);
  [DllImport("user32")] public static extern bool SetProcessDPIAware();
  [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
  [DllImport("user32", CharSet = CharSet.Unicode)]
  static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr w, StringBuilder text, int flags, int ms, out IntPtr result);

  static string TextOf(IntPtr window) {
    var text = new StringBuilder(MaxText);
    IntPtr result;
    SendMessageTimeout(window, WM_GETTEXT, (IntPtr)MaxText, text, AbortIfHung, AnswerMs, out result);
    return text.ToString();
  }

  static List<IntPtr> WindowsOf(int processId) {
    var found = new List<IntPtr>();
    EnumWindows((window, data) => {
      uint owner;
      GetWindowThreadProcessId(window, out owner);
      if (owner == processId) found.Add(window);
      return true;
    }, IntPtr.Zero);
    return found;
  }

  static List<IntPtr> ChildrenOf(IntPtr window) {
    var found = new List<IntPtr>();
    EnumChildWindows(window, (child, data) => { found.Add(child); return true; }, IntPtr.Zero);
    return found;
  }

  public static List<string> Texts(int processId) {
    var texts = new List<string>();
    foreach (var window in WindowsOf(processId)) {
      if (!IsWindowVisible(window)) continue;
      texts.Add("[window] " + TextOf(window));
      foreach (var child in ChildrenOf(window)) {
        var text = TextOf(child);
        if (text.Length > 0) texts.Add(text);
      }
    }
    return texts;
  }

  // A program started hidden has no MainWindowHandle, so its biggest window with a title is taken.
  public static IntPtr BiggestWindow(int processId) {
    var best = IntPtr.Zero;
    long bestArea = 0;
    foreach (var window in WindowsOf(processId)) {
      var title = new StringBuilder(200);
      GetWindowText(window, title, title.Capacity);
      Rect r;
      GetWindowRect(window, out r);
      long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
      if (title.Length == 0 || area <= bestArea) continue;
      bestArea = area;
      best = window;
    }
    return best;
  }

  public static void Place(IntPtr window, int width, int height) {
    if (width < SmallestWidth) {
      Rect r;
      GetWindowRect(window, out r);
      width = r.Right - r.Left;
      height = r.Bottom - r.Top;
    }
    SetWindowPos(window, Bottom, OffScreenX, OffScreenY, width, height, NoActivate);
    ShowWindow(window, ShowWithoutFocus);
    // Showing it can move it: set the place again.
    SetWindowPos(window, Bottom, OffScreenX, OffScreenY, width, height, NoActivate);
  }

  public static bool Click(int processId, string text) {
    foreach (var window in WindowsOf(processId))
      foreach (var child in ChildrenOf(window))
        if (TextOf(child) == text) return PostMessage(child, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
    return false;
  }

  public static void Shot(IntPtr window, string file) {
    Rect r;
    GetWindowRect(window, out r);
    using (var picture = new Bitmap(Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top))) {
      using (var graphics = Graphics.FromImage(picture)) {
        var target = graphics.GetHdc();
        PrintWindow(window, target, RenderFullContent);
        graphics.ReleaseHdc(target);
      }
      picture.Save(file, ImageFormat.Png);
    }
  }
}
'@
[void][WindowText]::SetProcessDPIAware()   # real pixels: otherwise a scaled display cuts the picture

if ($Click) {
  if (-not [WindowText]::Click($ProcessId, $Click)) { throw "No button: $Click" }
  return
}
$main = [WindowText]::BiggestWindow($ProcessId)
if ($PlaceWidth) {
  if ($main -eq [IntPtr]::Zero) { throw "No window for process $ProcessId" }
  [WindowText]::Place($main, $PlaceWidth, $PlaceHeight)
  return
}
[WindowText]::Texts($ProcessId)
if ($Shot) { [WindowText]::Shot($main, $Shot) }
