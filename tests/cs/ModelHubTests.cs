using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

// What huggingface.co answers, as it looked in December 2026, and everything of it that is refused.
static class ModelHubTests
{
    const string Sha = "b17cb02dd882d5b6ab62fc777ad2995f19668350";
    static readonly string Sum = new string('a', 64);

    static string Entry(string path, long size = 100, string sum = null, string type = "file")
    {
        return "{\"type\":\""
            + type
            + "\",\"path\":\""
            + path
            + "\",\"size\":"
            + size
            + ",\"lfs\":{\"oid\":\""
            + (sum ?? Sum)
            + "\",\"size\":"
            + size
            + "}}";
    }

    static HubFiles Tree(params string[] entries)
    {
        var files = new HubFiles();
        ModelHub.ParseTree("[" + string.Join(",", entries) + "]", "owner/model", Sha, files);
        return files;
    }

    static string Next(string url)
    {
        return "<" + url + ">; rel=\"next\"";
    }

    static HttpResponseMessage Json(string text, string link = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        var answer = new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        if (link != null)
            answer.Headers.TryAddWithoutValidation("Link", link);
        return answer;
    }

    static string Code(Func<object> run)
    {
        try
        {
            run();
            return "ok";
        }
        catch (ModelDownloadException e)
        {
            return e.Code;
        }
    }

    static T Wait<T>(Task<T> task)
    {
        return task.GetAwaiter().GetResult();
    }

