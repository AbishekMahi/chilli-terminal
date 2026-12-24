using System;

// When is a window a hidden test window?
// - never without a profile name, so never in a normal install;
// - CHILLI_TEST_VISIBLE=1: no. CHILLI_TEST_HIDDEN=1: yes;
// - otherwise yes when the data of the profile is inside a ".test-profile" folder. A profile for daily use keeps its
// data elsewhere.
static class TestWindowRule
{
    public static bool Hidden(string profile, string dataDir, string visible, string hidden)
    {
        if (string.IsNullOrEmpty(profile))
            return false;
        if (visible == "1")
            return false;
        return hidden == "1" || Array.IndexOf((dataDir ?? "").ToLowerInvariant().Split('\\', '/'), ".test-profile") >= 0;
    }

    public const int FarX = -20000;
    const int EdgeRoom = 100;

    // Where the window goes when something moves, shows or maximises it: never over the left edge of the first
    // screen.
    public static int KeepOff(int x, int width, int screensLeft)
    {
        return x + Math.Max(width, 0) > screensLeft - EdgeRoom ? FarX : x;
    }
}
