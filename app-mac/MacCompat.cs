// The few Windows types that the shared code names, for a Mac. An alias wins over an imported name in every file, so
// the shared files stay as they are: "a Windows user" is a user id here, and a pipe is a socket in a folder that only
// this user can open.
global using NamedPipeServerStreamAcl = MacPipeServer;
global using PipeAccessRule = MacPipeRule;
global using PipeSecurity = MacPipeSecurity;
global using SecurityIdentifier = MacUser;
global using WindowsIdentity = MacIdentity;
using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Threading;

sealed class MacUser : IEquatable<MacUser>
{
    public readonly int Uid;

    public MacUser(int uid)
    {
        Uid = uid;
    }

    // The built-in accounts of Windows do not exist on a Mac.
    public MacUser(System.Security.Principal.WellKnownSidType kind, MacUser domain)
    {
        Uid = -1;
    }

    public MacUser(string text)
    {
        Uid =
            text != null && text.StartsWith("uid:") && int.TryParse(text.AsSpan(4), out int u)
                ? u
                : throw new ArgumentException("not a user");
    }

    public string Value => "uid:" + Uid;

    public bool Equals(MacUser o)
    {
        return o is not null && Uid >= 0 && Uid == o.Uid;
    }

    public override bool Equals(object o)
    {
        return Equals(o as MacUser);
    }

    public override int GetHashCode()
    {
        return Uid;
    }

    public override string ToString()
    {
        return Value;
    }
}

sealed class MacIdentity : IDisposable
{
    public MacUser User { get; private set; }

    public static MacIdentity GetCurrent()
    {
        return new MacIdentity { User = new MacUser(MacNative.getuid()) };
    }

    public void Dispose() { }
}

sealed class MacPipeRule
{
    public MacPipeRule(MacUser user, PipeAccessRights rights, System.Security.AccessControl.AccessControlType type) { }
}

sealed class MacPipeSecurity
{
    public void AddAccessRule(MacPipeRule r) { }

    public void SetOwner(MacUser u) { }

    public void SetAccessRuleProtection(bool a, bool b) { }
}

static class MacPipeServer
{
    const int ConnectTries = 3,
        ConnectWaitMs = 40;

    // CurrentUserOnly: .NET compares the user id of whoever connects and drops everybody else.
    public static NamedPipeServerStream Create(
        string name,
        PipeDirection dir,
        int max,
        PipeTransmissionMode mode,
        PipeOptions opts,
        int inBuf,
        int outBuf,
        MacPipeSecurity sec
    )
    {
        if ((opts & PipeOptions.FirstPipeInstance) != 0)
            DropLeftover(name);
        return new NamedPipeServerStream(name, dir, max, PipeTransmissionMode.Byte, opts | PipeOptions.CurrentUserOnly, inBuf, outBuf);
    }

    // Windows forgets a pipe when its program ends; here its file stays, and a new first instance would be refused
    // for ever. Only a socket that refuses every try is removed; one that answers, or any other file, stays. A busy
    // server can refuse too, but callers hold the lock of the window or the session host (MacProgram.cs), so no
    // second one can be alive.
    public static bool DropLeftover(string name)
    {
        if (!Path.IsPathFullyQualified(name) || !File.Exists(name))
            return false;
        for (int i = 0; i < ConnectTries; i++)
        {
            if (i > 0)
                Thread.Sleep(ConnectWaitMs);
            try
            {
                using (var c = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
                    c.Connect(new UnixDomainSocketEndPoint(name));
                return false;
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionRefused) { }
            catch
            {
                return false;
            }
        }
        try
        {
            File.Delete(name);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
