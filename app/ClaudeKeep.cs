using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// How long Claude Code keeps conversations: the key "cleanupPeriodDays" of its settings.json (whole days, at least 1,
// 30 when not set: code.claude.com/docs/en/settings-reference). Only that one value is ever changed, every other byte of the
// file stays, and a file that is not plain JSON is left alone.
static class ClaudeKeep
{
    const string Key = "cleanupPeriodDays";
    public const int Default = 30,
        MaxDays = 36500,
        ChilliDays = 365; // what sessions Chilli starts are given when the user has set nothing
    const int MaxBytes = 1024 * 1024;

    public sealed class Plan
    {
        public string Problem, // nothing can be changed, and why
            Value, // what the file says now, null = not set
            Before, // the line as it is, "" = there is none
            After, // the line as it will be
            Stamp; // the file the plan was made for
        public byte[] Bytes;
    }

    // content null = there is no file
    public static Plan Make(byte[] content, int days)
    {
        var plan = new Plan { Stamp = StampOf(content), After = "\"" + Key + "\": " + days, Before = "" };
        if (days < 1 || days > MaxDays)
            return Refuse(plan, "Pick between 1 and " + MaxDays + " days.");
        if (content == null)
        {
            plan.Bytes = Encoding.UTF8.GetBytes("{\n  " + plan.After + "\n}\n");
            return plan;
        }
        if (content.Length > MaxBytes)
            return Refuse(plan, "settings.json is too large to change here.");
        int bom = content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF ? 3 : 0;
        int open = -1,
            first = -1,
            from = -1,
            to = -1,
            found = 0;
        try
        {
            var span = new ReadOnlySpan<byte>(content, bom, content.Length - bom);
            new UTF8Encoding(false, true).GetCharCount(span); // refuses bytes that are not UTF-8
            var r = new Utf8JsonReader(span); // no comments, no trailing commas
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject)
                return Refuse(plan, "settings.json is not a JSON object.");
            open = bom + (int)r.TokenStartIndex;
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                int name = bom + (int)r.TokenStartIndex;
                if (first < 0)
                    first = name;
                bool ours = r.ValueTextEquals(Key);
                r.Read();
                int start = bom + (int)r.TokenStartIndex;
                r.Skip();
                if (!ours)
                    continue;
                found++;
                from = start;
                to = bom + (int)r.BytesConsumed;
            }
            while (r.Read()) { } // anything after the object is an error
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is ArgumentException)
        {
            return Refuse(plan, "Chilli cannot read settings.json as JSON, so it leaves it alone.");
        }
        if (found > 1)
            return Refuse(plan, "settings.json has " + Key + " more than once.");
        if (found == 1)
        {
            plan.Value = Encoding.UTF8.GetString(content, from, to - from);
            plan.Before = "\"" + Key + "\": " + plan.Value;
            plan.Bytes = Splice(content, from, to, days.ToString());
            return plan;
        }
        // a new first entry, laid out like the one that follows it
        string gap = first < 0 ? "" : Encoding.UTF8.GetString(content, open + 1, first - open - 1);
        plan.Bytes = Splice(content, open + 1, open + 1, first < 0 ? "\n  " + plan.After + "\n" : gap + plan.After + ",");
        return plan;
    }

    static Plan Refuse(Plan plan, string why)
    {
        plan.Problem = why;
        return plan;
    }

    static byte[] Splice(byte[] content, int from, int to, string text) =>
        content.Take(from).Concat(Encoding.UTF8.GetBytes(text)).Concat(content.Skip(to)).ToArray();

    static string StampOf(byte[] content) => content == null ? "none" : Convert.ToHexString(SHA256.HashData(content));

    // the plan for the file as it is on disk
    public static Plan For(string file, int days)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.LinkTarget != null)
            {
                info = info.ResolveLinkTarget(true) as FileInfo;
                if (info == null || !info.Exists)
                    return Refuse(new Plan(), "settings.json is a link to a file that is not there, so Chilli leaves it alone.");
            }
            if (info.Exists && info.Length > MaxBytes)
                return Refuse(new Plan(), "settings.json is too large to change here.");
            return Make(info.Exists ? File.ReadAllBytes(info.FullName) : null, days);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return Refuse(new Plan(), "settings.json could not be read.");
        }
    }

    // Does the user's own settings.json in this folder decide? Also true when that cannot be told: a number of ours must never
    // stand in for theirs (Claude Code itself deletes nothing while it cannot read a settings file).
    public static bool UserDecides(string folder)
    {
        var plan = For(Path.Combine(folder, "settings.json"), ChilliDays);
        return plan.Problem != null || plan.Value != null;
    }

    // Writes the plan the user saw. Null = done, else why not. The file as it was before the first change is kept beside it.
    public static string Apply(string file, int days, string stamp)
    {
        try
        {
            var plan = For(file, days);
            if (plan.Problem != null)
                return plan.Problem;
            if (plan.Stamp != stamp)
                return "settings.json changed in the meantime. Look at the change again.";
            // a settings file that is a link stays one
            string target = new FileInfo(file).LinkTarget == null ? file : new FileInfo(file).ResolveLinkTarget(true).FullName;
            bool there = File.Exists(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string tmp = target + ".chilli-tmp",
                backup = target + ".chilli-backup";
            File.Delete(tmp);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = there ? File.GetUnixFileMode(target) : UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var s = new FileStream(tmp, options))
            {
                s.Write(plan.Bytes);
                s.Flush(true);
            }
            if (there && !File.Exists(backup) && new FileInfo(backup).LinkTarget == null)
                File.Copy(target, backup);
            File.Move(tmp, target, true);
            return null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return "settings.json could not be written: " + e.Message;
        }
    }
}
