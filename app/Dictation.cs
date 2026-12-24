#if MAC
using AppKit;
using ObjCRuntime;
#else
using System;
using System.Runtime.InteropServices;
#endif

// Voice input for the message box with the system's own dictation (Windows: Win+H). It types into the field that has
// the keyboard; Chilli never hears or stores anything.
static class Dictation
{
#if MAC
    public static bool Start()
    {
        return NSApplication.SharedApplication.SendAction(new Selector("startDictation:"), null, NSApplication.SharedApplication);
    }
#else
    [DllImport("user32")]
    static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    public static bool Start()
    {
        const byte win = 0x5B,
            h = 0x48;
        const uint up = 2;
        keybd_event(win, 0, 0, UIntPtr.Zero);
        keybd_event(h, 0, 0, UIntPtr.Zero);
        keybd_event(h, 0, up, UIntPtr.Zero);
        keybd_event(win, 0, up, UIntPtr.Zero);
        return true;
    }
#endif
}
