using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

// Files that decide what runs (app\RunFiles.cs), the stricter trusted level, the never list, the state of a work folder
static class RunFilesTests
{
    public static void Run(Action<string, Func<bool>> T)
    {
        string root = Path.Combine(Path.GetTempPath(), "chilli-runf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "src"));
        try
        {
            string P(string x) => Path.Combine(root, x);
            foreach (
                var f in (
                    "package.json package-lock.json yarn.lock pnpm-lock.yaml bun.lockb .npmrc .yarnrc.yml .pnpmfile.cjs Makefile GNUmakefile rules.mk CMakeLists.txt a.csproj a.vcxproj a.csproj.user Directory.Build.props x.targets a.sln a.slnx nuget.config global.json "
                    + "vite.config.js vite.config.mts jest.config.ts jest.setup.js vitest.workspace.ts webpack.config.js webpack.prod.js tsconfig.json tsconfig.build.json babel.config.json .babelrc .eslintrc.cjs .mocharc.yml setupTests.ts pytest.ini conftest.py tox.ini setup.py setup.cfg pyproject.toml requirements-dev.txt build.rs Cargo.toml go.mod "
                    + "a.ps1 a.cmd a.bat a.sh a.psm1 a.exe a.dll scripts\\x.js tools\\scripts\\deep\\x.py SCRIPTS\\x.txt .git\\config .gitattributes .gitmodules .gitignore .github\\workflows\\x.yml .github\\x .husky\\pre-commit .githooks\\x .gitlab-ci.yml .circleci\\config.yml ci\\x.yml Jenkinsfile azure-pipelines.yml "
                    + ".claude\\x.md CLAUDE.md .mcp.json .env .env.local prod.env .vscode\\tasks.json .idea\\x.xml node_modules\\x\\index.js Dockerfile docker-compose.yml lefthook.yml .pre-commit-config.yaml .pnp.cjs .pnp.loader.mjs angular.json nodemon.json rules.make a.projitems a.shproj .rustfmt.toml pytest.py pytest\\__init__.py build.mjs"
                ).Split(' ')
            )
                T(
                    "decides what runs: " + f,
                    () => RunFiles.Decides(P(f)) && RunFiles.Decides(P(f).ToUpperInvariant()) && RunFiles.Decides(P(f).Replace('\\', '/'))
                );
            foreach (
                var f in "src\\a.ts src\\app.js lib\\util.py Program.cs main.rs main.go README.md docs\\notes.txt index.html style.css data.json src\\config.ts test\\a.test.js tests\\test_a.py".Split(
                    ' '
                )
            )
                T("ordinary file: " + f, () => !RunFiles.Decides(P(f)));
            T(
                "odd forms of the name",
                () =>
                    new[]
                    {
                        "package.json.",
                        "package.json ",
                        "package.json::$DATA",
                        "a.ps1:x",
                        "scripts.\\x.js",
                        "\uff50ackage.json",
                        "",
                    }.All(f => RunFiles.Decides(f.Length == 0 ? "" : root + "\\" + f))
            );

            WatchPolicy.Result C(string level, string cmd, string cwd = null, string tool = "Bash command") =>
                WatchPolicy.Classify(tool, "Do you want to proceed?", new[] { cmd }, cwd ?? root, new[] { root }, null, level);
            bool Yes(string level, string cmd, string tool = "Bash command") => C(level, cmd, null, tool).Decision == WatchPolicy.D.Allow;
            WatchPolicy.Result E(string level, string path, string name) =>
                WatchPolicy.Classify(
                    "Edit file",
                    "Do you want to make this edit to " + name + "?",
                    new[] { path },
                    root,
                    new[] { root },
                    null,
                    level
                );
            T(
                "edit through odd path forms: never yes",
                () =>
                    new[]
                    {
                        "src\\..\\package.json",
                        "src/../package.json",
                        ".\\package.json",
                        "SRC\\..\\PACKAGE.JSON",
                        "package.json.",
                        "package.json::$DATA",
                        "PACKAG~1.JSO",
                        "\\\\?\\" + root + "\\package.json",
                        "\\\\localhost\\C$\\package.json",
                        "scripts/../src/run.sh",
                    }.All(p =>
                        new[] { "safe", "trusted", "unattended" }.All(l =>
                            E(l, p.StartsWith("\\\\") ? p : root + "\\" + p, Path.GetFileName(p.Replace('/', '\\'))).Decision
                            != WatchPolicy.D.Allow
                        )
                    )
            );
            T(
                "edit of source: still yes",
                () => new[] { "safe", "trusted", "unattended" }.All(l => E(l, P("src\\a.ts"), "a.ts").Decision == WatchPolicy.D.Allow)
            );

            foreach (
                var c in new[]
                {
                    "echo x > package.json",
                    "echo x >> src/../Makefile",
                    "cp a.txt package.json",
                    "mv a.txt vite.config.js",
                    "tee conftest.py",
                    "sed -i s/a/b/ package.json",
                    "cat a.txt > run.sh",
                    "printf x > .husky/pre-commit",
                    "bash -c 'echo x > package.json'",
                    "git config core.hooksPath x",
                    "git -c core.hooksPath=x commit -m a",
                    "git apply a.patch",
                    "patch -p1",
                    "npm pkg set scripts.test=x",
                    "npm init -y",
                    "npm --prefix ../x test",
                    "make -C../x test",
                    "cd $HOME && npm test",
                    "cd src && cd ../.. && npm test",
                    "pushd / && npm test",
                    "env git config core.hooksPath x",
                    "FOO=1 npm pkg set a=b",
                    "command git apply p",
                    "bash -c 'npm pkg set scripts.test=x'",
                    "sed -i s/a/b/ *.json",
                    "cp a package.jso?",
                    "cp a package$x.json",
                    "cp -r tmp/. .",
                    "git checkout other",
                    "git merge x",
                    "git pull",
                    "git stash pop",
                    "tar -xf x.tar",
                    "unzip x.zip",
                    "npm install x",
                    "npm version 2",
                    "cargo add x",
                    "go get x",
                    "curl -opackage.json http://x.test/a",
                    "make -kC sub test",
                    "sh -x run",
                    "python -c pass",
                    "perl -pi -e s/a/b/ x",
                }
            )
                T("trusted: not by itself: " + c, () => !Yes("trusted", c) && !Yes("safe", c) && !Yes("unattended", c));
            T(
                "trusted: PowerShell writes to such a file: no",
                () =>
                    new[]
                    {
                        "cmd /c copy new.json package.json",
                        "pwsh -c Set-Content package.json x",
                        "Set-Content package.json x",
                        "Copy-Item a.txt build.ps1",
                        "Set-Content -Path:package.json x",
                    }.All(c => !Yes("trusted", c, "PowerShell command"))
            );
            foreach (
                var c in new[]
                {
                    "npm test",
                    "npm run build",
                    "dotnet test",
                    "node tools.js",
                    "git add package.json",
                    "cat package.json",
                    "cd src && npm test",
                    "echo x > notes.txt",
                    "npm install",
                }
            )
                T(
                    "trusted: still yes: " + c,
                    () =>
                    {
                        File.WriteAllText(P("package.json"), "{}");
                        return Yes("trusted", c);
                    }
                );
            foreach (
                var c in new[]
                {
                    "git push",
                    "npm publish",
                    "wrangler deploy",
                    "curl -d @a.txt http://x.test",
                    "npx vercel --prod",
                    "gh release create v1",
                    "docker push x",
                }
            )
            foreach (
                var f in new[]
                {
                    "npm test && {0}",
                    "{0} && npm test",
                    "npm test; {0}",
                    "npm test | {0}",
                    "npm test || {0}",
                    "(npm test; {0})",
                    "npm test $({0})",
                    "npm test & {0}",
                    "bash -c '{0}' && npm test",
                }
            )
                T(
                    "never list beside a test: " + string.Format(f, c),
                    () => new[] { "safe", "trusted", "unattended" }.All(l => C(l, string.Format(f, c)).Decision == WatchPolicy.D.Deny)
                );
            T(
                "project code only when the session sits inside the folders",
                () =>
                    new[]
                    {
                        "npm test",
                        "dotnet build",
                        "pytest",
                        "make test",
                        "cargo test",
                        "go test ./...",
                        "node --test",
                        "node x.js",
                    }.All(c =>
                        new[] { "safe", "trusted", "unattended" }.All(l =>
                            C(l, c, Path.GetDirectoryName(root)).Decision != WatchPolicy.D.Allow
                            && C(l, c, "").Decision != WatchPolicy.D.Allow
                            && C(l, c, root + "-other").Decision != WatchPolicy.D.Allow
                        )
                    )
            );
            T(
                "runs project code: tests, builds, commit; not reads",
                () =>
                    new[] { "npm test", "npx eslint src", "git commit -m x", "pytest" }.All(c =>
                        WatchPolicy.RunsCode("Bash command", new[] { c })
                    )
                    && new[] { "git status", "cat a.txt", "rg x src", "git add a.txt" }.All(c =>
                        !WatchPolicy.RunsCode("Bash command", new[] { c })
                    )
            );

            // The state of a work folder (real git, temp folder)
            string repo = P("repo");
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            void Git(params string[] a)
            {
                var psi = new ProcessStartInfo("git")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (
                    var x in new[]
                    {
                        "-C",
                        repo,
                        "-c",
                        "user.name=T",
                        "-c",
                        "user.email=t@example.invalid",
                        "-c",
                        "core.autocrlf=false",
                    }.Concat(a)
                )
                    psi.ArgumentList.Add(x);
                using (var p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.WaitForExit();
                }
            }
            string Pr(string d = null) => WorkTree.Print(d ?? repo, _ => true, out _);
            T(
                "work folder: git not allowed by the user = unknown, so the user is asked",
                () => WorkTree.Print(repo, null, out _) == null && WorkTree.Print(repo, _ => false, out _) == null
            );
            void W(string f, string t) => File.WriteAllText(Path.Combine(repo, f), t);
            Git("init", "-q");
            W("src\\a.js", "one");
            W(".gitignore", "out/\n");
            Git("add", "-A");
            Git("commit", "-qm", "a");
            string p0 = Pr();
            T(
                "work folder: same code = same text, also from a folder below",
                () => p0 != null && Pr() == p0 && Pr(Path.Combine(repo, "src")) == p0
            );
            T(
                "work folder: a changed, a new and a removed file are seen; putting it back is the same again",
                () =>
                {
                    var at = File.GetLastWriteTimeUtc(Path.Combine(repo, "src\\a.js"));
                    W("src\\a.js", "two");
                    File.SetLastWriteTimeUtc(Path.Combine(repo, "src\\a.js"), at.AddSeconds(5));
                    string a = Pr();
                    W("src\\a.js", "six");
                    string b = Pr();
                    W("src\\a.js", "one");
                    string c = Pr();
                    W("new.js", "x");
                    string d = Pr();
                    W("new.js", "y");
                    string e = Pr();
                    File.Delete(Path.Combine(repo, "new.js"));
                    File.Delete(Path.Combine(repo, "src\\a.js"));
                    string f = Pr();
                    W("src\\a.js", "one");
                    return new[] { p0, a, b, d, e, f }.Distinct().Count() == 6 && c == p0 && Pr() == p0;
                }
            );
            T(
                "work folder: a commit of other code is seen",
                () =>
                {
                    W("src\\a.js", "three");
                    Git("commit", "-qam", "b");
                    return Pr() != null && Pr() != p0;
                }
            );
            T(
                "work folder: a repo recorded inside it is not opened, its program does not run",
                () =>
                {
                    string sub = Path.Combine(repo, "vendor"),
                        mark = P("ran.txt");
                    Directory.CreateDirectory(sub);
                    File.WriteAllText(Path.Combine(sub, "f.txt"), "a\n");
                    void Sub(params string[] a) => Git(new[] { "-C", "vendor" }.Concat(a).ToArray());
                    Sub("init", "-q");
                    File.WriteAllText(Path.Combine(sub, ".gitattributes"), "* filter=p\n");
                    Sub("add", "-A");
                    Sub("commit", "-qm", "s");
                    Git("add", "vendor");
                    Git("commit", "-qm", "link");
                    Sub("config", "filter.p.clean", "sh -c 'echo x > \"" + mark.Replace('\\', '/') + "\"; cat'");
                    File.WriteAllText(Path.Combine(sub, "f.txt"), "b\n");
                    bool none = Pr() == null && !File.Exists(mark);
                    Git("status");
                    bool real = File.Exists(mark); // the same folder does run it when git is asked plainly: the test is worth something
                    Git("rm", "-q", "--cached", "vendor");
                    Git("commit", "-qm", "unlink");
                    foreach (var f in Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories))
                        File.SetAttributes(f, FileAttributes.Normal);
                    Directory.Delete(sub, true);
                    if (!real)
                        throw new Exception("the filter did not run in plain git");
                    return none && Pr() != null;
                }
            );
            T(
                "work folder: no repo, an ignored folder, a repo inside, submodules = unknown",
                () =>
                {
                    Directory.CreateDirectory(Path.Combine(repo, "out"));
                    if (Pr(P("src")) != null)
                        throw new Exception("no repo");
                    if (Pr(Path.Combine(repo, "out")) != null)
                        throw new Exception("ignored");
                    if (Pr("\\\\srv\\x") != null || WorkTree.Print(null, null, out _) != null)
                        throw new Exception("path");
                    W(".gitmodules", "");
                    return Pr() == null;
                }
            );
        }
        finally
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(root, true);
            }
            catch { }
        }
    }
}
