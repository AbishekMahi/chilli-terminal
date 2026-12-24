using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Files that decide which commands run on this computer: package lists, build and test settings, scripts, hooks,
// editor tasks. A watcher never says yes to a change of such a file. Only names are compared, without case; the
// caller gives the full, resolved path.
// This stops accidents and simple tricks. Ordinary source code still runs during tests: this is not a sandbox.
static class RunFiles
{
    const int MatchMs = 200;

    static Regex Rx(string s)
    {
        return new Regex("^(" + s + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(MatchMs));
    }

    // A folder anywhere in the path.
    static readonly Regex Dir = Rx(
        @"\.git.*|\.husky|\.?git-?hooks|\.?hooks|\.circleci|\.buildkite|\.azure-pipelines|\.drone|\.woodpecker|\.teamcity|\.jenkins|\.?ci|\.claude.*|\.codex|\.gemini|\.cursor|\.windsurf|\.vscode.*|\.idea|\.vs|\.zed|\.fleet|\.devcontainer|\.?scripts?|node_modules|\.yarn|\.pnpm.*|\.cargo|\.mvn|\.gradle|\.config|\.venv|venv|site-packages|\.direnv|\.bundle|_?pytest|pluggy|iniconfig"
    );
    static readonly Regex[] Files =
    {
        // JavaScript: packages, locks, every *.config.* and dot-rc file, the test and bundler families, tsconfig (plugins)
        Rx(
            @"package(-lock)?\.json5?|package\.ya?ml|npm-shrinkwrap\.json|yarn\.lock|pnpm-lock\.ya?ml|pnpm-workspace\.ya?ml|bun\.lockb?|bunfig\.toml|deno\.(jsonc?|lock)|import_map\.json|lerna\.json|nx\.json|project\.json|workspace\.json|turbo\.jsonc?|rush\.json|\.pnpmfile\..*|\.pnp\..*|angular\.json|nest-cli\.json|nodemon\.json|electron-builder\..*|(pre|post)?(build|bundle|make|install|release|deploy|prepare)\.([cm]?[jt]s|py)|binding\.gyp|.*\.gypi?"
        ),
        Rx(
            @".*\.(config|conf|workspace|setup|preset)\.[^.]+|.*\.config|\.[\w-]+rc(\..*)?|[tj]sconfig.*|(vite|vitest|jest|webpack|rollup|babel|karma|playwright|cypress|mocha|ava|tap|esbuild|tsup|gulpfile|gruntfile|jakefile|metro|next|nuxt|eslint|prettier|postcss|tailwind|stylelint|commitlint|lint-staged)([.\-_].*)?|(test|tests|jest|vitest|global)[.\-_]?(setup|teardown|env|environment)s?([.\-_].*)?|setup[.\-_]?(tests?|files?)([.\-_].*)?|wallaby.*"
        ),
        // make and friends, Java, Ruby, PHP, C++
        Rx(
            @"(gnu|bsd)?makefile.*|.*\.(mk|mak|make|inc|cmake|ninja|gradle|kts|gemspec|podspec|bzl|bazel|sbt)|cmakelists\.txt|cmake.*presets\.json|configure.*|meson.*\.(build|txt)|(\.)?justfile|.*\.just|taskfile.*|rakefile|.*\.rake|gemfile.*|gems\.(rb|locked)|vagrantfile|gradlew|gradle.*\.(properties|toml)|mvnw|.*pom.*\.xml|build\.xml|ivy\.xml|composer\.(json|lock)|phpunit\.xml.*|build|workspace|sconstruct|sconscript|wscript|earthfile|tiltfile|mix\.(exs|lock)|dune.*|package\.swift|pubspec\..*|build\.zig.*"
        ),
        // .NET
        Rx(
            @".*\.[\w-]*proj(\.user)?|.*\.projitems|xunit\.runner\.json|.*\.(props|targets|tasks|sln|slnx|slnf|rsp|ruleset|runsettings|testsettings|nuspec|nuget|tt|t4|pubxml.*|user)|nuget.*\.config|global\.json|directory\..*|dotnet-tools\.json|packages(\.lock)?\.(json|config)|launchsettings\.json|\.globalconfig|\.editorconfig"
        ),
        // Python
        Rx(
            @"conftest\.py|(_?pytest|pluggy|iniconfig|py)\.py|\.?pytest\.(ini|toml)|tox\.(ini|toml)|setup\.(py|cfg)|py(project|lock).*\.toml|noxfile\.py|dodo\.py|fabfile\.py|tasks\.py|pavement\.py|.*requirements.*\.(txt|in)|.*constraints.*\.txt|pipfile.*|(poetry|uv|pdm|pixi)\.(lock|toml)|environment\.ya?ml|(site|user)customize\.py|.*\.pth|mypy\.ini|hatch.*\.(toml|py)|meson\.py|pyvenv\.cfg"
        ),
        // Rust, Go
        Rx(
            @"build\.rs|cargo\.(toml|lock)|rust-toolchain.*|\.?clippy\.toml|\.?rustfmt\.toml|go\.(mod|sum|work|work\.sum)|\.golangci.*|magefile.*"
        ),
        // scripts and programs
        Rx(
            @".*\.(ps1|psm1|psd1|ps1xml|cmd|bat|btm|sh|bash|zsh|fish|ksh|csh|command|vbs|vbe|vb|wsf|wsh|jse|hta|reg|inf|lnk|url|scf|exe|com|dll|ocx|sys|scr|msi|msp|msix|appx|cpl|jar|node|pyd|so|dylib|pyc|pif|ahk|awk|sed)|\.?(bash|zsh|sh|k|c)?(rc|profile|env|login|logout|aliases)|\.bash_.*|.*profile\.ps1|\.envrc|\.tool-versions|mise.*\.toml|\.mise.*|autorun\.inf|desktop\.ini"
        ),
        // git, hooks, CI, containers, agents, editors, secrets
        Rx(
            @"\.git.*|lefthook.*|\.lefthook.*|\.pre-commit.*|\.lintstaged.*|\.overcommit.*|jenkinsfile.*|\.?(gitlab-ci|travis|appveyor|drone|cirrus|woodpecker|azure-pipelines.*|bitbucket-pipelines|circle|codeship.*|buildspec.*|cloudbuild.*).*\.ya?ml|(docker|container)file.*|.*\.(docker|container)file|(docker-)?compose.*\.ya?ml|procfile.*|skaffold.*|fly\.toml|vercel\.json|netlify\.toml|wrangler\..*"
        ),
        Rx(
            @"\.?mcp.*\.json|\.claude.*|claude.*\.md|agents?.*\.md|gemini\.md|.*\.code-workspace|.*settings.*\.json|tasks\.json|launch\.json|.*\.env(\..*)?|\.env.*"
        ),
    };

    public static bool Plain(string module)
    {
        return Regex.IsMatch(module ?? "", @"^[A-Za-z_]\w{0,40}\z");
    }

    // Any part of the path, also when Windows would drop dots or blanks at the end of a name, or a stream is named.
    public static bool Decides(string path)
    {
        if (string.IsNullOrEmpty(path))
            return true;
        try
        {
            var parts = path.Normalize(NormalizationForm.FormKC)
                .Replace('/', '\\')
                .Split('\\')
                .Select(x =>
                {
                    int k = x.IndexOf(':');
                    return (k > 1 ? x.Substring(0, k) : x).TrimEnd('.', ' ').TrimStart(' ');
                })
                .Where(x => x.Length > 0)
                .ToList();
            if (parts.Count == 0)
                // "." and ".." name no file
                return false;
            if (parts.Any(x => Dir.IsMatch(x)))
                return true;
            string f = parts[parts.Count - 1];
            return Files.Any(r => r.IsMatch(f));
        }
        catch
        {
            return true;
        }
    }
}
