using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The quick notes, window side: answers web/notes.js. The files are in NoteStore.cs.
//   page -> {t:"notes", op:...}   window -> notesAll, noteSaved, noteVersions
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
        noteStore ??= new NoteStore(Profile.NotesDir);
        string id = Str(r, "id");
        switch (Str(r, "op"))
        {
            case "list":
                NoteWork(() =>
                {
                    var notes = noteStore.List(out int hidden);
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
                        }),
                        hidden,
                        max = NoteStore.MaxText,
                    };
                });
                break;
            case "save":
                string text = null,
                    color = Str(r, "color");
                try
                {
                    text = Str(r, "text");
                }
                catch (InvalidOperationException) { } // half a character: answered as not saved below
                bool archived = IsTrue(r, "archived");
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
                        noteStore.Save(id, text, color, archived, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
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
                            versions = noteStore.Versions(id).Select(v => new { at = v.At, text = v.Text }),
                        }
                    );
                break;
            case "folder":
                RevealFile(Profile.NotesDir);
                break;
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
    void NoteWork(Func<object> work)
    {
        lock (noteTurn)
            noteWork = noteWork.ContinueWith(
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
