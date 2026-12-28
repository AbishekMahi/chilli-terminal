using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

// The quick notes, window side: answers web/notes.js. The files are in NoteStore.cs.
//   page -> {t:"notes", op:...}   window -> notesAll, noteSaved, noteVersions
partial class MainForm
{
    readonly object noteTurn = new object();
    Task noteWork = Task.CompletedTask;
    NoteStore noteStore;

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
                string text = Str(r, "text"),
                    color = Str(r, "color");
                bool archived = IsTrue(r, "archived");
                long turn = r.TryGetProperty("turn", out var n) && n.TryGetInt64(out long v) ? v : 0;
                NoteWork(() =>
                {
                    bool ok = false;
                    try
                    {
                        noteStore.Save(id, text, color, archived, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                        ok = true;
                    }
                    catch (Exception e) when (IsFileTrouble(e) || e is ArgumentException) { }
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
