using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Speaks SFTP (version 3) over the input and output of one "ssh -s <machine> sftp". Login, encryption and the identity check
// are the work of ssh. The other machine is not trusted: every length is checked, lists and reads have limits, and a message
// that is not valid closes the connection. Many requests can be open at once, which makes folders and files quick.
sealed class SftpError : Exception
{
    // Codes of the server
    public const int EndOfFile = 1,
        NotFound = 2,
        NoPermission = 3,
        Failure = 4,
        Unsupported = 8;

    // Codes of Chilli; those of the server are lower
    public const int Limit = 100,
        Lost = 101;

    public readonly int Code;

    public SftpError(int code, string message)
        : base(message)
    {
        Code = code;
    }
}

sealed class SftpAttrs
{
    public long Size = -1;
    public uint? Uid,
        Gid,
        Mode;
    public uint? MTime;
    public bool IsDir => Is(0x4000);
    public bool IsFile => Is(0x8000);
    public bool IsLink => Is(0xA000);

    // The top bits of a Unix mode say what kind of file it is.
    bool Is(uint kind)
    {
        return Mode.HasValue && (Mode.Value & 0xF000) == kind;
    }
}

sealed class SftpEntry
{
    public byte[] Raw;
    public SftpAttrs A;
}

sealed class SftpClient : IDisposable
{
    const byte INIT = 1,
        VERSION = 2,
        OPEN = 3,
        CLOSE = 4,
        READ = 5,
        WRITE = 6,
        SETSTAT = 9,
        OPENDIR = 11,
        READDIR = 12,
        REMOVE = 13,
        REALPATH = 16,
        STAT = 17,
        RENAME = 18,
        STATUS = 101,
        HANDLE = 102,
        DATA = 103,
        NAME = 104,
        ATTRS = 105,
        EXTENDED = 200;

    // For OPEN
    const uint ForRead = 0x01,
        ForWrite = 0x02,
        Create = 0x08,
        Truncate = 0x10,
        OnlyNew = 0x20;

    // Which attributes follow
    const uint HasSize = 0x01,
        HasOwner = 0x02,
        HasMode = 0x04,
        HasTimes = 0x08,
        HasExtended = 0x80000000;

    const uint PermissionBits = 0x1FF, // 0777
        NewFileMode = 0x1A4, // 0644
        PrivateMode = 0x180; // 0600

    const int MaxExtensions = 64,
        MaxExtendedAttrs = 1000,
        MaxNameBytes = 1024,
        FirstRequests = 4;
    const string NotValid = "The machine sent something that is not valid.",
        LostText = "The connection was lost.",
        SilentText = "The machine stopped answering.";

    public const int Chunk = 32768,
        Window = 64,
        MaxPacket = 512 * 1024;
    readonly Stream to,
        from;
    readonly object gate = new object();
    readonly ConcurrentDictionary<uint, TaskCompletionSource<(byte type, byte[] body)>> wait =
        new ConcurrentDictionary<uint, TaskCompletionSource<(byte, byte[])>>();
    int next;
    volatile bool dead;
    readonly HashSet<string> ext = new HashSet<string>();
    public int TimeoutMs = 30000;
    public Action Closed;
    public bool Dead => dead;
    public DateTime LastUse = DateTime.UtcNow;

    public SftpClient(Stream toServer, Stream fromServer)
    {
        to = toServer;
        from = fromServer;
    }

