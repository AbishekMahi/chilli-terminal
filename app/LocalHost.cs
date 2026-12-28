using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Local models, window side: answers the dialog of the page (web/local.js), remembers which session is local, and holds back
// every start of a local session until its server was checked. Rules in LocalModels.cs, network in LocalProbe.cs.
//   page -> {t:"local", op:"find"|"prepare"|"cancel"|"list", ...}   window -> localFound, localReady, localInfo, localDown
// Everything here runs on the window's thread except the parts inside Task.Run.
partial class MainForm
{
    readonly LocalTickets localTickets = new LocalTickets();
    readonly HashSet<int> localChecking = new HashSet<int>(),
        localChecked = new HashSet<int>();
    Dictionary<int, LocalStart> localRecords;
    volatile HashSet<int> localIds = new HashSet<int>(); // a copy of the keys for other threads
    CancellationTokenSource localWork;

    static string LocalPath
    {
        get { return Path.Combine(CfgDir, "local.json"); }
    }

    Dictionary<int, LocalStart> LocalRecords
    {
        get { return localRecords ??= LocalModels.ReadRecords(SafeFile.ReadValid(LocalPath, SafeFile.IsJsonObject)); }
    }

    // the local model of a session, or null
    LocalStart LocalFor(int id)
    {
        return LocalRecords.TryGetValue(id, out var start) ? start : null;
    }

    void LocalPublish()
    {
        localIds = new HashSet<int>(LocalRecords.Keys);
    }

    void LocalSave()
    {
        LocalPublish();
        try
        {
            Directory.CreateDirectory(CfgDir);
            SafeFile.WriteAtomic(LocalPath, LocalModels.WriteRecords(LocalRecords));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // The saved tab is marked as local too: without a record it shows a card after a restart and starts nothing
        }
    }

    void LocalForget(int id)
    {
        localChecked.Remove(id);
        if (LocalRecords.Remove(id))
            LocalSave();
    }

    // Called for every saved tab. A session with a record is saved as local even if the page forgot it
    void LocalMark(int id, JsonElement tab, Dictionary<string, object> saved)
    {
        if (LocalFor(id) != null || tab.TryGetProperty("local", out var v) && v.ValueKind == JsonValueKind.True)
            saved["local"] = true;
    }

