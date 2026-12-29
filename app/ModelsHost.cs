using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// The built-in engine and its models, window side: answers the Models page (web/models.js), keeps the library and the
// downloads, starts the engine when a session needs it and puts another model behind the running sessions.
//   page -> {t:"models", op:...}   window -> modelsList, modelsFound, modelsFiles, modelsSwitched, modelsAdded
// The fields belong to the window's thread; work on files, the network and the engine runs beside it.
partial class MainForm
{
    const int ModelsPostMs = 250,
        MaxModelJobs = 3;

    sealed class ModelJob
    {
        public string Id;
        public HubFile File;
        public long Done;
        public string State = "running";
        public string Problem;
        public CancellationTokenSource Stop;
        public bool Dropped; // cancelled: its unfinished file goes too
    }

    readonly SemaphoreSlim engineTurn = new SemaphoreSlim(1, 1);

    // when a starting session last got the engine: it counts as in use before that session is in the list. Used inside the lock
    const int HandedMs = 120000;
    long? engineHanded;
    bool EngineHanded
    {
        get { return engineHanded != null && Environment.TickCount64 - engineHanded < HandedMs; }
    }
    readonly List<ModelJob> modelJobs = new List<ModelJob>();
    readonly HashSet<string> modelsLeaving = new HashSet<string>(); // cancelled, their unfinished file is not deleted yet
    readonly Dictionary<string, List<HubFile>> modelFiles = new Dictionary<string, List<HubFile>>(); // offered to the page: only these can be downloaded
    ModelLibrary modelLibrary;
    EngineRecord engine;
    string engineState = "none",
        engineProblem;
    int enginePercent;
    long modelsPosted;
    bool modelsWaiting,
        modelsOpen;
    CancellationTokenSource modelsSearch;

    // the size and fit of the models in the list of a search, a few at a time
    const int MaxSizeAsks = 4,
        MaxKnownModels = 100;
    readonly SemaphoreSlim modelsSizeTurn = new SemaphoreSlim(MaxSizeAsks);
    readonly Dictionary<string, HubFiles> modelsKnown = new Dictionary<string, HubFiles>(); // the lists of files that were read
    readonly HashSet<string> modelsAsk = new HashSet<string>(); // found and not asked yet: each one is asked once
    CancellationTokenSource modelsSizes;

    static string EngineDir
    {
        get { return Path.Combine(Profile.LocalDir, "engine"); }
    }

    static string ModelsDir
    {
        get { return Path.Combine(Profile.LocalDir, "models"); }
    }

    static string EnginePreset
    {
        get { return Path.Combine(EngineDir, "model.ini"); }
    }

    static string EngineKeyFile
    {
        get { return Path.Combine(EngineDir, "key"); }
    }

    static string EngineRecordFile
    {
        get { return Path.Combine(EngineDir, "engine.json"); }
    }

    ModelLibrary Library
    {
        get
        {
            if (modelLibrary == null)
            {
                modelLibrary = new ModelLibrary(Path.Combine(CfgDir, "models.json"), ModelsDir);
                modelLibrary.Load();
                engine = EngineNow();
                LocalModels.KeyFile = EngineKeyFile;
                engineState = EngineFiles.Installed(EngineDir) != null ? "ready" : "none";
            }
            return modelLibrary;
        }
    }

    static long TotalMemory
    {
        get { return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes; }
    }

    void OnModels(JsonElement r)
    {
        if (!uiMsgFromApp)
            return;
        string op = Str(r, "op"),
            id = Str(r, "id"),
            job = Str(r, "job");
        switch (op)
        {
            case "list":
                modelsOpen = true;
                ModelsRefresh(true);
                break;
            case "closed":
                modelsOpen = false;
                modelsSearch?.Cancel();
                break;
            case "add":
                ModelAdd();
                break;
            case "addFolder":
                ModelAddFolder();
                break;
            case "look":
                ModelsLook(ModelSearch.Roots(UserHome));
                break;
            case "lookStop":
                modelsLooking?.Cancel();
                break;
            case "search":
                ModelSearchHub(Int(r, "rid"), Str(r, "words"));
                break;
            case "files":
                ModelFiles(Int(r, "rid"), Str(r, "repo"));
                break;
            case "size":
                ModelSize(Int(r, "rid"), Str(r, "repo"));
                break;
            case "download":
                ModelDownloadStart(Str(r, "repo"), Str(r, "file"));
                break;
            case "pause":
                ModelJobOf(job)?.Stop.Cancel();
                break;
            case "resume":
                if (ModelJobOf(job) is ModelJob again && (again.State == "paused" || again.State == "failed"))
                    ModelJobRun(again);
                break;
            case "cancel":
                ModelJobDrop(ModelJobOf(job));
                break;
            case "remove":
                ModelRemove(id, IsTrue(r, "deleteFile"));
                break;
            case "use":
                ModelUse(id);
                break;
            case "engine":
                EngineGet();
                break;
        }
    }

