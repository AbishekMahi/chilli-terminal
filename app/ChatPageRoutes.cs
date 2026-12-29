using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Sites that show nothing without their scripts or a login, but give a public post to everybody at another address of their own:
// an official embed page or an open interface without a key. Each route takes the link, asks its site, and gives the text or null.
static class ChatPageRoutes
{
    // One request; null = no answer that can be used
    public delegate Task<ChatPageText> Ask(string url, bool raw);

    delegate Task<ChatPageText> Route(Uri link, Ask ask);

    static readonly (string hosts, Route route)[] All =
    {
        ("x.com twitter.com", XPost),
        ("bsky.app", Bluesky),
        ("reddit.com", Reddit),
        ("instagram.com", Instagram),
        ("facebook.com", Facebook),
        ("youtube.com youtu.be", YouTube),
        ("tiktok.com", TikTok),
        ("t.me", Telegram),
        ("medium.com", Medium),
        ("npmjs.com", Npm),
        ("github.com", GitHubFile),
        ("gitlab.com", GitLab),
        ("stackoverflow.com superuser.com serverfault.com askubuntu.com mathoverflow.net stackapps.com stackexchange.com", StackExchange),
    };

    // Jina was tried there and gets a login page or something else than the post: the address stays here
    static readonly string[] Closed = { "x.com", "twitter.com", "instagram.com", "facebook.com", "threads.com", "threads.net", "reddit.com", "tiktok.com", "t.me" };

    static bool On(Uri u, string host)
    {
        return u.Host == host || u.Host.EndsWith("." + host, StringComparison.Ordinal);
    }

    public static bool IsClosed(Uri u)
    {
        return Closed.Any(h => On(u, h));
    }

    public static Task<ChatPageText> Read(Uri link, Ask ask)
    {
        foreach (var (hosts, route) in All)
            if (hosts.Split(' ').Any(h => On(link, h)))
                return route(link, ask);
        // a Medium publication can have an address of its own
        if (Regex.IsMatch(link.AbsolutePath, "^/([^/]+/)?[a-z0-9-]{8,200}-[0-9a-f]{12}/?\\z"))
            return Medium(link, ask);
        return Regex.IsMatch(link.AbsolutePath, @"^/@[\w.@-]{1,200}/\d{1,25}/?\z") ? Mastodon(link, ask) : Nothing;
    }

    static readonly Task<ChatPageText> Nothing = Task.FromResult<ChatPageText>(null);

    static string Esc(string text)
    {
        return Uri.EscapeDataString(text);
    }

