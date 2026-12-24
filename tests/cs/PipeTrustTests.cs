using System;
using System.Security.Principal;

// Who may serve the chilli-cli pipe (app\PipeTrust.cs). Pure decision with made-up facts, so wrong-user and
// unreadable-process cases are covered without a second Windows account.
static class PipeTrustTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        var me = WindowsIdentity.GetCurrent().User;
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        const string exe = @"C:\Apps\Chilli\bin\Chilli.exe";
        PipeTrust.Facts F(uint? pid, string img, SecurityIdentifier u) =>
            new PipeTrust.Facts
            {
                Pid = pid,
                Image = img,
                User = u,
            };
        T("trust: same user + the Chilli.exe next to chilli-cli", () => PipeTrust.Check(F(42, exe, me), me, exe) == null);
        T("trust: path compare ignores case", () => PipeTrust.Check(F(42, exe.ToUpperInvariant(), me), me, exe) == null);
        T("trust: unreadable PID refused", () => PipeTrust.Check(F(null, exe, me), me, exe) != null);
        T("trust: unreadable user refused", () => PipeTrust.Check(F(42, exe, null), me, exe) != null);
        T("trust: another user (SID mismatch) refused", () => PipeTrust.Check(F(42, exe, system), me, exe) != null);
        T("trust: unreadable image refused", () => PipeTrust.Check(F(42, null, me), me, exe) != null);
        T(
            "trust: an Chilli.exe in another folder refused (version strings do not count)",
            () => PipeTrust.Check(F(42, @"C:\Temp\x\Chilli.exe", me), me, exe) != null
        );
        T("trust: a look-alike path refused", () => PipeTrust.Check(F(42, @"C:\Apps\Chilli\bin\Chilli.exe.evil.exe", me), me, exe) != null);
        T("trust: no facts at all refused", () => PipeTrust.Check(null, me, exe) != null);
        T("trust: missing own SID refused", () => PipeTrust.Check(F(42, exe, me), null, exe) != null);
    }
}
