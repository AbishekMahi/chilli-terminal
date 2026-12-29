using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The quick notes, window side: answers web/notes.js. The files are in NoteStore.cs.
//   page -> {t:"notes", op:...}   window -> notesAll, noteSaved, noteErased, noteVersions
partial class MainForm
{
    readonly object noteTurn = new object();
    Task noteWork = Task.CompletedTask;
    NoteStore noteStore;
    readonly Dictionary<string, long> noteNewest = new Dictionary<string, long>(); // note: the number of its last save
    long noteSaves;
    readonly HashSet<string> notesUnsaved = new HashSet<string>(); // the disk refused them; closing the window asks first

    void OnNotes(JsonElement r)
    {
        if (!uiMsgFromApp)
            return;
        string id = Str(r, "id");
        switch (Str(r, "op"))
        {
            case "list":
                NoteWork(() =>
                {
                    var notes = NoteFiles.List(out int hidden);
                    return new
                    {
                        t = "notesAll",
                        notes = notes.Select(n => new
                        {
                            id = n.Id,
                            text = n.Text,
                            color = n.Color,
                            made = n.Made,
                            archived = n.Archived,
                            group = n.Group,
                            pinned = n.Pinned,
                        }),
                        hidden,
                        max = NoteStore.MaxText,
                    };
                });
                break;
            case "save":
                string text = null,
                    color = Str(r, "color"),
                    group = Str(r, "group");
                try
                {
                    text = Str(r, "text");
                }
                catch (InvalidOperationException) { } // half a character: answered as not saved below
                bool archived = IsTrue(r, "archived"),
                    pinned = IsTrue(r, "pinned");
                long turn = r.TryGetProperty("turn", out var n) && n.TryGetInt64(out long v) ? v : 0;
                // every key sends the whole note: a text that still waits for the disk gives way to the newer one
                long mine = Interlocked.Increment(ref noteSaves);
                lock (noteNewest)
                    noteNewest[id] = mine;
                NoteWork(() =>
                {
                    lock (noteNewest)
                        if (noteNewest[id] != mine)
                            return null;
                    bool ok = false;
                    try
                    {
                        NoteFiles.Save(id, text, color, archived, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), group, pinned);
                        ok = true;
                    }
                    catch (Exception e) when (IsFileTrouble(e) || e is ArgumentException) { }
                    lock (notesUnsaved)
                        if (ok)
                            notesUnsaved.Remove(id);
                        else
                            notesUnsaved.Add(id);
                    return new
                    {
                        t = "noteSaved",
                        id,
                        turn,
                        ok,
                    };
                });
                break;
            case "versions":
                if (ChatCore.IdOk(id))
                    NoteWork(() =>
                        new
                        {
                            t = "noteVersions",
                            id,
                            versions = NoteFiles.Versions(id).Select(v => new { at = v.At, text = v.Text }),
                        }
                    );
                break;
            case "erase": // the user said yes in the page
                if (ChatCore.IdOk(id))
                    NoteWork(() =>
                    {
                        bool gone = false;
                        try
                        {
                            NoteFiles.Erase(id);
                            gone = true;
                        }
                        catch (Exception e) when (IsFileTrouble(e) || e is ArgumentException) { }
                        if (gone)
                            lock (notesUnsaved)
                                notesUnsaved.Remove(id);
                        return new
                        {
                            t = "noteErased",
                            id,
                            ok = gone,
                        };
                    });
                break;
            case "folder":
                try
                {
                    Directory.CreateDirectory(Profile.NotesDir); // it is not there before the first note
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    PostToast("The folder of the notes cannot be opened: " + Profile.NotesDir);
                    break;
                }
                RevealFile(Profile.NotesDir);
                break;
        }
    }

    // chilli-cli ui note: an agent can add a note, nothing else. It never reads, changes or archives one
    string NoteFromAgent(string text, string color, string group, int session)
    {
        string id = Guid.NewGuid().ToString("D");
        text = string.Join("\n", text.Split('\n').Select(l => TextClean.Clean(l.TrimEnd(), NoteStore.MaxAdded))).Trim();
        if (text.Length == 0)
            return UiAgentCore.Fail("bad_request", "the note has no text");
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bool saved = false;
        var work = NoteWork(() =>
        {
            NoteFiles.Save(id, text, color, false, now, group);
            saved = true;
            return new
            {
                t = "noteAdded",
                session,
                note = new
                {
                    id,
                    text,
                    color,
                    made = now,
                    archived = false,
                    group,
                    pinned = false,
                },
            };
        });
        if (!work.Wait(UiAgentCore.PageMs - 500))
            return UiAgentCore.Fail("internal", "the disk is slow and the note is still being saved; do not send it again");
        if (!saved)
            return UiAgentCore.Fail("internal", "the note could not be saved on the disk");
        return UiAgentCore.Ok(new { added = true });
    }

    NoteStore NoteFiles
    {
        get
        {
            lock (noteTurn)
                return noteStore ??= new NoteStore(Profile.NotesDir);
        }
    }

    bool NotesLoseWork
    {
        get
        {
            lock (notesUnsaved)
                return notesUnsaved.Count > 0;
        }
    }

    // Beside the window's thread, one after the other: an older text never overtakes a newer one
    Task NoteWork(Func<object> work)
    {
        lock (noteTurn)
            return noteWork = noteWork.ContinueWith(
                _ =>
                {
                    object answer;
                    try
                    {
                        answer = work();
                    }
                    catch (Exception e) when (IsFileTrouble(e))
                    {
                        answer = new { t = "notesTrouble" };
                    }
                    if (answer != null)
                        LocalOnWindow(() => LocalPost(answer));
                },
                TaskScheduler.Default
            );
    }

    // The window closes: what the page has sent is written first
    void NotesFinish()
    {
        Task last;
        lock (noteTurn)
            last = noteWork;
        try
        {
            last.Wait(2000);
        }
        catch (AggregateException) { }
    }
}