    // ---------------- what the page shows ----------------
    // Often called while a download runs: at most one message in a quarter of a second
    void ModelsChanged()
    {
        if (!modelsOpen || modelsWaiting)
            return;
        long wait = modelsPosted + ModelsPostMs - Environment.TickCount64;
        if (wait <= 0)
        {
            ModelsPost();
            return;
        }
        modelsWaiting = true;
        Task.Delay((int)wait)
            .ContinueWith(_ =>
                LocalOnWindow(() =>
                {
                    modelsWaiting = false;
                    ModelsPost();
                })
            );
    }

    readonly Dictionary<string, (GgufInfo info, bool missing)> modelFacts = new Dictionary<string, (GgufInfo, bool)>();

    static readonly List<ModelFinder.Place> ModelPlaces = ModelFinder.Places(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable
    );
    static readonly object modelsLook = new object();

    // Puts the models of other programs on the list. Beside the window's thread, when the user opens a list of models
    static void ModelsFind(ModelLibrary library)
    {
        lock (modelsLook)
            try
            {
                if (library.AddFound(ModelFinder.Find(ModelPlaces)))
                    library.Save();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // the list could not be saved: they are found again next time
            }
    }

    // The headers are read once per file, away from the window's thread
    void ModelsRefresh(bool find = false)
    {
        var library = Library;
        Task.Run(() =>
        {
            if (find)
            {
                ModelsFind(library);
                LocalOnWindow(ModelsLookQuick);
            }
            var entries = library.Entries;
            var facts = entries.ToDictionary(e => e.Id, e => ModelRead(e.Path));
            LocalOnWindow(() =>
            {
                modelFacts.Clear();
                foreach (var f in facts)
                    modelFacts[f.Key] = f.Value;
                ModelsPost();
            });
        });
    }

