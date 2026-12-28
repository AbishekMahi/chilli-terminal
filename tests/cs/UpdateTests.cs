using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

// Updating (app\Update*.cs): which version is newer, the release address, checksums, download and what is refused.
static class UpdateTests
{
    static bool Throws(Action a)
    {
        try
        {
            a();
            return false;
        }
        catch
        {
            return true;
        }
    }

    static string Rel(string tag, string more = "", bool files = true)
    {
        string v = tag.TrimStart('v');
        return "{\"tag_name\":\""
            + tag
            + "\",\"published_at\":\"2027-01-02T03:04:05Z\",\"body\":\"notes\""
            + more
            + ",\"assets\":["
            + (
                files
                    ? "{\"name\":\"Chilli-"
                        + v
                        + "-Setup.exe\"},{\"name\":\"Chilli-"
                        + v
                        + "-mac-arm64.zip\"},{\"name\":\"SHA256SUMS.txt\"}"
                    : ""
            )
            + "]}";
    }

    public static void Run(Action<string, Func<bool>> T)
    {
        T(
            "update: only plain version numbers",
            () =>
                UpdateCore.IsVersion("1.6.0")
                && new[] { "1.6", "v1.6.0", "1.6.0-beta", "1.6.0/..", "1.6.0\n", "01.2.3", "", null, "1.6.0 " }.All(v =>
                    !UpdateCore.IsVersion(v)
                )
        );
        T(
            "update: 1.10.0 is newer than 1.9.9",
            () =>
                UpdateCore.Newer("1.10.0", "1.9.9")
                && !UpdateCore.Newer("1.9.9", "1.10.0")
                && !UpdateCore.Newer("1.6.0", "1.6.0")
                && !UpdateCore.Newer("x", "1.0.0")
        );
        T(
            "update: newest first; drafts, tests, doubles and odd names left out",
            () =>
                UpdateCore
                    .Parse(
                        "["
                            + string.Join(
                                ",",
                                Rel("v1.6.0"),
                                Rel("v1.10.0"),
                                Rel("v9.0.0", ",\"draft\":true"),
                                Rel("v9.0.1", ",\"prerelease\":true"),
                                Rel("v1.6.0"),
                                Rel("nightly"),
                                Rel("v2.0.0/../x"),
                                "5",
                                "null"
                            )
                            + "]"
                    )
                    .Select(r => r.version)
                    .SequenceEqual(new[] { "1.10.0", "1.6.0" })
        );
        T(
            "update: installable only with this system's file and checksums",
            () =>
                UpdateCore
                    .Parse("[" + Rel("v1.6.0") + "," + Rel("v1.5.9", "", false) + "]")
                    .Select(r => r.setup)
                    .SequenceEqual(new[] { true, false })
        );
        T(
            "update: each system installs its own file",
            () =>
                UpdateCore.MacName("1.6.0") == "Chilli-1.6.0-mac-arm64.zip"
                && UpdateCore.FileName("1.6.0") == (OperatingSystem.IsMacOS() ? UpdateCore.MacName("1.6.0") : "Chilli-1.6.0-Setup.exe")
                && !UpdateCore
                    .Parse(
                        "["
                            + Rel("v1.6.0")
                                .Replace(
                                    OperatingSystem.IsMacOS() ? "-mac-arm64.zip" : "-Setup.exe",
                                    OperatingSystem.IsMacOS() ? "-mac-x64.zip" : "-Setup.msi"
                                )
                            + "]"
                    )[0]
                    .setup
        );
        T(
            "update: date and long notes are cut",
            () =>
            {
                var r = UpdateCore.Parse("[" + Rel("v1.6.0").Replace("\"notes\"", "\"" + new string('a', 9000) + "\"") + "]")[0];
                return r.date == "2027-01-02" && r.notes.Length < 6010;
            }
        );
        T(
            "update: the table of downloads is left out of the notes",
            () =>
            {
                string Notes(string body) => UpdateCore.Parse("[" + Rel("v1.6.0").Replace("notes", body) + "]")[0].notes;
                return Notes("<!-- downloads -->\\r\\n| a | b |\\r\\n<!-- /downloads -->\\r\\n\\r\\n- new") == "- new"
                    && Notes("- new\\n<!-- downloads -->\\nx\\n<!-- /downloads -->") == "- new\\n".Replace("\\n", "\n")
                    && Notes("<!-- downloads -->\\n- kept without an end") == "<!-- downloads -->\n- kept without an end";
            }
        );
        T(
            "update: the same files under fixed names count, and are never the one installed",
            () =>
            {
                string[] fixedNames = { "Chilli-Windows-Setup.exe", "Chilli-Windows-portable.zip", "Chilli-Mac.zip" };
                string more = string.Join("", fixedNames.Select(n => "{\"name\":\"" + n + "\",\"download_count\":3},"));
                var with = UpdateCore.Parse("[" + Rel("v1.6.0").Replace("[{", "[" + more + "{") + "]")[0];
                var only = UpdateCore.Parse("[" + Rel("v1.6.0", "", false).Replace("[]", "[" + more.TrimEnd(',') + "]") + "]")[0];
                string sum = new string('b', 64),
                    sums =
                        string.Join("", fixedNames.Select(n => new string('a', 64) + "  " + n + "\n"))
                        + sum
                        + "  "
                        + UpdateCore.FileName("1.6.0")
                        + "\n";
                return with.downloads == 9
                    && with.setup
                    && !only.setup
                    && UpdateCore.SumFor(sums, UpdateCore.FileName("1.6.0")) == sum
                    && UpdateCore.FileUrl("1.6.0", UpdateCore.FileName("1.6.0")).Contains("-1.6.0-");
            }
        );
        T(
            "update: downloads are added up without the checksum file",
            () =>
                UpdateCore
                    .Parse(
                        "["
                            + Rel("v1.6.0")
                                .Replace("-Setup.exe\"", "-Setup.exe\",\"download_count\":7")
                                .Replace("SUMS.txt\"", "SUMS.txt\",\"download_count\":99")
                                .Replace("[{", "[{\"name\":\"a.zip\",\"download_count\":5},{")
                            + "]"
                    )[0]
                    .downloads == 12
        );
        T("update: an error answer is not an empty list", () => Throws(() => UpdateCore.Parse("{\"message\":\"rate limit\"}")));
        T(
            "update: address only from the version",
            () =>
                UpdateCore.FileUrl("1.6.0", UpdateCore.SetupName("1.6.0"))
                    == "https://github.com/AbishekMahi/chilli-terminal/releases/download/v1.6.0/Chilli-1.6.0-Setup.exe"
                && Throws(() => UpdateCore.FileUrl("../1", "x"))
        );
        string h = new string('a', 64);
        T(
            "update: checksum of exactly this file",
            () =>
                UpdateCore.SumFor("bad\n" + h.ToUpperInvariant() + "  Chilli-1.6.0-Setup.exe\r\n", "Chilli-1.6.0-Setup.exe") == h
                && UpdateCore.SumFor(h + "  xChilli-1.6.0-Setup.exe\n", "Chilli-1.6.0-Setup.exe") == null
                && UpdateCore.SumFor(null, "x") == null
        );
        T(
            "update: a wrong file is refused and deleted, the right one is held",
            () =>
            {
                string f = Path.GetTempFileName();
                File.WriteAllText(f, "abc");
                string good = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
                using (UpdateCore.OpenChecked(f, good))
                    if (OperatingSystem.IsWindows() && !Throws(() => File.WriteAllText(f, "x")))
                        return false;
                return Throws(() => UpdateCore.OpenChecked(f, h)) && !File.Exists(f);
            }
        );
        T(
            "update: a download stops at its limit",
            () =>
                Throws(
                    () =>
                        UpdateCore
                            .Copy(new MemoryStream(new byte[200000]), new MemoryStream(), 100000, null, CancellationToken.None)
                            .GetAwaiter()
                            .GetResult()
                )
        );
    }
}
