using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// WebKit does not ask Chilli about each picture, script or socket of a page. So while agents use websites, their traffic goes
// through this small SOCKS5 server on this Mac: it looks the name up, refuses every address that is not on the internet, and
// connects to exactly the address it judged, so a name cannot change in between. It reads nothing: https stays closed.
// It has no window code and is unit tested on Windows too.
sealed class WebFilter : IDisposable
{
    const int MaxConnections = 512,
        BufferBytes = 16 * 1024,
        HelloMs = 10000,
        ConnectMs = 15000,
        Version = 5,
        Connect = 1,
        Refused = 2, // the answers of SOCKS5
        Unreachable = 4,
        NotSupported = 7;

    readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
    readonly SemaphoreSlim places = new SemaphoreSlim(MaxConnections);
    readonly CancellationTokenSource ended = new CancellationTokenSource();
    readonly Func<IPAddress[], bool> fine;

    public int Port { get; }

    public WebFilter(Func<IPAddress[], bool> fine)
    {
        this.fine = fine;
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(Accept);
    }

    public void Dispose()
    {
        ended.Cancel();
        listener.Stop();
    }

    async Task Accept()
    {
        try
        {
            while (true)
            {
                await places.WaitAsync(ended.Token);
                var c = await listener.AcceptSocketAsync(ended.Token);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using (c)
                            await Serve(c);
                    }
                    catch (Exception e) when (e is IOException || e is SocketException || e is OperationCanceledException) { } // it left
                    finally
                    {
                        places.Release();
                    }
                });
            }
        }
        catch (Exception e) when (e is OperationCanceledException || e is SocketException || e is ObjectDisposedException) { } // Chilli ends
    }

    async Task Serve(Socket c)
    {
        c.NoDelay = true;
        using (var page = new NetworkStream(c, false))
        using (var hello = CancellationTokenSource.CreateLinkedTokenSource(ended.Token))
        {
            hello.CancelAfter(HelloMs);
            var b = new byte[256];
            await page.ReadExactlyAsync(b.AsMemory(0, 2), hello.Token);
            if (b[0] != Version)
                return;
            await page.ReadExactlyAsync(b.AsMemory(0, b[1]), hello.Token);
            await page.WriteAsync(new byte[] { Version, 0 }, hello.Token); // no password
            await page.ReadExactlyAsync(b.AsMemory(0, 4), hello.Token);
            int what = b[1],
                kind = b[3];
            string host;
            if (kind == 3)
            {
                await page.ReadExactlyAsync(b.AsMemory(0, 1), hello.Token);
                int n = b[0];
                await page.ReadExactlyAsync(b.AsMemory(0, n), hello.Token);
                host = Encoding.ASCII.GetString(b, 0, n);
            }
            else if (kind == 1 || kind == 4)
            {
                int n = kind == 1 ? 4 : 16;
                await page.ReadExactlyAsync(b.AsMemory(0, n), hello.Token);
                host = new IPAddress(b.AsSpan(0, n)).ToString();
            }
            else
                return;
            await page.ReadExactlyAsync(b.AsMemory(0, 2), hello.Token);
            int port = b[0] << 8 | b[1];
            if (what != Connect)
            {
                await Answer(page, NotSupported);
                return;
            }
            using (var far = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true })
            {
                int said = await Reach(far, host, port);
                await Answer(page, said);
                if (said != 0)
                    return;
                using (var site = new NetworkStream(far, false))
                {
                    var up = Copy(page, site, far);
                    await Copy(site, page, c);
                    await up;
                }
            }
        }
    }

    async Task<int> Reach(Socket far, string host, int port)
    {
        using (var time = CancellationTokenSource.CreateLinkedTokenSource(ended.Token))
            try
            {
                time.CancelAfter(ConnectMs);
                var at = IPAddress.TryParse(host, out var ip) ? new[] { ip } : await Dns.GetHostAddressesAsync(host, time.Token);
                if (!fine(at))
                    return Refused;
                await far.ConnectAsync(at, port, time.Token);
                return 0;
            }
            catch (Exception e) when (e is SocketException || e is OperationCanceledException || e is ArgumentException)
            {
                return Unreachable;
            }
    }

    static async Task Answer(Stream s, int said)
    {
        await s.WriteAsync(new byte[] { Version, (byte)said, 0, 1, 0, 0, 0, 0, 0, 0 });
    }

    // One direction. When it ends, the other side hears that nothing more comes; an error ends both.
    async Task Copy(Stream from, Stream to, Socket toSocket)
    {
        try
        {
            await from.CopyToAsync(to, BufferBytes, ended.Token);
            toSocket.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e)
            when (e is IOException || e is SocketException || e is OperationCanceledException || e is ObjectDisposedException)
        {
            toSocket.Close();
        }
    }
}