    static HubFile File(string quant, long gigabytes)
    {
        return new HubFile
        {
            Repo = "owner/model",
            Path = "m-" + quant + ".gguf",
            Quant = quant,
            Size = gigabytes << 30,
        };
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "model search: repositories with their numbers; odd names are left out",
            () =>
            {
                var models = ModelHub.ParseSearch(
                    "[{\"id\":\"unsloth/Qwen3-GGUF\",\"gated\":false,\"likes\":5,\"downloads\":9},"
                        + "{\"id\":\"a/b\",\"gated\":\"manual\",\"likes\":-1,\"downloads\":\"many\"},"
                        + "{\"id\":\"../x\"},{\"id\":\"a/b/c\"},{\"id\":\"a/..\"},{\"id\":\"a/<b>\"},{\"id\":7},3]"
                );
                return models.Count == 2
                    && models[0].Repo == "unsloth/Qwen3-GGUF"
                    && models[0].Downloads == 9
                    && !models[0].Gated
                    && models[1].Gated
                    && models[1].Likes == 0
                    && models[1].Downloads == 0;
            }
        );
        T(
            "model search: an answer that is not a list is refused",
            () => new[] { "", "<html>", "{}", "null", new string('[', 100000) }.All(t => Code(() => ModelHub.ParseSearch(t)) == "net")
        );
        T(
            "model search: at most 30 repositories",
            () => ModelHub.ParseSearch("[" + string.Join(",", Enumerable.Repeat("{\"id\":\"a/b\"}", 100)) + "]").Count == 30
        );
        T(
            "model search: the words are part of one address on huggingface.co",
            () =>
            {
                var fake = new ModelDownloadTests.Fake((r, n) => Json("[]"));
                Wait(ModelHub.Search("qwen & limit=1000#x", default, () => fake));
                string url = fake.Seen.Single().Url;
                return url.StartsWith("https://huggingface.co/api/models?search=qwen%20%26%20limit%3D1000%23x&filter=gguf&");
            }
        );
        T(
            "model search: a pasted link means that one model",
            () =>
            {
                var fake = new ModelDownloadTests.Fake((r, n) => Json("[{\"id\":\"a/other\"},{\"id\":\"a/b\",\"downloads\":7}]"));
                var found = Wait(ModelHub.Search("https://huggingface.co/a/b/blob/main/x.gguf", default, () => fake));
                var none = Wait(
                    ModelHub.Search("https://huggingface.co/a/c", default, () => new ModelDownloadTests.Fake((r, n) => Json("[]")))
                );
                return found.Single().Downloads == 7 && fake.Seen.Single().Url.Contains("search=a%2Fb&") && none.Single().Repo == "a/c";
            }
        );
        T(
            "model search: empty words ask nothing",
            () =>
            {
                var fake = new ModelDownloadTests.Fake((r, n) => Json("[]"));
                return Wait(ModelHub.Search("  \u200B ", default, () => fake)).Count == 0 && fake.Seen.Count == 0;
            }
        );
        T(
            "model search: errors of the site get their code",
            () =>
                new (HttpStatusCode, string)[]
                {
                    (HttpStatusCode.Unauthorized, "gone"),
                    (HttpStatusCode.NotFound, "gone"),
                    (HttpStatusCode.TooManyRequests, "limit"),
                    (HttpStatusCode.InternalServerError, "net"),
                }.All(x =>
                    Code(() => Wait(ModelHub.Files("a/b", default, () => new ModelDownloadTests.Fake((r, n) => Json("", null, x.Item1)))))
                    == x.Item2
                )
        );
        T(
            "model search: a huge answer is cut off",
            () =>
                Code(() => Wait(ModelHub.Search("x", default, () => new ModelDownloadTests.Fake((r, n) => Json(new string(' ', 3 << 20))))))
                == "limit"
        );
        T(
            "model files: a redirect away from huggingface.co is not followed",
            () =>
            {
                var fake = new ModelDownloadTests.Fake(
                    (r, n) =>
                    {
                        var answer = Json("", null, HttpStatusCode.TemporaryRedirect);
                        answer.Headers.Location = new Uri("https://example.com/");
                        return answer;
                    }
                );
                return Code(() => Wait(ModelHub.Files("a/b", default, () => fake))) == "net" && fake.Seen.Count == 1;
            }
        );
        T(
            "model files: only a repository name is put into the address",
            () =>
            {
                var fake = new ModelDownloadTests.Fake((r, n) => Json("{}"));
                return new[] { null, "", "a", "a/b/c", "a/../b", "../a", "a/b?x=1", "a/b#", "a b/c", "a/%2e%2e", "-a/b" }.All(repo =>
                        Code(() => Wait(ModelHub.Files(repo, default, () => fake))) == "gone"
                    )
                    && fake.Seen.Count == 0;
            }
        );
        T(
            "model files: the list is read at the commit of the answer, page by page",
            () =>
            {
                var fake = new ModelDownloadTests.Fake(
                    (r, n) =>
                        n == 1 ? Json("{\"sha\":\"" + Sha + "\"}")
                        : n == 2 ? Json("[" + Entry("a-Q4_K_M.gguf") + "]", Next("https://huggingface.co/api/models/a/b?cursor=2"))
                        : Json("[" + Entry("sub/b-Q8_0.gguf") + "]", Next("https://example.com/next"))
                );
                var files = Wait(ModelHub.Files("owner/model", default, () => fake));
                return files.Count == 2
                    && fake.Seen.Count == 3
                    && fake.Seen[1].Url.Contains("/tree/" + Sha + "?recursive=true")
                    && files[1].Path == "sub/b-Q8_0.gguf"
                    && files[1].Revision == Sha
                    && ModelHub.DownloadUrl(files[1]) == "https://huggingface.co/owner/model/resolve/" + Sha + "/sub/b-Q8_0.gguf";
            }
        );
        T(
            "model files: a commit that is not 40 hex digits is refused",
            () => new[] { "{}", "{\"sha\":\"main\"}", "{\"sha\":\"../..\"}", "[]" }.All(t => Code(() => ModelHub.ParseRevision(t)) == "net")
        );
        T(
            "model files: parts, projectors and files without a checksum are counted, not offered",
            () =>
            {
                var files = Tree(
                    Entry("good-Q4_K_M.gguf"),
                    Entry("big-00001-of-00002.gguf"),
                    Entry("mmproj-F16.gguf"),
                    Entry("nosum.gguf", sum: "abc"),
                    "{\"type\":\"file\",\"path\":\"plain.gguf\",\"size\":10}",
                    Entry("zero.gguf", 0),
                    Entry("huge.gguf", long.MaxValue),
                    Entry("../up.gguf"),
                    Entry("/root.gguf"),
                    Entry("a\\\\b.gguf"),
                    Entry("evil\u202Egpj.gguf"),
                    Entry("folder.gguf", type: "directory"),
                    Entry("README.md"),
                    Entry("imatrix.gguf_file")
                );
                return files.Count == 1
                    && files[0].Size == 100
                    && files[0].Sha256 == Sum
                    && files.Skipped == 10
                    && files.SkippedFiles.Count(s => s.Reason == "split") == 1
                    && files.SkippedFiles.Count(s => s.Reason == "projector") == 1;
            }
        );
        T(
            "model files: small helpers beside a model are not taken for the model",
            () =>
            {
                const long GB = 1000000000;
                var files = Tree(
                    Entry("MTP/x-Q4_K_M.gguf", GB),
                    Entry("mtp-Big-35B-Q4_K_M.gguf", 20 * GB),
                    Entry("Big-35B-A3B-LoRA.gguf", 20 * GB),
                    Entry("Big-35B-A3B-FastPart.gguf", GB),
                    Entry("Big-35B-A3B-MTP-IQ1_S.gguf", 9 * GB),
                    Entry("Small-0.6B-Q4_K_M.gguf", GB / 2),
                    Entry("gemma-E2B-it-Q2_K.gguf", GB)
                );
                return files
                    .Select(f => f.Path)
                    .SequenceEqual(new[] { "Big-35B-A3B-MTP-IQ1_S.gguf", "Small-0.6B-Q4_K_M.gguf", "gemma-E2B-it-Q2_K.gguf" });
            }
        );
        T("model files: at most 500", () => Tree(Enumerable.Repeat(Entry("a.gguf"), 900).ToArray()).Count == 500);
        T(
            "model files: the kind of compression is read from the name",
            () =>
                new (string, string)[]
                {
                    ("Qwen3-Coder-30B-Q4_K_M.gguf", "Q4_K_M"),
                    ("x-UD-Q4_K_XL.gguf", "Q4_K_XL"),
                    ("x-IQ4_XS.gguf", "IQ4_XS"),
                    ("x.q8_0.gguf", "Q8_0"),
                    ("BF16/x-BF16.gguf", "BF16"),
                    ("Qwen3.gguf", ""),
                }.All(x => ModelHub.Quant(x.Item1) == x.Item2)
        );
        T(
            "model link: a model or a file of it",
            () =>
                ModelHub.ParseLink(" https://huggingface.co/owner/model ") == ("owner/model", null)
                && ModelHub.ParseLink("https://huggingface.co/owner/model/tree/main/sub") == ("owner/model", null)
                && ModelHub.ParseLink("https://huggingface.co/owner/model/blob/main/a%20b.gguf") == ("owner/model", "a b.gguf")
                && ModelHub.ParseLink("https://huggingface.co/owner/model/resolve/main/s/a.gguf?download=true")
                    == ("owner/model", "s/a.gguf")
        );
        T(
            "model link: everything else is refused",
            () =>
                new[]
                {
                    null,
                    "",
                    "owner/model",
                    "huggingface.co/owner/model",
                    "http://huggingface.co/owner/model",
                    "https://huggingface.co.example.com/owner/model",
                    "https://huggingface.co@example.com/owner/model",
                    "https://huggingface.co:444/owner/model",
                    "https://hf.co/owner/model",
                    "https://huggingface.co/owner",
                    "https://huggingface.co/datasets/owner/data",
                    "https://huggingface.co/owner/model/discussions/1",
                    "https://huggingface.co/owner/model/blob/main/readme.md",
                    "https://huggingface.co/owner/model/blob/main/%2e%2e/a.gguf",
                    "https://huggingface.co/owner/model/blob/main/..%2Fa.gguf",
                    "https://huggingface.co/owner/model/blob/main/a%00.gguf",
                    "https://huggingface.co/owner/model/" + new string('a', 3000),
                }.All(text => ModelHub.ParseLink(text) == null)
        );
        T(
            "model suggestion: Q4_K_M when it fits well",
            () =>
            {
                var files = new List<HubFile> { File("Q8_0", 30), File("Q4_K_M", 18), File("Q2_K", 11), File("Q5_K_M", 22) };
                return ModelHub.Suggest(files, 128L << 30).Quant == "Q4_K_M";
            }
        );
        T(
            "model suggestion: never below Q4 while a Q4 fits",
            () => ModelHub.Suggest(new List<HubFile> { File("Q2_K", 4), File("Q3_K_M", 5), File("Q4_0", 6) }, 32L << 30).Quant == "Q4_0"
        );
        T(
            "model suggestion: nothing when nothing fits or the memory is unknown",
            () =>
                ModelHub.Suggest(new List<HubFile> { File("Q4_K_M", 100) }, 16L << 30) == null
                && ModelHub.Suggest(new List<HubFile> { File("Q4_K_M", 4) }, 0) == null
                && ModelHub.Suggest(null, 16L << 30) == null
        );
        T(
            "model size in a list: below Q4 is called weak",
            () =>
                ModelHub.IsWeak("IQ2_S")
                && ModelHub.IsWeak("Q3_K_M")
                && !ModelHub.IsWeak("Q4_K_M")
                && !ModelHub.IsWeak("")
                && !ModelHub.IsWeak("F16")
        );
        T(
            "model size in a list: the suggested file, else the smallest",
            () =>
                ModelHub.Typical(new List<HubFile> { File("Q8_0", 9), File("Q4_K_M", 5) }, 32L << 30).Quant == "Q4_K_M"
                && ModelHub.Typical(new List<HubFile> { File("Q8_0", 90), File("Q4_K_M", 50) }, 16L << 30).Quant == "Q4_K_M"
                && ModelHub.Typical(new HubFiles(), 16L << 30) == null
                && ModelHub.Typical(null, 16L << 30) == null
        );
    }
}