    // records of sessions that closed while Chilli could not write it down
    void LocalPrune(JsonElement r)
    {
        if (!r.TryGetProperty("open", out var open) || open.ValueKind != JsonValueKind.Array)
            return;
        var ids = open.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _))
            .Select(x => x.GetInt32())
            .ToHashSet();
        var closed = LocalRecords.Keys.Where(id => !ids.Contains(id)).ToList();
        foreach (int id in closed)
            LocalRecords.Remove(id);
        if (closed.Count > 0)
            LocalSave();
        if (File.Exists(EngineRecordFile))
            EngineRestLater(); // an engine of an earlier window
    }

    // ---------------- the dialog ----------------
    void OnLocal(JsonElement r)
    {
        if (!uiMsgFromApp)
            return;
        int Int(string name)
        {
            return r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;
        }
        switch (Str(r, "op"))
        {
            case "find":
                LocalFind(Int("rid"), Int("port"));
                break;
            case "prepare":
                LocalPrepare(
                    Int("rid"),
                    new LocalStart
                    {
                        Agent = Str(r, "agent"),
                        Server = Str(r, "server"),
                        Port = Int("port"),
                        Model = Str(r, "model"),
                    },
                    r.TryGetProperty("anyway", out var a) && a.ValueKind == JsonValueKind.True
                );
                break;
            case "cancel":
                localWork?.Cancel();
                break;
            case "list": // the page is ready and says which sessions are open
                LocalPrune(r);
                foreach (int id in LocalRecords.Keys.ToList())
                    LocalInfo(id);
                break;
        }
    }

    CancellationToken LocalNewWork()
    {
        localWork?.Cancel();
        localWork = new CancellationTokenSource();
        return localWork.Token;
    }

    void LocalFind(int rid, int extraPort)
    {
        var stop = LocalNewWork();
        string claude = ClaudeName();
        var library = Library;
        string running = engine?.Model;
        long memory = TotalMemory;
        Task.Run(async () =>
        {
            var ports = LocalProbe.UsualPorts.ToList();
            if (extraPort > 0 && extraPort <= 65535)
                ports.Add(extraPort);
            var servers = await LocalProbe.FindAll(ports, stop);
            ModelsFind(library);
            var builtIn = library.Entries.Select(e => BuiltInModel(e, e.Id == running, memory)).Where(m => m != null).ToList();
            if (stop.IsCancellationRequested)
                return;
            var dirs = AgentStart.FreshDirs();
            if (builtIn.Count > 0)
                servers.Insert(
                    0,
                    new LocalServer
                    {
                        Kind = LocalModels.BuiltIn,
                        Port = LocalModels.DefaultPort(LocalModels.BuiltIn),
                        State = "ok",
                        Models = builtIn,
                    }
                );
            PostLater(
                new
                {
                    t = "localFound",
                    rid,
                    servers = servers.Select(s => new
                    {
                        kind = s.Kind,
                        port = s.Port,
                        state = s.State,
                        models = s.Models.Select(m => new
                        {
                            name = m.Name,
                            label = m.Label,
                            size = m.Size,
                            tools = m.Tools,
                            context = m.Context,
                            maxContext = m.MaxContext,
                            loaded = m.Loaded,
                            nameOk = LocalModels.NameOk(m.Name),
                        }),
                    }),
                    agents = AgentStart
                        .Known.Where(a =>
                            a.Id == "claude" && claude == null || AgentStart.Find(a.Id == "claude" ? claude : a.Exe, dirs) != null
                        )
                        .Select(a => a.Id),
                    installed = LocalInstalled(dirs),
                    memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
                }
            );
        });
    }

    static LocalModel BuiltInModel(ModelEntry entry, bool loaded, long memory)
    {
        var (info, missing) = ModelRead(entry.Path);
        var fit = ModelFit.Judge(entry.Size, info, memory);
        return missing || info == null || fit.Level == "no"
            ? null
            : new LocalModel
            {
                Name = entry.Id,
                Key = entry.Id,
                Label = entry.Label,
                Size = entry.Size,
                Tools = info.Tools,
                Context = fit.Context,
                MaxContext = info.ContextLength,
                Loaded = loaded,
            };
    }

    string BuiltInLabel()
    {
        return Library.Find(engine?.Model)?.Label ?? "";
    }

    // model programs that are on this computer but may not be running
    static string[] LocalInstalled(List<string> dirs)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        bool Has(string command, string folder)
        {
            return AgentStart.Find(command, dirs) != null || AgentStart.TestPath == null && Directory.Exists(folder);
        }
        bool ollama = Has("ollama", Os.Mac ? "/Applications/Ollama.app" : Path.Combine(local, "Programs", "Ollama")),
            studio = Has("lms", Os.Mac ? "/Applications/LM Studio.app" : Path.Combine(local, "Programs", "LM Studio"));
        return new[] { ollama ? LocalModels.Ollama : null, studio ? LocalModels.LmStudio : null }.Where(x => x != null).ToArray();
    }

    // Start was pressed: check it all again, load an Ollama model to learn its context, then hand out a ticket
    void LocalPrepare(int rid, LocalStart start, bool anyway)
    {
        var stop = LocalNewWork();
        string refused = LocalModels.Problem(start.Agent, start.Server, start.Port, start.Model, null) ?? LocalCommandProblem(start.Agent);
        var builtIn = start.Server == LocalModels.BuiltIn ? BuiltInCheck(start, start.Model) : null;
        Task.Run(async () =>
        {
            string problem = refused ?? (builtIn != null ? await builtIn(stop) : await LocalProbe.Check(start, true, stop));
            if (problem == null && !anyway)
                problem = LocalModels.ContextProblem(start.Context);
            LocalOnWindow(() =>
            {
                if (stop.IsCancellationRequested)
                    return;
                string ticket = problem == null ? localTickets.Add(start, Environment.TickCount64) : null;
                LocalPost(
                    new
                    {
                        t = "localReady",
                        rid,
                        problem,
                        ticket,
                        context = start.Context,
                    }
                );
            });
        });
    }

    // The built-in engine is started here when it does not run. model = an id in the library, null = the one used last; it gets the
    // fixed name. Called on the window's thread; what it returns runs beside it.
    Func<CancellationToken, Task<string>> BuiltInCheck(LocalStart start, string model)
    {
        var library = Library; // first: it also reads which engine runs
        var entry = library.Find(model ?? engine?.Model);
        bool inUse = EngineInUse;
        return async stop =>
        {
            if (entry == null)
                return "gone";
            string problem = await EngineUse(library, entry, inUse, true, 0, stop);
            var now = problem == null ? EngineNow() : null;
            if (now == null)
                return problem ?? "down";
            start.Model = EngineCore.ModelName;
            start.Port = now.Port;
            start.Context = now.Context;
            return null;
        };
    }

    string LocalCommandProblem(string agent)
    {
        return agent == "claude" && LocalModels.SkipsQuestions(CfgStr("claude.command", "claude")) ? "skips" : null;
    }

    void LocalOnWindow(Action action)
    {
        try
        {
            BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // the window is closing
        }
    }

    void LocalPost(object message)
    {
        Post(JsonSerializer.Serialize(message));
    }

    // ---------------- starting ----------------
    // true = this "new" message must not start now. A first start needs its ticket; a restart waits for the check of its server
    // and comes back here with the id in localChecked. Without a record nothing starts: never another model, never the cloud.
    bool LocalHold(JsonElement r, int id)
    {
        if (localChecked.Remove(id) && LocalFor(id) != null)
        {
            LocalInfo(id);
            return false;
        }
        var ticket = localTickets.Take(Str(r, "local"), Environment.TickCount64);
        switch (LocalModels.Route(r, ticket != null, LocalFor(id) != null, uiMsgFromApp))
        {
            case LocalRoute.NotLocal:
                LocalForget(id); // a new session with the number of an old one
                return false;
            case LocalRoute.Start:
                LocalRecords[id] = ticket;
                LocalSave();
                LocalInfo(id);
                return false;
            case LocalRoute.Check:
                LocalCheck(r.Clone(), id);
                return true;
            default:
                LocalDown(id, "lost");
                return true;
        }
    }

    // Options of Claude Code: a local session never takes the user's own, they may name a cloud model or switch questions off
    string ClaudeOptions(int id)
    {
        if (LocalFor(id) != null)
            return LocalModels.ClaudeOptions;
        string own = CfgStr("claude.args", "");
        return string.IsNullOrWhiteSpace(own) ? "" : " " + own;
    }