    static (GgufInfo info, bool missing) ModelRead(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return (GgufFile.Read(f), false);
        }
        catch (Exception e)
            when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
        {
            return (null, true);
        }
    }

    void ModelsPost()
    {
        modelsPosted = Environment.TickCount64;
        long memory = TotalMemory;
        LocalPost(
            new
            {
                t = "modelsList",
                engine = new
                {
                    state = engineState,
                    percent = enginePercent,
                    model = engine?.Model,
                    problem = engineProblem,
                },
                memory,
                look = new
                {
                    on = modelsLooking != null,
                    folders = modelsLooked,
                    found = modelsLookFound,
                    end = modelsLookEnd,
                },
                models = Library.Entries.Select(e =>
                {
                    modelFacts.TryGetValue(e.Id, out var f);
                    var fit = ModelFit.Judge(e.Size, f.info, memory);
                    return new
                    {
                        id = e.Id,
                        label = e.Label,
                        size = e.Size,
                        fit = fit.Level,
                        context = fit.Context,
                        tools = f.info?.Tools,
                        missing = f.missing,
                        owned = e.Owned,
                        from = e.Owned ? null : ModelFinder.From(e.Path, ModelPlaces),
                    };
                }),
                jobs = modelJobs.Select(j => new
                {
                    job = j.Id,
                    repo = j.File.Repo,
                    file = j.File.Path,
                    done = j.Done,
                    size = j.File.Size,
                    state = j.State,
                    problem = j.Problem,
                }),
            }
        );
    }

    // ---------------- the rest of this computer ----------------
    const int LookAgainMs = 5 * 60 * 1000;
    static string UserHome => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    long modelsQuickAt = -LookAgainMs;
    CancellationTokenSource modelsLooking; // the user lets every folder be looked at
    int modelsLooked,
        modelsLookFound;
    string modelsLookEnd = ""; // done or stopped

    // After the usual folders are shown: what the Mac knows by name, or a short look on Windows
    void ModelsLookQuick()
    {
#if TESTDRIVE
        if (Environment.GetEnvironmentVariable("CHILLI_TEST_LOOK") != "1")
            return; // a test must not see the models of the person who runs it
#endif
        if (modelsLooking != null || Environment.TickCount64 - modelsQuickAt < LookAgainMs)
            return;
        modelsQuickAt = Environment.TickCount64;
        var library = Library;
        Task.Run(() =>
        {
            var found = new List<string>();
            if (Os.Mac)
                found = ModelSearch.Spotlight();
            else
                ModelSearch.Walk(ModelSearch.Roots(UserHome), true, found.Add, _ => { }, CancellationToken.None);
            if (ModelsKeep(library, found))
                LocalOnWindow(() => ModelsRefresh());
        });
    }

    static bool ModelsKeep(ModelLibrary library, List<string> found)
    {
        lock (modelsLook)
            try
            {
                if (!library.AddFound(found))
                    return false;
                library.Save();
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return true; // the list could not be saved: they are found again next time
            }
    }

    // Every folder below these, until it is done or the user stops it. chosen: the user picked the folder, so a model in it
    // that was taken off the list comes back.
    void ModelsLook(List<string> roots, bool chosen = false)
    {
        if (modelsLooking != null)
            return;
        var stop = modelsLooking = new CancellationTokenSource();
        var library = Library;
        modelsLooked = modelsLookFound = 0;
        modelsLookEnd = "";
        ModelsPost();
        Task.Run(() =>
        {
            bool whole = false;
            long told = 0;
            try
            {
                whole = ModelSearch.Walk(
                    roots,
                    false,
                    path =>
                    {
                        Interlocked.Increment(ref modelsLookFound);
                        if (chosen && library.Add(path, out _) != null)
                            library.Save();
                        if (chosen || ModelsKeep(library, new List<string> { path }))
                            LocalOnWindow(() => ModelsRefresh());
                    },
                    n =>
                    {
                        modelsLooked = n;
                        if (Environment.TickCount64 - told < ModelsPostMs)
                            return;
                        told = Environment.TickCount64;
                        LocalOnWindow(ModelsChanged);
                    },
                    stop.Token
                );
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // the list could not be saved
            LocalOnWindow(() =>
            {
                modelsLooking = null;
                modelsLookEnd = whole ? "done" : "stopped";
                ModelsRefresh();
            });
        });
    }

    void ModelAddFolder()
    {
        string path;
        using (var dlg = new FolderBrowserDialog { Description = "Choose a folder with models", UseDescriptionForTitle = true })
            path = AskDialog(dlg) == DialogResult.OK ? dlg.SelectedPath : null;
        if (path != null && SafePath.IsLocalDrivePath(path))
            ModelsLook(new List<string> { path }, true);
    }

    // ---------------- finding and downloading ----------------
    void ModelSearchHub(int rid, string words)
    {
        modelsSearch?.Cancel();
        modelsSizes?.Cancel();
        modelsSizes = new CancellationTokenSource();
        modelsAsk.Clear();
        var stop = (modelsSearch = new CancellationTokenSource()).Token;
        Task.Run(async () =>
        {
            List<HubModel> found = null;
            string problem = null;
            try
            {
                found = await ModelHub.Search(words, stop);
            }
            catch (ModelDownloadException e)
            {
                problem = e.Code;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            LocalOnWindow(() =>
            {
                if (stop.IsCancellationRequested)
                    return;
                found ??= new List<HubModel>();
                modelsAsk.UnionWith(found.Select(m => m.Repo));
                LocalPost(
                    new
                    {
                        t = "modelsFound",
                        rid,
                        problem,
                        repos = found.Select(m => new
                        {
                            repo = m.Repo,
                            downloads = m.Downloads,
                            likes = m.Likes,
                            gated = m.Gated,
                        }),
                    }
                );
            });
        });
    }

    void ModelKnow(string repo, HubFiles files)
    {
        if (modelsKnown.Count >= MaxKnownModels)
            modelsKnown.Clear();
        modelsKnown[repo] = files;
    }

    // The size and fit of one model of the last search. The page asks for the rows on screen
    void ModelSize(int rid, string repo)
    {
        if (modelsSizes == null || !modelsAsk.Remove(repo))
            return;
        var stop = modelsSizes.Token;
        long memory = TotalMemory;
        modelsKnown.TryGetValue(repo, out var known);
        Task.Run(async () =>
        {
            string problem = null;
            var files = known;
            try
            {
                if (files == null)
                {
                    await modelsSizeTurn.WaitAsync(stop);
                    try
                    {
                        files = (HubFiles)await ModelHub.Files(repo, stop);
                    }
                    finally
                    {
                        modelsSizeTurn.Release();
                    }
                }
            }
            catch (ModelDownloadException e)
            {
                problem = e.Code;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            var best = ModelHub.Typical(files, memory);
            LocalOnWindow(() =>
            {
                if (files != null)
                    ModelKnow(repo, files);
                if (stop.IsCancellationRequested)
                    return;
                LocalPost(
                    new
                    {
                        t = "modelsSize",
                        rid,
                        repo,
                        problem,
                        size = best?.Size ?? 0,
                        quant = best?.Quant,
                        split = files != null && files.SkippedFiles.Exists(f => f.Reason == "split"),
                        weak = best != null && ModelHub.IsWeak(best.Quant),
                        fit = best == null ? null : ModelFit.Judge(best.Size, null, memory).Level,
                    }
                );
            });
        });
    }

    void ModelFiles(int rid, string repo)
    {
        modelsSearch?.Cancel();
        var stop = (modelsSearch = new CancellationTokenSource()).Token;
        long memory = TotalMemory;
        modelsKnown.TryGetValue(repo, out var known);
        Task.Run(async () =>
        {
            var usable = new HubFiles();
            string problem = null;
            try
            {
                usable = known ?? (HubFiles)await ModelHub.Files(repo, stop);
            }
            catch (ModelDownloadException e)
            {
                problem = e.Code;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            var best = ModelHub.Suggest(usable, memory);
            LocalOnWindow(() =>
            {
                if (stop.IsCancellationRequested)
                    return; // another model was opened meanwhile
                modelFiles.Clear(); // the page shows one repository at a time
                modelFiles[repo] = usable;
                if (problem == null)
                    ModelKnow(repo, usable);
                LocalPost(
                    new
                    {
                        t = "modelsFiles",
                        rid,
                        problem,
                        skipped = usable.Skipped,
                        files = usable.Select(f => new
                        {
                            file = f.Path,
                            size = f.Size,
                            quant = f.Quant,
                            fit = ModelFit.Judge(f.Size, null, memory).Level,
                            suggested = f == best,
                        }),
                    }
                );
            });
        });
    }

    ModelJob ModelJobOf(string id)
    {
        return modelJobs.Find(j => j.Id == id);
    }

    void ModelDownloadStart(string repo, string path)
    {
        var file = modelFiles.TryGetValue(repo, out var files) ? files.Find(f => f.Path == path) : null;
        if (file == null || modelJobs.Exists(j => j.File.Sha256 == file.Sha256))
            return;
        if (modelsLeaving.Contains(file.Sha256))
        {
            PostToast("The cancelled download is still being removed. Try again in a moment.");
            return;
        }
        if (modelJobs.Count >= MaxModelJobs)
        {
            PostToast("Three downloads are open. Finish or cancel one first.");
            return;
        }
        var job = new ModelJob { Id = Guid.NewGuid().ToString("N").Substring(0, 16), File = file };
        modelJobs.Add(job);
        ModelJobRun(job);
    }

    string ModelTarget(HubFile f)
    {
        return Library.TargetFor(f.Repo, f.Path, f.Sha256);
    }

    void ModelJobRun(ModelJob job)
    {
        job.State = "running";
        job.Problem = null;
        job.Stop = new CancellationTokenSource();
        var stop = job.Stop.Token;
        string target = ModelTarget(job.File);
        var progress = new Progress<long>(n =>
            LocalOnWindow(() =>
            {
                job.Done = n;
                if (job.State == "running" && n >= job.File.Size)
                    job.State = "checking"; // the checksum of some gigabytes takes a while
                ModelsChanged();
            })
        );
        ModelsChanged();
        Task.Run(async () =>
        {
            string problem = null;
            bool paused = false;
            try
            {
                Os.PrivateDir(ModelsDir);
                await ModelDownload.Get(ModelHub.DownloadUrl(job.File), job.File.Sha256, job.File.Size, target, progress, stop);
                if (ModelRead(target).info == null)
                {
                    File.Delete(target);
                    problem = "notGguf";
                }
            }
            catch (OperationCanceledException)
            {
                paused = true;
            }
            catch (ModelDownloadException e)
            {
                problem = e.Code;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                problem = "path";
            }
            LocalOnWindow(() => ModelJobEnded(job, target, problem, paused));
        });
    }

    void ModelJobEnded(ModelJob job, string target, string problem, bool paused)
    {
        if (job.Dropped)
        {
            ModelDiscard(job, target, problem == null && !paused);
            return;
        }
        if (paused || problem != null)
        {
            job.State = paused ? "paused" : "failed";
            job.Problem = problem;
            ModelsChanged();
            return;
        }
        if (Library.AddDownloaded(target, job.File.Repo, job.File.Path, job.File.Sha256, out string refused) == null)
        {
            job.State = "failed";
            job.Problem = refused;
            ModelsChanged();
            return;
        }
        modelJobs.Remove(job);
        LibrarySave();
        ModelsRefresh();
    }

    void ModelJobDrop(ModelJob job)
    {
        if (job == null)
            return;
        modelJobs.Remove(job);
        modelsLeaving.Add(job.File.Sha256);
        job.Dropped = true;
        if (job.State == "running" || job.State == "checking")
            job.Stop.Cancel(); // its file goes when the download has let go of it
        else
            ModelDiscard(job, ModelTarget(job.File));
        ModelsChanged();
    }

    // whole: it was cancelled after its last byte, so the finished file is there and in no list
    void ModelDiscard(ModelJob job, string target, bool whole = false)
    {
        bool listed = Library.Entries.Any(e => e.Path.Equals(target, Os.Names));
        Task.Run(() =>
        {
            ModelDownload.Discard(target);
            if (whole && !listed)
                try
                {
                    File.Delete(target);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // in use by another program: it stays
                }
            LocalOnWindow(() => modelsLeaving.Remove(job.File.Sha256));
        });
    }

    // ---------------- the library ----------------
    void ModelAdd()
    {
        string path = PickModelFile();
        if (path == null)
            return;
        Task.Run(() =>
        {
            var (info, missing) = ModelRead(path);
            string problem =
                !EngineCore.PathOk(path) || missing ? "path"
                : info == null ? "notGguf"
                : info.SplitCount > 1 ? "unsupported"
                : null;
            LocalOnWindow(() =>
            {
                var entry = problem == null ? Library.Add(path, out problem) : null;
                if (entry != null)
                    LibrarySave();
                LocalPost(
                    new
                    {
                        t = "modelsAdded",
                        ok = entry != null,
                        problem,
                        id = entry?.Id,
                    }
                );
                ModelsRefresh();
            });
        });
    }

    void ModelRemove(string id, bool deleteFile)
    {
        var library = Library;
        bool inUse = EngineInUse,
            answering = chatJob != null;
        Task.Run(async () =>
        {
            string said = null;
            await engineTurn.WaitAsync(); // a switch to this model or away from it ends first
            try
            {
                var now = EngineNow();
                bool holds = now != null && now.Model == id;
                if (holds && (inUse || EngineHanded))
                    said = "Sessions use this model. Switch to another one first.";
                else if (holds && answering)
                    said = "The chat is using this model. Wait for the answer or stop it first.";
                else
                {
                    if (holds)
                        EngineRun.Stop(now); // waits for its end: Windows does not delete a file that is open
                    if (!library.Remove(id, deleteFile))
                        said = "The file could not be deleted. Another program may be using it.";
                }
            }
            finally
            {
                engineTurn.Release();
            }
            LocalOnWindow(() =>
            {
                if (said != null)
                    PostToast(said);
                else
                    LibrarySave();
                if (engine != null && !EngineRun.Alive(engine))
                {
                    engine = null;
                    EngineShow("ready");
                }
                ModelsRefresh();
                ChatState();
            });
        });
    }

    void LibrarySave()
    {
        try
        {
            Library.Save();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            PostToast("The list of models could not be saved. Check that your disk has free space.");
        }
    }

    // null = nothing chosen
    string PickModelFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Choose a model file (.gguf)",
            Filter = "Models (*.gguf)|*.gguf",
            CheckFileExists = true,
        };
        return AskDialog(dlg) == DialogResult.OK ? dlg.FileName : null;
    }

    // ---------------- the engine ----------------
    const int EngineRestMs = 15 * 60000;
    System.Threading.Timer engineRest;

    // One look after a while, and again only as long as an engine runs. The next question or session starts it again
    void EngineRestLater()
    {
        engineRest ??= new System.Threading.Timer(_ => LocalOnWindow(EngineRest)); // the window's thread only
        engineRest.Change(EngineRestMs, Timeout.Infinite);
    }

    void EngineRest()
    {
        _ = Library; // it also reads which engine runs, one that an earlier window left too
        bool inUse = EngineInUse,
            answering = chatJob != null;
        Task.Run(async () =>
        {
            await engineTurn.WaitAsync();
            bool again = true;
            try
            {
                var now = EngineNow();
                again = EngineRun.Alive(now);
                if (again)
                {
                    var (state, _) = await EngineRun.Status(now, CancellationToken.None);
                    if (EngineCore.MayStop(state, inUse || EngineHanded, answering))
                    {
                        EngineRun.Stop(now);
                        again = false;
                        LocalOnWindow(() => EngineShow("ready")); // before the next one gets its turn and says "loading"
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is EngineException)
            {
                // looked at again later
            }
            finally
            {
                engineTurn.Release();
            }
            if (again)
                LocalOnWindow(EngineRestLater);
        });
    }

    bool EngineInUse
    {
        get { return LocalRecords.Values.Any(s => s.Server == LocalModels.BuiltIn); }
    }

    void EngineShow(string state, string problem = null, int percent = 0)
    {
        engineState = state;
        engineProblem = problem;
        enginePercent = percent;
        ModelsChanged();
    }

    void EngineGet()
    {
        if (engineState == "downloading")
            return;
        _ = Library;
        EngineShow("downloading");
        Task.Run(async () =>
        {
            string problem;
            await engineTurn.WaitAsync(); // a session that starts now may install it too
            try
            {
                problem = await EngineInstall(CancellationToken.None);
            }
            finally
            {
                engineTurn.Release();
            }
            LocalOnWindow(() => EngineShow(problem == null ? "ready" : "failed", problem));
        });
    }

    async Task<string> EngineInstall(CancellationToken stop)
    {
        try
        {
            Os.PrivateDir(EngineDir);
            var progress = new Progress<int>(p => LocalOnWindow(() => EngineShow("downloading", null, p)));
            await EngineFiles.Install(EngineDir, progress, stop);
            return null;
        }
        catch (ModelDownloadException e)
        {
            return e.Code;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
        {
            return "engine";
        }
    }

    // Makes the engine run with this model. null = done, else a short code. The model that ran before comes back when the
    // new one does not start. Runs beside the window's thread, one call at a time: what runs now is read inside the lock, so
    // that two sessions that start together get one engine. library: taken on the window's thread, it locks itself.
    // forSession: a session is about to start with it. wanted: the context size chosen for the chat, 0 = what suits this computer
    async Task<string> EngineUse(
        ModelLibrary library,
        ModelEntry entry,
        bool inUse,
        bool forSession,
        int wanted,
        CancellationToken stop
    )
    {
        await engineTurn.WaitAsync(stop).ConfigureAwait(false);
        string problem = "engine";
        try
        {
            problem = await EngineUseNow(library, entry, inUse || EngineHanded, forSession, wanted, stop).ConfigureAwait(false);
            if (problem == null && forSession)
                engineHanded = Environment.TickCount64;
            return problem;
        }
        catch (EngineException e)
        {
            return problem = e.Code;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
        {
            return problem = "path";
        }
        finally
        {
            var now = EngineNow();
            bool runs = EngineRun.Alive(now);
            string shown =
                runs ? "loaded"
                : problem != null ? "failed"
                : "ready";
            LocalOnWindow(() =>
            {
                engine = now;
                EngineShow(shown, problem);
                if (runs)
                    EngineRestLater();
            });
            engineTurn.Release();
        }
    }

    async Task<string> EngineUseNow(
        ModelLibrary library,
        ModelEntry entry,
        bool inUse,
        bool forSession,
        int wanted,
        CancellationToken stop
    )
    {
        string program = EngineFiles.Installed(EngineDir);
        if (program == null)
        {
            string failed = await EngineInstall(stop).ConfigureAwait(false);
            program = failed == null ? EngineFiles.Installed(EngineDir) : null;
            if (program == null)
                return failed ?? "engine";
        }
        var (info, missing) = ModelRead(entry.Path);
        if (missing)
            return "gone";
        if (info == null)
            return "notGguf";
        var fit = ModelFit.Judge(entry.Size, info, TotalMemory);
        if (fit.Level == "no")
            return "memory";
        var old = EngineNow();
        bool alive = EngineRun.Alive(old);
        int context = ModelFit.Context(entry.Size, info, TotalMemory, wanted, old?.Context ?? 0, inUse, forSession);
        if (context == 0)
            return "smaller";
        LocalOnWindow(() => EngineShow("loading"));
        if (alive && old.Settled && old.Model == entry.Id && old.Context == context)
        {
            await EngineRun.Load(old, stop).ConfigureAwait(false);
            return null;
        }
        if (!alive)
        {
            // Sessions that still run know the old address. Without them a new one is safer: the old may belong to another program
            var fresh = await EngineRun.Start(program, EnginePreset, entry.Path, context, inUse ? old : null, stop).ConfigureAwait(false);
            try
            {
                fresh.Model = entry.Id;
                EngineSave(fresh); // before the long part: a window that ends now must find this engine again
                await EngineRun.Load(fresh, stop).ConfigureAwait(false);
                fresh.Settled = true;
                EngineSave(fresh);
                return null;
            }
            catch
            {
                EngineRun.Stop(fresh);
                if (old != null)
                    EngineSave(old); // so that no restart tries the model again that did not load
                throw;
            }
        }
        await EngineRun.Idle(old, stop).ConfigureAwait(false); // stopped or given up here, nothing has to be put back
        string idBefore = old.Model;
        bool settledBefore = old.Settled;
        var before = library.Find(idBefore);
        int contextBefore = old.Context;
        try
        {
            old.Model = entry.Id;
            old.Settled = false;
            EngineSave(old);
            await EngineRun.Use(old, EnginePreset, entry.Path, context, stop).ConfigureAwait(false);
            old.Settled = true;
            EngineSave(old);
            return null;
        }
        catch (EngineException e) when (e.Code == "busy")
        {
            // nothing was changed yet
            old.Model = idBefore;
            old.Settled = settledBefore;
            EngineSave(old);
            throw;
        }
        catch (Exception e)
            when (before != null
                && (e is EngineException || e is OperationCanceledException || e is IOException || e is UnauthorizedAccessException)
            )
        {
            old.Model = idBefore;
            EngineSave(old);
            await EngineRun.Use(old, EnginePreset, before.Path, contextBefore, CancellationToken.None).ConfigureAwait(false);
            old.Settled = true;
            EngineSave(old);
            throw;
        }
    }

    void EngineSave(EngineRecord record)
    {
        PrivateText(EngineKeyFile, record.Key);
        SafeFile.WriteAtomic(EngineRecordFile, EngineCore.Write(record));
    }

    // a file only this user can read, from its first byte on
    static void PrivateText(string file, string text)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (Os.Mac)
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        string part = file + ".new";
        File.Delete(part);
        using (var f = new FileStream(part, options))
            f.Write(System.Text.Encoding.ASCII.GetBytes(text));
        File.Move(part, file, true);
    }

    // the engine as it was saved last, for code that runs beside the window's thread
    static EngineRecord EngineNow()
    {
        return EngineCore.Read(SafeFile.ReadCapped(EngineRecordFile), SafeFile.ReadCapped(EngineKeyFile));
    }

    // done: hears the problem, null = it answers now. Only for a caller that looked before that nothing is in the way
    void ModelUse(string id, Action<string> done = null)
    {
        var entry = Library.Find(id);
        if (entry == null || engineState == "loading")
        {
            done?.Invoke("loading");
            return;
        }
        if (chatJob != null)
        {
            LocalPost(
                new
                {
                    t = "modelsSwitched",
                    id,
                    ok = false,
                    problem = "answering",
                    back = engine?.Model,
                }
            );
            return;
        }
        var library = Library;
        bool inUse = EngineInUse;
        _ = Chats; // made on the window's thread
        EngineShow("loading");
        Task.Run(async () =>
        {
            string problem = await EngineUse(library, entry, inUse, false, ChatContext(), CancellationToken.None);
            LocalOnWindow(() =>
            {
                bool runs = EngineRun.Alive(engine);
                LocalPost(
                    new
                    {
                        t = "modelsSwitched",
                        id,
                        ok = problem == null,
                        problem,
                        back = runs ? engine.Model : null,
                    }
                );
                foreach (var s in LocalRecords.Where(x => x.Value.Server == LocalModels.BuiltIn).Select(x => x.Key).ToList())
                    LocalInfo(s);
                ChatState();
                done?.Invoke(problem);
            });
        });
    }
}
