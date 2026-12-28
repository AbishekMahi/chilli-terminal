using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

// The download of a model file against a made-up server: every refusal, and that a broken one goes on.
static class ModelDownloadTests
{
    const string Url = "https://huggingface.co/owner/model/resolve/abc/m.gguf";
    static readonly byte[] Data = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7 + i / 251)).ToArray();
    static readonly string Sum = Convert.ToHexString(SHA256.HashData(Data)).ToLowerInvariant();

    public sealed class Fake : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, int, HttpResponseMessage> answer;
        public readonly List<(string Url, long? From)> Seen = new List<(string, long?)>();

        public Fake(Func<HttpRequestMessage, int, HttpResponseMessage> answer)
        {
            this.answer = answer;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Seen.Add((request.RequestUri.AbsoluteUri, request.Headers.Range?.Ranges.First().From));
            return Task.FromResult(answer(request, Seen.Count));
        }
    }

    // sends what it has without saying how much, then ends, breaks or hangs
    sealed class Broken : MemoryStream
    {
        readonly string end;

        public Broken(byte[] data, string end)
            : base(data)
        {
            this.end = end;
        }

        public override bool CanSeek => false;

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken stop)
        {
            if (Position < Length)
                return Task.FromResult(Read(buffer, offset, count));
            if (end == "hang")
                return new TaskCompletionSource<int>().Task;
            return end == "break" ? Task.FromException<int>(new IOException("reset")) : Task.FromResult(0);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
        {
            var copy = new byte[buffer.Length];
            var read = ReadAsync(copy, 0, copy.Length, stop);
            return new ValueTask<int>(
                read.ContinueWith(
                    t =>
                    {
                        int n = t.GetAwaiter().GetResult();
                        copy.AsSpan(0, n).CopyTo(buffer.Span);
                        return n;
                    },
                    TaskScheduler.Default
                )
            );
        }
    }

    static HttpResponseMessage Reply(HttpStatusCode status, byte[] body = null)
    {
        return new HttpResponseMessage(status) { Content = new ByteArrayContent(body ?? Array.Empty<byte>()) };
    }

    static HttpResponseMessage Redirect(string to)
    {
        var r = Reply(HttpStatusCode.Found);
        r.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
        return r;
    }

    static HttpResponseMessage Range(long from, long? total = null, byte[] body = null)
    {
        var r = Reply(HttpStatusCode.PartialContent, body ?? Data.Skip((int)from).ToArray());
        r.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, (total ?? Data.Length) - 1, total ?? Data.Length);
        return r;
    }

    static HttpResponseMessage Streamed(Stream body)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
    }

    // the whole file, or the rest of it when a range is asked for
    static HttpResponseMessage Good(HttpRequestMessage request)
    {
        long? from = request.Headers.Range?.Ranges.First().From;
        return from == null ? Reply(HttpStatusCode.OK, Data) : Range(from.Value);
    }

    sealed class Box : IDisposable
    {
        public readonly string Dir = Directory.CreateTempSubdirectory("chilli-model-").FullName;
        public string Target => Path.Combine(Dir, "m.gguf");
        public string Part => Target + ModelDownload.Part;

        public void Dispose()
        {
            Directory.Delete(Dir, true);
        }
    }

    sealed class Seen : IProgress<long>
    {
        public long Last;

        public void Report(long value)
        {
            Last = value;
        }
    }

    static string Code(Func<Task> run)
    {
        try
        {
            run().GetAwaiter().GetResult();
            return "ok";
        }
        catch (ModelDownloadException e)
        {
            return e.Code;
        }
        catch (OperationCanceledException)
        {
            return "stopped";
        }
    }

    static string Get(Box box, Fake fake, string url = Url, string sum = null, long? size = null, CancellationToken stop = default)
    {
        return Code(() => ModelDownload.Get(url, sum ?? Sum, size ?? Data.Length, box.Target, null, stop, () => fake));
    }

    static bool Whole(Box box)
    {
        return File.Exists(box.Target) && File.ReadAllBytes(box.Target).SequenceEqual(Data) && !File.Exists(box.Part);
    }

    // refused, and nothing is left that looks like a model
    static bool Refused(string code, Func<HttpRequestMessage, int, HttpResponseMessage> answer, bool keepsPart = false)
    {
        using var box = new Box();
        string got = Get(box, new Fake(answer));
        return got == code && !File.Exists(box.Target) && (keepsPart || !File.Exists(box.Part));
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        var freeSpace = ModelDownload.FreeSpace;
        var stall = ModelDownload.Stall;
        var wait = ModelDownload.RetryWait;
        ModelDownload.Stall = TimeSpan.FromMilliseconds(200);
        ModelDownload.RetryWait = TimeSpan.Zero;
        try
        {
            Cases(T);
        }
        finally
        {
            ModelDownload.FreeSpace = freeSpace;
            ModelDownload.Stall = stall;
            ModelDownload.RetryWait = wait;
        }
    }

    static void Cases(Action<string, Func<bool>> T)
    {
        T(
            "model download: a good file arrives, is checked and renamed",
            () =>
            {
                using var box = new Box();
                var seen = new Seen();
                var fake = new Fake((r, n) => Good(r));
                ModelDownload.Get(Url, Sum.ToUpperInvariant(), Data.Length, box.Target, seen, default, () => fake).GetAwaiter().GetResult();
                return Whole(box) && seen.Last == Data.Length && fake.Seen.Count == 1;
            }
        );
        T(
            "model download: a file that is already there and right is not loaded again",
            () =>
            {
                using var box = new Box();
                File.WriteAllBytes(box.Target, Data);
                var fake = new Fake((r, n) => Reply(HttpStatusCode.NotFound));
                return Get(box, fake) == "ok" && fake.Seen.Count == 0;
            }
        );
        T(
            "model download: only https on the allowed hosts",
            () =>
                new[]
                {
                    "http://huggingface.co/a/b",
                    "https://huggingface.co.example.com/a",
                    "https://examplehuggingface.co/a",
                    "https://hf.co.example.com/a",
                    "https://examplehf.co/a",
                    "https://user@huggingface.co/a",
                    "https://huggingface.co:8443/a",
                    "file:///etc/passwd",
                    "not an address",
                }.All(url =>
                {
                    using var box = new Box();
                    var fake = new Fake((r, n) => Good(r));
                    return Get(box, fake, url) == "net" && fake.Seen.Count == 0;
                })
        );
        T(
            "model download: a redirect to an allowed host is followed, a relative one too",
            () =>
            {
                using var box = new Box();
                var fake = new Fake(
                    (r, n) =>
                        n == 1 ? Redirect("/api/cache/x")
                        : n == 2 ? Redirect("https://cdn-1.hf.co/x?sig=1")
                        : Good(r)
                );
                return Get(box, fake) == "ok" && Whole(box) && fake.Seen[1].Url == "https://huggingface.co/api/cache/x";
            }
        );
        T(
            "model download: a redirect elsewhere or to http is not asked",
            () =>
                new[] { "https://example.com/x", "http://cdn-1.hf.co/x", "https://127.0.0.1/x" }.All(to =>
                {
                    using var box = new Box();
                    var fake = new Fake((r, n) => Redirect(to));
                    return Get(box, fake) == "net" && fake.Seen.Count == 1;
                })
        );
        T(
            "model download: at most 5 redirects",
            () =>
            {
                using var box = new Box();
                var fake = new Fake((r, n) => Redirect("/again"));
                return Get(box, fake) == "net" && fake.Seen.Count == 6;
            }
        );
        T(
            "model download: the caller can name other hosts",
            () =>
            {
                using var box = new Box();
                var fake = new Fake((r, n) => Good(r));
                return Code(() =>
                        ModelDownload.Get(
                            "https://github.com/e.zip",
                            Sum,
                            Data.Length,
                            box.Target,
                            null,
                            default,
                            () => fake,
                            new[] { "github.com" }
                        )
                    ) == "ok";
            }
        );
        T(
            "model download: no checksum or an odd size is refused before any request",
            () =>
            {
                using var box = new Box();
                var fake = new Fake((r, n) => Good(r));
                return Get(box, fake, sum: "") == "changed"
                    && Get(box, fake, sum: new string('g', 64)) == "changed"
                    && Get(box, fake, size: 0) == "limit"
                    && Get(box, fake, size: -5) == "limit"
                    && Get(box, fake, size: ModelDownload.MaxBytes + 1) == "limit"
                    && fake.Seen.Count == 0;
            }
        );
        T(
            "model download: a target that is not a plain local path is refused",
            () =>
            {
                var fake = new Fake((r, n) => Good(r));
                return new[] { "m.gguf", "\\\\server\\share\\m.gguf", "", null }.All(target =>
                        Code(() => ModelDownload.Get(Url, Sum, Data.Length, target, null, default, () => fake)) == "path"
                    )
                    && fake.Seen.Count == 0;
            }
        );
        T(
            "model download: a part file that is a link is not written through",
            () =>
            {
                using var box = new Box();
                string other = Path.Combine(box.Dir, "other");
                File.WriteAllText(other, "mine");
                try
                {
                    File.CreateSymbolicLink(box.Part, other);
                }
                catch (IOException)
                {
                    return true; // Windows without the right to make links
                }
                catch (UnauthorizedAccessException)
                {
                    return true;
                }
                return Get(box, new Fake((r, n) => Good(r))) == "path" && File.ReadAllText(other) == "mine";
            }
        );
        T(
            "model download: a part file is continued with a range",
            () =>
            {
                using var box = new Box();
                File.WriteAllBytes(box.Part, Data.Take(1000).ToArray());
                var fake = new Fake((r, n) => Good(r));
                return Get(box, fake) == "ok" && Whole(box) && fake.Seen.Single().From == 1000;
            }
        );
        T(
            "model download: a server that answers 200 to a range starts the file again",
            () =>
            {
                using var box = new Box();
                File.WriteAllBytes(box.Part, new byte[1000]);
                var fake = new Fake((r, n) => Reply(HttpStatusCode.OK, Data));
                return Get(box, fake) == "ok" && Whole(box) && fake.Seen.Count == 1;
            }
        );
        T(
            "model download: a range that starts somewhere else is not appended",
            () =>
            {
                using var box = new Box();
                File.WriteAllBytes(box.Part, Data.Take(1000).ToArray());
                var fake = new Fake((r, n) => n == 1 ? Range(500) : Good(r));
                return Get(box, fake) == "ok" && Whole(box) && fake.Seen[1].From == null;
            }
        );
        T(
            "model download: a range of a file of another size is refused",
            () =>
            {
                using var box = new Box();
                File.WriteAllBytes(box.Part, Data.Take(1000).ToArray());
                return Get(box, new Fake((r, n) => Range(1000, Data.Length + 1))) == "changed" && !File.Exists(box.Part);
            }
        );
        T(
            "model download: an old part file of other content is loaded once more from the start",
            () =>
            {
                using var box = new Box();
                File.WriteAllBytes(box.Part, new byte[1000]);
                var fake = new Fake((r, n) => Good(r));
                return Get(box, fake) == "ok" && Whole(box) && fake.Seen.Count == 2 && fake.Seen[1].From == null;
            }
        );
        T(
            "model download: wrong content is never renamed",
            () => Refused("changed", (r, n) => Reply(HttpStatusCode.OK, new byte[Data.Length]))
        );
        T(
            "model download: another length than chosen is refused",
            () => Refused("changed", (r, n) => Reply(HttpStatusCode.OK, new byte[Data.Length + 1]))
        );
        T(
            "model download: more bytes than the size are not kept",
            () => Refused("changed", (r, n) => Streamed(new Broken(new byte[Data.Length + 50], "end")))
        );
        T(
            "model download: a short answer is continued",
            () =>
            {
                using var box = new Box();
                var fake = new Fake((r, n) => n == 1 ? Streamed(new Broken(Data.Take(5000).ToArray(), "end")) : Good(r));
                return Get(box, fake) == "ok" && Whole(box) && fake.Seen[1].From == 5000;
            }
        );
        T(
            "model download: a broken and a stalled connection are continued",
            () =>
                new[] { "break", "hang" }.All(end =>
                {
                    using var box = new Box();
                    var fake = new Fake((r, n) => n == 1 ? Streamed(new Broken(Data.Take(5000).ToArray(), end)) : Good(r));
                    return Get(box, fake) == "ok" && Whole(box) && fake.Seen[1].From == 5000;
                })
        );
        T(
            "model download: retries without progress end",
            () =>
            {
                using var box = new Box();
                var fake = new Fake((r, n) => Reply(HttpStatusCode.ServiceUnavailable));
                return Get(box, fake) == "net" && fake.Seen.Count == 5;
            }
        );
        T("model download: 401 is gated", () => Refused("gated", (r, n) => Reply(HttpStatusCode.Unauthorized)));
        T("model download: 403 from the site is gated", () => Refused("gated", (r, n) => Reply(HttpStatusCode.Forbidden)));
        T(
            "model download: 403 from the file server asks for a new address",
            () =>
            {
                using var box = new Box();
                var fake = new Fake(
                    (r, n) =>
                        r.RequestUri.Host == "huggingface.co" ? Redirect("https://cdn.hf.co/x")
                        : n == 2 ? Reply(HttpStatusCode.Forbidden)
                        : Good(r)
                );
                return Get(box, fake) == "ok" && fake.Seen.Count == 4;
            }
        );
        T("model download: 404 is gone", () => Refused("gone", (r, n) => Reply(HttpStatusCode.NotFound)));
        T("model download: 429 is a limit", () => Refused("limit", (r, n) => Reply(HttpStatusCode.TooManyRequests)));
        T(
            "model download: no room is said before anything is written",
            () =>
            {
                var real = ModelDownload.FreeSpace;
                ModelDownload.FreeSpace = dir => Data.Length + (2L << 30) - 1;
                try
                {
                    return Refused("space", (r, n) => Good(r));
                }
                finally
                {
                    ModelDownload.FreeSpace = real;
                }
            }
        );
        T(
            "model download: a pause keeps what is there, and Discard removes it",
            () =>
            {
                using var box = new Box();
                using var stop = new CancellationTokenSource();
                var fake = new Fake((r, n) => Streamed(new Broken(Data.Take(5000).ToArray(), "hang")));
                var shortStall = ModelDownload.Stall;
                ModelDownload.Stall = TimeSpan.FromSeconds(20);
                try
                {
                    stop.CancelAfter(300);
                    if (Get(box, fake, stop: stop.Token) != "stopped" || new FileInfo(box.Part).Length != 5000)
                        return false;
                }
                finally
                {
                    ModelDownload.Stall = shortStall;
                }
                ModelDownload.Discard(box.Target);
                return !File.Exists(box.Part);
            }
        );
    }
}