#if MAC
    // OpenCode or Codex with a local model; null = Claude Code, which BuildCommand starts
    string LocalAgentCommand(int id)
    {
        var start = LocalFor(id);
        if (start.Agent == "claude")
            return null;
        string shell = ResolveShell();
        bool fish = MacShell.Fish(shell);
        return MacShell.Command(
            shell,
            AddPath(shell, AgentStart.ById(start.Agent).Exe) + LocalVariables(id, fish) + LocalModels.ShellCommand(start, fish),
            SessionVars(id)
        );
    }
#else
    // A local session and one with an account folder need PowerShell: only there Chilli can set its variables after the user's own profile has run
    string ShellFor(int id)
    {
        return LocalFor(id) != null || AccountOf(id) != null ? PowerShellPath() : ResolveShell();
    }
#endif

    // The variables of a local session as text for its shell, or nothing
    string LocalVariables(int id, bool fish = false)
    {
        var start = LocalFor(id);
        return start == null ? AccountVariables(id, fish)
            : Os.Mac ? LocalModels.ShellVariables(start, fish)
            : LocalModels.PowerShellVariables(start);
    }

    void LocalCheck(JsonElement message, int id)
    {
        if (!localChecking.Add(id))
            return;
        var start = LocalFor(id).Copy();
        string refused = LocalCommandProblem(start.Agent);
        var builtIn = start.Server == LocalModels.BuiltIn ? BuiltInCheck(start, null) : null;
        LocalInfo(id);
        Task.Run(async () =>
        {
            string problem =
                refused
                ?? (builtIn != null ? await builtIn(CancellationToken.None) : await LocalProbe.Check(start, false, CancellationToken.None));
            LocalOnWindow(() =>
            {
                localChecking.Remove(id);
                if (LocalFor(id) == null)
                    return; // closed in the meantime
                if (problem != null)
                {
                    LocalDown(id, problem);
                    return;
                }
                LocalRecords[id] = start;
                LocalSave();
                localChecked.Add(id);
                Control(message);
                localChecked.Remove(id); // this one check never counts for a later start
            });
        });
    }

    void LocalDown(int id, string problem)
    {
        LocalPost(
            new
            {
                t = "localDown",
                id,
                problem,
            }
        );
    }

    void LocalInfo(int id)
    {
        var s = LocalFor(id);
        LocalPost(
            new
            {
                t = "localInfo",
                id,
                agent = s.Agent,
                server = s.Server,
                port = s.Port,
                model = s.Server == LocalModels.BuiltIn ? BuiltInLabel() : s.Model,
                context = s.Context,
            }
        );
    }
}