    static Match Path(Uri u, string pattern)
    {
        return Regex.Match(u.AbsolutePath, "^/" + pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // The answer as data; null = none, or not data
    static async Task<JsonElement?> Data(Ask ask, string url)
    {
        var got = await ask(url, true).ConfigureAwait(false);
        if (got?.Why != null || got == null)
            return null;
        try
        {
            using var d = JsonDocument.Parse(got.Text);
            return d.RootElement.ValueKind == JsonValueKind.Object ? d.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static string Say(JsonElement? e, params string[] path)
    {
        foreach (string name in path)
            e = e is JsonElement x && x.ValueKind == JsonValueKind.Object && x.TryGetProperty(name, out var v) ? v : null;
        return e is JsonElement s
            ? s.ValueKind == JsonValueKind.String ? s.GetString()
                : s.ValueKind == JsonValueKind.Number ? s.GetRawText()
                : ""
            : "";
    }

    static IEnumerable<JsonElement> Items(JsonElement? e, string name)
    {
        return e is JsonElement x && x.ValueKind == JsonValueKind.Object && x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray()
            : Enumerable.Empty<JsonElement>();
    }

    static ChatPageText Page(Uri link, string title, string text, bool part = false)
    {
        text = ChatPage.Tidy(text ?? "");
        return text.Length == 0
            ? null
            : new ChatPageText
            {
                Url = link.AbsoluteUri,
                Title = ChatPage.OneLine(title, 150),
                Text = text,
                Part = part,
            };
    }

    // An embed page of the same site, shown under the address the user wrote
    static async Task<ChatPageText> Embed(Uri link, Ask ask, string url, string title = null)
    {
        var got = await ask(url, false).ConfigureAwait(false);
        if (got == null || got.Why != null || got.Text.Length < 20)
            return null;
        got.Url = link.AbsoluteUri;
        got.Title = title ?? got.Title;
        return got;
    }

    static async Task<ChatPageText> XPost(Uri link, Ask ask)
    {
        var m = Path(link, @"(\w{1,20})/status/(\d{1,25})");
        if (!m.Success)
            return null;
        var d = await Data(ask, "https://publish.twitter.com/oembed?omit_script=1&url=" + Esc("https://x.com/" + m.Groups[1].Value + "/status/" + m.Groups[2].Value)).ConfigureAwait(false);
        string text = ChatPage.PlainText(Say(d, "html"));
        return Page(link, "Post by " + Say(d, "author_name") + " on X", text);
    }

    static async Task<ChatPageText> Bluesky(Uri link, Ask ask)
    {
        const string Api = "https://public.api.bsky.app/xrpc/";
        var post = Path(link, @"profile/([^/]{1,250})/post/([a-z0-9]{1,40})");
        var user = Path(link, @"profile/([^/]{1,250})/?\z");
        if (post.Success)
        {
            var d = await Data(
                    ask,
                    Api + "app.bsky.feed.getPostThread?depth=1&parentHeight=0&uri=" + Esc("at://" + Uri.UnescapeDataString(post.Groups[1].Value) + "/app.bsky.feed.post/" + post.Groups[2].Value)
                )
                .ConfigureAwait(false);
            if (d is not JsonElement x || !x.TryGetProperty("thread", out var thread))
                return null;
            var b = new StringBuilder(BlueskyPost(thread, "post"));
            var replies = Items(thread, "replies").Select(r => BlueskyPost(r, "post")).Where(t => t.Length > 0).Take(20).ToList();
            if (b.Length > 0 && replies.Count > 0)
                b.Append("\n\n## Replies\n\n").Append(string.Join("\n\n", replies));
            return Page(link, "Post by " + Say(thread, "post", "author", "handle") + " on Bluesky", b.ToString());
        }
        if (!user.Success)
            return null;
        var feed = await Data(ask, Api + "app.bsky.feed.getAuthorFeed?limit=20&actor=" + Esc(Uri.UnescapeDataString(user.Groups[1].Value))).ConfigureAwait(false);
        return Page(link, "Newest posts of " + Uri.UnescapeDataString(user.Groups[1].Value) + " on Bluesky", string.Join("\n\n", Items(feed, "feed").Select(p => BlueskyPost(p, "post"))));
    }

    static string BlueskyPost(JsonElement at, string name)
    {
        string text = Say(at, name, "record", "text");
        return text.Length == 0 ? "" : Say(at, name, "author", "displayName") + " (@" + Say(at, name, "author", "handle") + "), " + Say(at, name, "record", "createdAt") + ":\n" + text;
    }

    static async Task<ChatPageText> Mastodon(Uri link, Ask ask)
    {
        string api = "https://" + link.Host + "/api/v1/statuses/" + link.AbsolutePath.TrimEnd('/').Split('/')[^1];
        var both = await Task.WhenAll(Data(ask, api), Data(ask, api + "/context")).ConfigureAwait(false);
        string One(JsonElement? s) => Say(s, "account", "display_name") + " (@" + Say(s, "account", "acct") + "), " + Say(s, "created_at") + ":\n" + ChatPage.PlainText(Say(s, "content"));
        if (Say(both[0], "content").Length == 0)
            return null;
        var replies = Items(both[1], "descendants").Take(20).Select(r => One(r)).ToList();
        return Page(link, "Post by " + Say(both[0], "account", "acct") + " on Mastodon", One(both[0]) + (replies.Count > 0 ? "\n\n## Replies\n\n" + string.Join("\n\n", replies) : ""));
    }

    static async Task<ChatPageText> Reddit(Uri link, Ask ask)
    {
        var m = Path(link, @"((?:r|user)/[\w-]{1,50}/comments/[a-z0-9]{1,12})");
        var got = m.Success ? await Embed(link, ask, "https://embed.reddit.com/" + m.Groups[1].Value + "/").ConfigureAwait(false) : null;
        string title = Regex.Match(got?.Text ?? "", "^# (.+)$", RegexOptions.Multiline).Groups[1].Value;
        if (title.Length > 0)
            got.Title = ChatPage.OneLine(title, 150);
        return got;
    }

    static async Task<ChatPageText> Instagram(Uri link, Ask ask)
    {
        var m = Path(link, @"(?:[\w.]{1,40}/)?(p|reel|tv)/([\w-]{5,40})");
        return m.Success
            ? await Embed(link, ask, "https://www.instagram.com/" + m.Groups[1].Value + "/" + m.Groups[2].Value + "/embed/captioned/?hl=en", "Post on Instagram").ConfigureAwait(false)
            : null;
    }

    static async Task<ChatPageText> Facebook(Uri link, Ask ask)
    {
        return Path(link, @"([^/]+/(posts|videos|photos)/|permalink\.php|story\.php|photo|watch|share/|reel/)").Success
            ? await Embed(link, ask, "https://www.facebook.com/plugins/post.php?show_text=true&locale=en_US&href=" + Esc(link.AbsoluteUri), "Post on Facebook").ConfigureAwait(false)
            : null;
    }

    static async Task<ChatPageText> Telegram(Uri link, Ask ask)
    {
        var m = Path(link, @"(?:s/)?(\w{3,40})/(\d{1,12})/?\z");
        return m.Success ? await Embed(link, ask, "https://t.me/" + m.Groups[1].Value + "/" + m.Groups[2].Value + "?embed=1&mode=tme").ConfigureAwait(false) : null;
    }

    static async Task<ChatPageText> TikTok(Uri link, Ask ask)
    {
        if (!Path(link, @"@[\w.]{1,40}/(video|photo)/\d+").Success)
            return null;
        var d = await Data(ask, "https://www.tiktok.com/oembed?url=" + Esc("https://www.tiktok.com" + link.AbsolutePath)).ConfigureAwait(false);
        // the words of the person who posted it are all there is to read
        return Page(link, "Video by " + Say(d, "author_name") + " on TikTok", Say(d, "title"));
    }

    static readonly Regex About = new Regex("\"shortDescription\":(\"(?:[^\"\\\\]|\\\\.)*\")", RegexOptions.CultureInvariant);

    static async Task<ChatPageText> YouTube(Uri link, Ask ask)
    {
        string id =
            On(link, "youtu.be") ? link.AbsolutePath.Trim('/')
            : Path(link, @"(?:shorts|live|embed)/([\w-]{6,20})") is { Success: true } m ? m.Groups[1].Value
            : Regex.Match(link.Query, @"[?&]v=([\w-]{6,20})").Groups[1].Value;
        if (!Regex.IsMatch(id, @"^[\w-]{6,20}\z"))
            return null;
        string watch = "https://www.youtube.com/watch?v=" + id;
        var info = Data(ask, "https://www.youtube.com/oembed?format=json&url=" + Esc(watch));
        var page = ask(watch + "&hl=en", true);
        await Task.WhenAll(info, page).ConfigureAwait(false);
        string title = Say(await info, "title"),
            about = "";
        var found = About.Match((await page)?.Text ?? "");
        if (found.Success)
            try
            {
                about = JsonSerializer.Deserialize<string>(found.Groups[1].Value);
            }
            catch (JsonException)
            {
                // the title is still there
            }
        if (title.Length == 0)
            return null;
        // what is said in the video is not part of the page
        return Page(link, title, "Video: " + title + "\nChannel: " + Say(await info, "author_name") + "\n\nDescription:\n" + (about.Length > 0 ? about : "none"), about.Length == 0);
    }

    static async Task<ChatPageText> Medium(Uri link, Ask ask)
    {
        string path = link.AbsolutePath.TrimEnd('/'),
            id = Regex.Match(path, "(?:^/p/|-)([0-9a-f]{8,14})\\z").Groups[1].Value,
            who = Path(link, @"([@\w.-]{1,80})/").Groups[1].Value;
        if (link.Host is not "medium.com" and not "www.medium.com")
            who = "";
        else if (who.Length == 0)
            return null;
        if (id.Length == 0 || who == "p")
            return null;
        var got = await ask(who.Length > 0 ? "https://medium.com/feed/" + who : "https://" + link.Host + "/feed", true).ConfigureAwait(false);
        const string Starts = "<item>",
            Ends = "</item>";
        string feed = got?.Text ?? "";
        for (int from = 0, to; (from = feed.IndexOf(Starts, from, StringComparison.Ordinal)) >= 0; from = to)
        {
            to = feed.IndexOf(Ends, from, StringComparison.Ordinal);
            if (to < 0)
                break;
            string text = feed.Substring(from + Starts.Length, to - from - Starts.Length);
            if (!Tag(text, "guid").Contains(id, StringComparison.Ordinal) && !Tag(text, "link").Contains(id, StringComparison.Ordinal))
                continue;
            string body = ChatPage.PlainText(Tag(text, "content:encoded"));
            return body.Length < 300 ? null : Page(link, Tag(text, "title"), body);
        }
        return null;
    }

    static string Tag(string xml, string name)
    {
        int from = xml.IndexOf("<" + name, StringComparison.Ordinal);
        from = from < 0 ? -1 : xml.IndexOf('>', from);
        int to = from < 0 ? -1 : xml.IndexOf("</" + name + ">", from, StringComparison.Ordinal);
        if (to < 0)
            return "";
        string text = xml.Substring(from + 1, to - from - 1).Trim();
        const string Open = "<![CDATA[";
        return text.StartsWith(Open, StringComparison.Ordinal) ? text.Substring(Open.Length).Replace("]]>", "") : WebUtility.HtmlDecode(text);
    }

    static readonly Regex Repo = new Regex(@"github\.com[/:]([\w.-]{1,100})/([\w.-]{1,100}?)(?:\.git)?(?:#.*)?\z", RegexOptions.CultureInvariant);

    static async Task<ChatPageText> Npm(Uri link, Ask ask)
    {
        var m = Path(link, @"package/((?:@[\w.-]{1,100}/)?[\w.-]{1,200})/?\z");
        if (!m.Success)
            return null;
        var d = await Data(ask, "https://registry.npmjs.org/" + m.Groups[1].Value.Replace("/", "%2f") + "/latest").ConfigureAwait(false);
        string name = Say(d, "name");
        if (name.Length == 0)
            return null;
        var b = new StringBuilder("npm package " + name + ", version " + Say(d, "version") + ", license " + Say(d, "license") + "\n" + Say(d, "description") + "\n");
        if (d is JsonElement x && x.TryGetProperty("dependencies", out var needs) && needs.ValueKind == JsonValueKind.Object)
            b.Append("\nDependencies: ").Append(string.Join(", ", needs.EnumerateObject().Take(100).Select(p => p.Name + " " + p.Value))).Append('\n');
        // the text of the package page is the README of its source
        string url = Say(d, "repository", "url"),
            folder = Say(d, "repository", "directory").Trim('/');
        var repo = Repo.Match(url.Length > 0 ? url : Say(d, "repository"));
        ChatPageText readme = null;
        if (repo.Success && Regex.IsMatch(folder, @"^[\w./@-]{0,200}\z") && !folder.Contains(".."))
            foreach (string file in new[] { "README.md", "Readme.md", "readme.md" })
            {
                string at = "https://raw.githubusercontent.com/" + repo.Groups[1].Value + "/" + repo.Groups[2].Value + "/HEAD/" + (folder.Length > 0 ? folder + "/" : "") + file;
                readme = await ask(at, true).ConfigureAwait(false);
                if (readme is { Why: null })
                    break;
            }
        if (readme is { Why: null })
            b.Append("\nREADME:\n\n").Append(readme.Text);
        return Page(link, name + " on npm", b.ToString());
    }

    // The front page of a project shows its README, but only with scripts
    static async Task<ChatPageText> GitLab(Uri link, Ask ask)
    {
        string path = link.AbsolutePath.Trim('/');
        if (path.Contains("/-/") || !Regex.IsMatch(path, @"^[\w.-]+(/[\w.-]+){1,6}\z"))
            return null;
        var got = await ask("https://gitlab.com/" + path + "/-/raw/HEAD/README.md", true).ConfigureAwait(false);
        // without a README it answers with a login page
        return got is { Why: null } && !got.Text.TrimStart().StartsWith('<') ? Page(link, path + " on GitLab", got.Text) : null;
    }

    // A file: its page holds the text only as data for its scripts
    static async Task<ChatPageText> GitHubFile(Uri link, Ask ask)
    {
        var m = Path(link, @"([\w.-]+)/([\w.-]+)/(?:blob|raw)/(.+)");
        if (!m.Success)
            return null;
        var got = await ask("https://raw.githubusercontent.com/" + m.Groups[1].Value + "/" + m.Groups[2].Value + "/" + m.Groups[3].Value, true).ConfigureAwait(false);
        return got is { Why: null } ? Page(link, m.Groups[3].Value.Split('/')[^1] + " in " + m.Groups[1].Value + "/" + m.Groups[2].Value, got.Text) : null;
    }

    static async Task<ChatPageText> StackExchange(Uri link, Ask ask)
    {
        string id = Path(link, @"(?:questions|q)/(\d{1,12})").Groups[1].Value,
            answer = Path(link, @"a/(\d{1,12})").Groups[1].Value,
            host = link.Host.StartsWith("www.", StringComparison.Ordinal) ? link.Host.Substring(4) : link.Host,
            site = host.EndsWith(".stackexchange.com", StringComparison.Ordinal) ? host.Substring(0, host.Length - ".stackexchange.com".Length) : host.Substring(0, host.LastIndexOf('.'));
        const string Api = "https://api.stackexchange.com/2.3/";
        string more = "?filter=withbody&site=" + Esc(host == "mathoverflow.net" ? host : site);
        if (id.Length == 0 && answer.Length > 0)
            id = Items(await Data(ask, Api + "answers/" + answer + more).ConfigureAwait(false), "items").Select(x => Say(x, "question_id")).FirstOrDefault() ?? "";
        if (id.Length == 0)
            return null;
        var both = await Task.WhenAll(Data(ask, Api + "questions/" + id + more), Data(ask, Api + "questions/" + id + "/answers" + more + "&sort=votes&order=desc&pagesize=5")).ConfigureAwait(false);
        var q = Items(both[0], "items").FirstOrDefault();
        if (Say(q, "body").Length == 0)
            return null;
        string title = WebUtility.HtmlDecode(Say(q, "title"));
        var b = new StringBuilder("# " + title + "\n\nQuestion, " + Say(q, "score") + " votes:\n" + ChatPage.PlainText(Say(q, "body")));
        foreach (var a in Items(both[1], "items"))
            b.Append("\n\n## Answer, " + Say(a, "score") + " votes" + (Say(q, "accepted_answer_id") == Say(a, "answer_id") ? ", accepted" : "") + "\n").Append(ChatPage.PlainText(Say(a, "body")));
        return Page(link, title, b.ToString());
    }
}