    // Waits for the login too. The caller gives the time limit, because the user may have to type a passphrase.
    public void Start(int ms)
    {
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() => ReadLoop(ready)) { IsBackground = true, Name = "sftp-read" }.Start();
        bool ok = false;
        try
        {
            lock (gate)
            {
                to.Write(new byte[] { 0, 0, 0, 5, INIT, 0, 0, 0, 3 }, 0, 9); // length, type, version
                to.Flush();
            }
            ok = ready.Task.Wait(ms) && ready.Task.Result;
        }
        catch { }
        if (!ok)
        {
            Dispose();
            throw new SftpError(SftpError.Lost, "The machine did not start its file service (sftp).");
        }
    }

    void ReadLoop(TaskCompletionSource<bool> ready)
    {
        try
        {
            var h = new byte[4];
            bool first = true;
            while (from.ReadAtLeast(h, 4, false) == 4)
            {
                uint len = BinaryPrimitives.ReadUInt32BigEndian(h);
                if (len < 5 || len > MaxPacket)
                    break; // not SFTP, for example the text of a login script
                var p = new byte[len];
                if (from.ReadAtLeast(p, p.Length, false) < p.Length)
                    break;
                var r = new Rd(p, 1);
                if (first)
                {
                    first = false;
                    if (p[0] != VERSION || r.U32() < 3)
                        break;
                    while (r.Left > 0)
                    {
                        string n = Encoding.ASCII.GetString(r.Bytes());
                        r.Bytes();
                        if (ext.Count < MaxExtensions)
                            ext.Add(n);
                    }
                    ready.TrySetResult(true);
                    continue;
                }
                uint id = r.U32();
                if (wait.TryRemove(id, out var w))
                    w.TrySetResult((p[0], p));
                else
                    break; // an answer nobody asked for
            }
        }
        catch { }
        ready.TrySetResult(false);
        Dispose();
    }

    public void Dispose()
    {
        lock (wait)
        {
            if (dead)
                return;
            dead = true;
        }
        try
        {
            to.Dispose();
        }
        catch { }
        try
        {
            from.Dispose();
        }
        catch { }
        foreach (var k in wait.Keys)
            if (wait.TryRemove(k, out var w))
                w.TrySetException(new SftpError(SftpError.Lost, LostText));
        try
        {
            Closed?.Invoke();
        }
        catch { }
    }

    // ---- Messages ----

    sealed class Rd
    {
        readonly byte[] b;
        int o;

        public Rd(byte[] b, int o)
        {
            this.b = b;
            this.o = o;
        }

        public int Left => b.Length - o;

        static SftpError Bad()
        {
            return new SftpError(SftpError.Limit, NotValid);
        }

        public uint U32()
        {
            if (Left < 4)
                throw Bad();
            uint v = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o));
            o += 4;
            return v;
        }

        public ulong U64()
        {
            ulong hi = U32();
            return (hi << 32) | U32();
        }

        public byte[] Bytes()
        {
            uint n = U32();
            if (n > Left)
                throw Bad();
            var r = new byte[n];
            Buffer.BlockCopy(b, o, r, 0, (int)n);
            o += (int)n;
            return r;
        }

        public SftpAttrs Attrs()
        {
            var a = new SftpAttrs();
            uint f = U32();
            if ((f & HasSize) != 0)
            {
                ulong s = U64();
                a.Size = s > long.MaxValue ? long.MaxValue : (long)s;
            }
            if ((f & HasOwner) != 0)
            {
                a.Uid = U32();
                a.Gid = U32();
            }
            if ((f & HasMode) != 0)
                a.Mode = U32();
            if ((f & HasTimes) != 0)
            {
                U32(); // last read
                a.MTime = U32();
            }
            if ((f & HasExtended) != 0)
            {
                uint n = U32();
                if (n > MaxExtendedAttrs)
                    throw Bad();
                for (uint i = 0; i < n; i++)
                {
                    Bytes();
                    Bytes();
                }
            }
            return a;
        }
    }

    sealed class Wr
    {
        readonly MemoryStream m = new MemoryStream();

        public Wr U32(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, v);
            m.Write(b);
            return this;
        }

        public Wr U64(ulong v)
        {
            return U32((uint)(v >> 32)).U32((uint)v);
        }

        public Wr Str(byte[] b, int o = 0, int n = -1)
        {
            if (n < 0)
                n = b.Length;
            U32((uint)n);
            m.Write(b, o, n);
            return this;
        }

        public Wr Str(string s)
        {
            return Str(Encoding.UTF8.GetBytes(s));
        }

        public byte[] Done()
        {
            return m.ToArray();
        }
    }

    Task<(byte type, byte[] body)> Ask(byte type, Wr w)
    {
        LastUse = DateTime.UtcNow;
        var body = w.Done();
        uint id = (uint)Interlocked.Increment(ref next);
        int len = 5 + body.Length; // type, number, body
        var tcs = new TaskCompletionSource<(byte, byte[])>(TaskCreationOptions.RunContinuationsAsynchronously);
        wait[id] = tcs;
        if (dead)
        {
            wait.TryRemove(id, out _);
            throw new SftpError(SftpError.Lost, LostText);
        }
        var p = new byte[4 + len];
        BinaryPrimitives.WriteInt32BigEndian(p, len);
        p[4] = type;
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(5), id);
        Buffer.BlockCopy(body, 0, p, 9, body.Length);
        try
        {
            lock (gate)
            {
                to.Write(p, 0, p.Length);
                to.Flush();
            }
        }
        catch
        {
            Dispose();
            throw new SftpError(SftpError.Lost, LostText);
        }
        return tcs.Task;
    }

    (byte type, byte[] body) Get(Task<(byte type, byte[] body)> t)
    {
        bool done;
        try
        {
            done = t.Wait(TimeoutMs);
        }
        catch (AggregateException e) when (e.InnerException is SftpError s)
        {
            throw s;
        }
        if (!done)
        {
            Dispose();
            throw new SftpError(SftpError.Lost, SilentText);
        }
        return t.Result;
    }

    static SftpError Status(byte[] body)
    {
        var r = new Rd(body, 5);
        uint c = r.U32();
        return new SftpError(
            (int)Math.Min(c, 99),
            c == SftpError.NotFound ? "Not found on the machine."
                : c == SftpError.NoPermission ? "The machine refused: no permission."
                : c == SftpError.Unsupported ? "The machine does not support this."
                : "The machine could not do that."
        );
    }

    byte[] Expect((byte type, byte[] body) a, byte want)
    {
        if (a.type == want)
            return a.body;
        if (a.type == STATUS)
            throw Status(a.body);
        Dispose();
        throw new SftpError(SftpError.Limit, NotValid);
    }

    void Ok((byte type, byte[] body) a)
    {
        var b = Expect(a, STATUS);
        if (new Rd(b, 5).U32() != 0)
            throw Status(b);
    }

    // ---- What it can do ----

    public SftpAttrs Stat(string path)
    {
        return new Rd(Expect(Get(Ask(STAT, new Wr().Str(path))), ATTRS), 5).Attrs();
    }

    public SftpAttrs TryStat(string path)
    {
        try
        {
            return Stat(path);
        }
        catch (SftpError e) when (e.Code < SftpError.Limit)
        {
            return null;
        }
    }

    public string RealPath(string path)
    {
        var r = new Rd(Expect(Get(Ask(REALPATH, new Wr().Str(path))), NAME), 5);
        if (r.U32() != 1)
            throw new SftpError(SftpError.Limit, NotValid);
        return Encoding.UTF8.GetString(r.Bytes());
    }

    byte[] Handle((byte type, byte[] body) a)
    {
        return new Rd(Expect(a, HANDLE), 5).Bytes();
    }

    // Does not wait for the answer.
    void CloseHandle(byte[] h)
    {
        try
        {
            Ask(CLOSE, new Wr().Str(h));
        }
        catch { }
    }

    // The names and attributes in one folder, at most cap. more: some were left out.
    public List<SftpEntry> List(string path, int cap, out bool more)
    {
        var res = new List<SftpEntry>();
        more = false;
        int seen = 0;
        var h = Handle(Get(Ask(OPENDIR, new Wr().Str(path))));
        try
        {
            var q = new Queue<Task<(byte type, byte[] body)>>();
            bool end = false;
            for (int i = 0; i < FirstRequests; i++)
                q.Enqueue(Ask(READDIR, new Wr().Str(h))); // one answer holds about a hundred names
            while (q.Count > 0)
            {
                var a = Get(q.Dequeue());
                if (a.type == STATUS)
                {
                    if (new Rd(a.body, 5).U32() == SftpError.EndOfFile)
                    {
                        end = true;
                        continue;
                    }
                    if (!end)
                        throw Status(a.body);
                    continue;
                }
                var r = new Rd(Expect(a, NAME), 5);
                uint n = r.U32();
                if (n == 0)
                {
                    end = true; // else an empty answer could go on for ever
                    continue;
                }
                for (uint i = 0; i < n; i++)
                {
                    var raw = r.Bytes();
                    r.Bytes();
                    var at = r.Attrs();
                    if (++seen > cap)
                    {
                        more = end = true;
                        break;
                    }
                    if (raw.Length > MaxNameBytes)
                    {
                        more = true;
                        continue;
                    }
                    if (res.Count >= cap)
                    {
                        more = end = true;
                        break;
                    }
                    res.Add(new SftpEntry { Raw = raw, A = at });
                }
                if (!end)
                    q.Enqueue(Ask(READDIR, new Wr().Str(h)));
            }
        }
        finally
        {
            CloseHandle(h);
        }
        return res;
    }

    // Replaces the attributes of links by those of what they point to. All are asked at once.
    public void FollowLinks(string dir, List<SftpEntry> list, int cap)
    {
        var ask = new List<(SftpEntry e, Task<(byte type, byte[] body)> t)>();
        foreach (var e in list)
            if (e.A.IsLink && ask.Count < cap)
            {
                string n = RemotePath.Name(e.Raw, out bool ok);
                if (n != null && ok)
                    ask.Add((e, Ask(STAT, new Wr().Str(RemotePath.Join(dir, n)))));
            }
        foreach (var x in ask)
        {
            var a = Get(x.t);
            if (a.type == ATTRS)
                x.e.A = new Rd(a.body, 5).Attrs();
        }
    }

    async Task<byte[]> ReadChunk(byte[] h, long off, int len)
    {
        var buf = new byte[len];
        int n = 0;
        while (n < len)
        {
            var a = await Ask(READ, new Wr().Str(h).U64((ulong)(off + n)).U32((uint)(len - n))).ConfigureAwait(false);
            if (a.type == STATUS)
            {
                if (new Rd(a.body, 5).U32() == SftpError.EndOfFile)
                    break;
                throw Status(a.body);
            }
            var d = new Rd(Expect(a, DATA), 5).Bytes();
            if (d.Length == 0)
                break;
            if (d.Length > len - n)
            {
                Dispose();
                throw new SftpError(SftpError.Limit, NotValid);
            }
            Buffer.BlockCopy(d, 0, buf, n, d.Length);
            n += d.Length;
        }
        if (n < len)
            Array.Resize(ref buf, n);
        return buf;
    }

    byte[] Wait(Task<byte[]> t)
    {
        try
        {
            if (!t.Wait(TimeoutMs))
            {
                Dispose();
                throw new SftpError(SftpError.Lost, SilentText);
            }
            return t.Result;
        }
        catch (AggregateException e) when (e.InnerException is SftpError s)
        {
            throw s;
        }
    }

    byte[] OpenFile(string path, uint flags, uint? mode = null)
    {
        var w = new Wr().Str(path).U32(flags);
        if (mode.HasValue)
            w.U32(HasMode).U32(mode.Value);
        else
            w.U32(0);
        return Handle(Get(Ask(OPEN, w)));
    }

    // Reads up to max bytes from start into dst, in order, and returns how many. stop is asked between the pieces.
    public long ReadTo(string path, long start, long max, Action<byte[]> dst, Func<bool> stop = null)
    {
        var h = OpenFile(path, ForRead);
        long total = 0;
        try
        {
            var q = new Queue<Task<byte[]>>();
            long off = 0;
            bool end = false;
            int window = FirstRequests; // grows, so small files need few requests
            while (true)
            {
                while (!end && q.Count < window && off < max)
                {
                    int n = (int)Math.Min(Chunk, max - off);
                    q.Enqueue(ReadChunk(h, start + off, n));
                    off += n;
                }
                if (q.Count == 0)
                    break;
                var b = Wait(q.Dequeue());
                if (window < Window)
                    window *= 2;
                if (!end && b.Length > 0)
                {
                    dst(b);
                    total += b.Length;
                }
                if (b.Length < Chunk && total < max)
                    end = true; // a short piece is the end of the file
                if (stop != null && stop())
                    throw new SftpError(SftpError.Limit, "Stopped.");
            }
        }
        finally
        {
            CloseHandle(h);
        }
        return total;
    }

    public byte[] ReadAll(string path, int max)
    {
        var ms = new MemoryStream();
        ReadTo(path, 0, max, b => ms.Write(b, 0, b.Length));
        return ms.ToArray();
    }

    // Fails when the name exists.
    public void WriteNew(string path, Stream src, uint mode, Action<long> progress = null, Func<bool> stop = null)
    {
        var h = OpenFile(path, ForWrite | Create | OnlyNew, mode);
        try
        {
            WriteHandle(h, src, progress, stop);
        }
        finally
        {
            CloseHandle(h);
        }
    }

    void WriteHandle(byte[] h, Stream src, Action<long> progress, Func<bool> stop)
    {
        var q = new Queue<Task<(byte type, byte[] body)>>();
        long off = 0;
        var buf = new byte[Chunk];
        while (true)
        {
            int n = 0,
                r;
            while (n < Chunk && (r = src.Read(buf, n, Chunk - n)) > 0)
                n += r;
            if (n == 0)
                break;
            q.Enqueue(Ask(WRITE, new Wr().Str(h).U64((ulong)off).Str(buf, 0, n)));
            off += n;
            while (q.Count >= Window)
                Ok(Get(q.Dequeue()));
            progress?.Invoke(off);
            if (stop != null && stop())
                throw new SftpError(SftpError.Limit, "Stopped.");
        }
        while (q.Count > 0)
            Ok(Get(q.Dequeue()));
        if (ext.Contains("fsync@openssh.com"))
            Ok(Get(Ask(EXTENDED, new Wr().Str("fsync@openssh.com").Str(h))));
    }

    public void SetMode(string path, uint mode)
    {
        Ok(Get(Ask(SETSTAT, new Wr().Str(path).U32(HasMode).U32(mode))));
    }

    public bool TrySetOwner(string path, uint uid, uint gid)
    {
        try
        {
            Ok(Get(Ask(SETSTAT, new Wr().Str(path).U32(HasOwner).U32(uid).U32(gid))));
            return true;
        }
        catch (SftpError e) when (e.Code < SftpError.Limit)
        {
            return false;
        }
    }

    public void Remove(string path)
    {
        Ok(Get(Ask(REMOVE, new Wr().Str(path))));
    }

    public void TryRemove(string path)
    {
        try
        {
            Remove(path);
        }
        catch { }
    }

    // Fails when b exists.
    public void RenameNew(string a, string b)
    {
        Ok(Get(Ask(RENAME, new Wr().Str(a).Str(b))));
    }

    public bool CanReplace => ext.Contains("posix-rename@openssh.com");

    public void RenameOver(string a, string b)
    {
        Ok(Get(Ask(EXTENDED, new Wr().Str("posix-rename@openssh.com").Str(a).Str(b))));
    }

    void Overwrite(string path, byte[] bytes)
    {
        var h = OpenFile(path, ForWrite | Truncate);
        try
        {
            WriteHandle(h, new MemoryStream(bytes), null, null);
        }
        finally
        {
            CloseHandle(h);
        }
    }

    static string Temp(string path)
    {
        return RemotePath.Join(RemotePath.Dir(path), ".chilli-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".part");
    }

    // Saves from the editor. Returns null when saved, CHANGED or DELETED as for local files (UserFile), else a message.
    // The whole new text is on the other side before the old file is touched. When the file belongs to someone else and the
    // new one cannot get the same owner, the old file is written in place, which keeps its owner and access rights.
    public string Save(string path, byte[] bytes, string expectHash, bool force)
    {
        string real;
        SftpAttrs st = TryStat(path);
        if (st == null)
        {
            if (!force)
                return "DELETED";
            real = path;
        }
        else
        {
            real = RealPath(path); // a link: write the file it points to
            if (!RemotePath.Parse(RemotePath.Make("aaaaaaaa", real), out _, out real))
                return "This is a link to a name Chilli cannot use.";
            st = Stat(real);
            if (!st.IsFile)
                return "This is not a normal file; it was not saved.";
            if (!force && !Same(real, expectHash))
                return "CHANGED";
        }
        string tmp = Temp(real);
        try
        {
            uint mode = st != null && st.Mode.HasValue ? st.Mode.Value & PermissionBits : NewFileMode;
            WriteNew(tmp, new MemoryStream(bytes), PrivateMode);
            if (st == null)
            {
                SetMode(tmp, mode);
                RenameNew(tmp, real);
                return null;
            }
            var ts = Stat(tmp);
            bool owner =
                ts.Uid == st.Uid && ts.Gid == st.Gid || st.Uid.HasValue && st.Gid.HasValue && TrySetOwner(tmp, st.Uid.Value, st.Gid.Value);
            var now = TryStat(real);
            if (!force && (now == null || now.Size != st.Size || now.MTime != st.MTime))
                return now == null ? "DELETED" : "CHANGED";
            if (owner && CanReplace)
            {
                SetMode(tmp, mode);
                RenameOver(tmp, real);
                return null;
            }
            if (!force && !Same(real, expectHash))
                return "CHANGED";
            string keep = tmp;
            tmp = null; // from here on the new text stays there until it is safely in place
            try
            {
                Overwrite(real, bytes);
            }
            catch (SftpError e)
            {
                return e.Message + " The file may be incomplete now; your full text is on the machine as " + RemotePath.Leaf(keep) + ".";
            }
            TryRemove(keep);
            return null;
        }
        catch (SftpError e) when (e.Code < SftpError.Limit)
        {
            return e.Message;
        }
        finally
        {
            if (tmp != null)
                TryRemove(tmp);
        }
    }

    bool Same(string real, string hash)
    {
        var cur = ReadAll(real, UserFile.MaxEdit + 1);
        return cur.Length <= UserFile.MaxEdit && TextCodec.Hash(cur, cur.Length) == hash;
    }

    // Uploads one file under a temporary name first. False when the name is taken; then nothing changed.
    public bool Upload(Stream src, string path, bool replace, Action<long> progress, Func<bool> stop)
    {
        var st = TryStat(path);
        if (st != null && (!replace || !st.IsFile))
            return false;
        string tmp = Temp(path);
        try
        {
            WriteNew(tmp, src, PrivateMode, progress, stop);
            SetMode(tmp, st != null && st.Mode.HasValue ? st.Mode.Value & PermissionBits : NewFileMode);
            if (st != null && CanReplace)
                RenameOver(tmp, path);
            else
            {
                if (st != null)
                {
                    Remove(path);
                    string t2 = tmp;
                    tmp = null;
                    try
                    {
                        RenameNew(t2, path);
                    }
                    catch (SftpError)
                    {
                        throw new SftpError(
                            SftpError.Limit,
                            "The old file is gone and the new one could not get its name. It is there as " + RemotePath.Leaf(t2) + "."
                        );
                    }
                    return true;
                }
                try
                {
                    RenameNew(tmp, path);
                }
                catch (SftpError e) when (e.Code == SftpError.Failure && !replace)
                {
                    return false;
                }
            }
            return true;
        }
        finally
        {
            if (tmp != null)
                TryRemove(tmp);
        }
    }
}
