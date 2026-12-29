using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The user's own AI services and web search of the chat, window side: saves them for web/chat-services.js and asks a service.
//   page -> {t:"localChat", op:"serviceSave"|"serviceDelete"|"serviceModels"|"webSave", ...}
//   window -> chatService {rid, id, models, problem, detail}
// The page never gets a saved key back, only whether there is one.
partial class MainForm
{
    static object ChatServiceView(ChatService s)
    {
        return new
        {
            id = s.Id,
            name = s.Name,
            url = s.Url,
            host = new Uri(s.Url).Host,
            here = ChatServices.IsHere(s.Url),
            hasKey = s.Key.Length > 0,
            models = s.Models,
        };
    }

    static object ChatWebView(ChatWebChoice w)
    {
        return new
        {
            provider = w.Provider,
            url = w.Url,
            tavily = w.Tavily.Length > 0,
            brave = w.Brave.Length > 0,
            always = w.Always,
        };
    }

    // 0 = answered, 2 = the conversation does not fit
    static async Task<int> ChatAskService(
        ChatService service,
        ChatSettings settings,
        Chat chat,
        string found,
        Func<ChatPart, bool> got,
        CancellationToken stop
    )
    {
        return await ChatRemote.Chat(service, ChatServices.Body(chat, settings, found, ChatCore.About(settings.Model, false, found != null)), got, stop) ? 0 : 2;
    }

    static ChatService ChatServiceGiven(JsonElement r)
    {
        return new ChatService
        {
            Id = Str(r, "id"),
            Name = Str(r, "name"),
            Url = Str(r, "url"),
            Key = Str(r, "key").Trim(),
            Models = r.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array
                ? m.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString().Trim())
                    .Where(x => x.Length > 0)
                    .Take(ChatServices.MaxModels + 1)
                    .ToList()
                : new List<string>(),
        };
    }

    // From OnChat, which has checked that the message is from Chilli's own page
    void OnChatService(string op, JsonElement r)
    {
        int rid = r.TryGetProperty("rid", out var n) && n.TryGetInt32(out int number) ? number : 0;
        var store = ChatOwn;
        var given = ChatServiceGiven(r);
        string provider = Str(r, "provider");
        bool always = IsTrue(r, "always");
        Task.Run(async () =>
        {
            string problem = null,
                detail = "",
                id = given.Id;
            List<string> models = null;
            try
            {
                switch (op)
                {
                    case "serviceSave":
                        problem = store.Change(d =>
                        {
                            var made = ChatServices.Merge(d, given, out string why);
                            if (made == null)
                                return why;
                            id = made.Id;
                            int at = d.Services.FindIndex(s => s.Id == id);
                            if (at < 0)
                                d.Services.Add(made);
                            else
                                d.Services[at] = made;
                            return null;
                        });
                        break;
                    case "serviceDelete":
                        problem = store.Change(d => d.Services.RemoveAll(s => s.Id == id) > 0 ? null : "svcgone");
                        break;
                    case "webSave":
                        problem = store.Change(d =>
                        {
                            // nothing chosen = search is taken away, with its keys
                            if (provider.Length == 0)
                            {
                                d.Web = new ChatWebChoice();
                                return null;
                            }
                            d.Web.Provider = provider;
                            d.Web.Always = always;
                            if (provider == "tavily" && given.Key.Length > 0)
                                d.Web.Tavily = given.Key;
                            if (provider == "brave" && given.Key.Length > 0)
                                d.Web.Brave = given.Key;
                            if (provider == "searxng")
                                d.Web.Url = given.Url.Trim();
                            return ChatServices.WebProblem(d.Web);
                        });
                        break;
                    case "serviceModels":
                        string url = ChatServices.Address(given.Url);
                        var old = store.Read().Services.FirstOrDefault(s => s.Id == given.Id);
                        // the saved key goes only to the place it was saved for
                        string key = given.Key.Length == 0 && old != null && ChatServices.SamePlace(old.Url, url ?? "") ? old.Key : given.Key;
                        if (url == null || !ChatServices.KeyOk(key))
                            problem = url == null ? "svcaddress" : "svckeytext";
                        else
                            models = await ChatRemote.Models(url, key, CancellationToken.None);
                        break;
                }
            }
            catch (ChatServiceException e)
            {
                (problem, detail) = (e.Code, e.Detail);
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                problem = "disk";
            }
            catch (Exception e)
            {
                CrashLog.Write("chat service", e);
                problem = "svcanswer";
            }
            LocalOnWindow(() =>
            {
                LocalPost(
                    new
                    {
                        t = "chatService",
                        op,
                        rid,
                        id,
                        models,
                        problem,
                        detail,
                    }
                );
                ChatState();
            });
        });
    }
}
