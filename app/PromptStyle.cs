using System;
using System.IO;
using System.Text.RegularExpressions;

// The prompt styles of shells that Chilli starts (setting "prompt.style"). zsh and bash: app-mac/shell/prompt.*,
// PowerShell: below. A style is put only over the system's own prompt, starts no program and edits no file of the user.
// The last sign of every style follows a non-breaking space, which is how UiFence.cs knows an empty one.
static class PromptStyle
{
    public const string Off = "off";
    public const string Default = "arrows"; // nothing was chosen
    public const string Variable = "CHILLI_PROMPT";

    // anything else is off
    public static string Of(string value) => value is "clean" or "arrows" or "twolines" or "blocks" ? value : Off;

    // What was chosen in Settings. The page keeps that choice over config.json, and the session host cannot ask the page.
    internal static string FileName = Path.Combine(Profile.RoamingDir, "prompt-style");

    public static void Save(string value)
    {
        try
        {
            if (Of(value) == Off && value != Off)
                File.Delete(FileName); // back to config.json
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllText(FileName, value);
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // the style of new shells stays as it was
        }
    }

    public static string Chosen(string fromConfig)
    {
        string saved = null;
        try
        {
            var f = new FileInfo(FileName);
            if (f.Exists && f.Length <= 16)
                saved = File.ReadAllText(FileName).Trim();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // config.json counts
        }
        string style = saved ?? fromConfig;
        return string.IsNullOrEmpty(style) ? Default : Of(style);
    }

    // To be added after WinShell.PromptHook; "" when off. file = the script below as a file (ScriptFile): the command line of a
    // Windows shell has a limit, and a session of an agent needs the room for its own parts.
    public static string PowerShell(string style, string file = null)
    {
        if (Of(style) == Off)
            return "";
        return "; $global:__chilliStyle='"
            + Of(style)
            + "'; "
            + (
                string.IsNullOrEmpty(file)
                    ? Script
                    : "try { . ([scriptblock]::Create([IO.File]::ReadAllText('"
                        + Regex.Replace(file, "['\u2018\u2019\u201a\u201b]", "$0$0")
                        + "'))) } catch {}"
            );
    }

    // the script in Chilli's own data folder, written when it is missing or of another version; "" = not possible, use the text
    public static string ScriptFile(string folder)
    {
        string file = Path.Combine(folder, "prompt-style.ps1.txt");
        try
        {
            if (!File.Exists(file) || File.ReadAllText(file) != Script)
                File.WriteAllText(file, Script);
            return file;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return "";
        }
    }

    // $global:__orig is the prompt that the hook wraps. Only PowerShell's own is replaced: its text is compared without comment lines.
    // Names of folders and branches are only ever data of a string; nothing is run with them, and no program is started.
    const string Script = """
$d=(([string]$global:__orig -split "`n" | Where-Object { $_.Trim() -and $_.Trim()[0] -ne '#' }) -join '').Trim().TrimEnd(';')
if ($ExecutionContext.SessionState.LanguageMode -eq 'FullLanguage' -and $d -ceq '"PS $($executionContext.SessionState.Path.CurrentLocation)$(''>'' * ($nestedPromptLevel + 1)) "') {
if ($global:__chilliStyle -in 'twolines','blocks') { try { Set-PSReadLineOption -ExtraPromptLineCount 1 } catch {} }
function global:prompt {
$ok=$?; $last=$global:LASTEXITCODE
$e=[char]27; $nb=[char]0xa0; $style=$global:__chilliStyle
$clean={ param($s) ([string]$s -replace '[\p{Cc}\p{Cf}\u2028\u2029]','').Replace($nb,[char]32) }
$short={ param($s,$max) if ($s.Length -le $max) { $s } else { [string][char]0x2026 + $s.Substring($s.Length-$max+1) } }
$read={ param($f,$n) try { if ([IO.File]::GetAttributes($f) -band [IO.FileAttributes]::ReparsePoint) { return '' }; $h=[IO.File]::Open($f,'Open','Read','ReadWrite'); try { $b=New-Object byte[] $n; $k=$h.Read($b,0,$n); [Text.Encoding]::UTF8.GetString($b,0,$k) } finally { $h.Dispose() } } catch { '' } }
$at=$PWD.ProviderPath; $branch=''; $node=''
$local=$PWD.Provider.Name -eq 'FileSystem' -and $at -match '^[A-Za-z]:'
if ($local) { try {
$up=$at
for ($i=0; $i -lt 40 -and $up; $i++) {
$g=[IO.Path]::Combine($up,'.git')
if ([IO.File]::Exists($g)) {
if ((& $read $g 1024) -notmatch '^gitdir: ([^\r\n]+)') { break }
$to=$Matches[1]; if ($to -match '^[\\/]{2}|\?') { break }
# only a folder on a drive: a path to another computer would send your Windows sign-in there
$g=[IO.Path]::GetFullPath([IO.Path]::Combine($up,$to)); if ($g -notmatch '^[A-Za-z]:\\') { break }
}
if ([IO.Directory]::Exists($g)) {
$head=((& $read ([IO.Path]::Combine($g,'HEAD')) 300) -split "[`r`n]")[0]
if ($head -cmatch '^ref: refs/heads/(.+)$') { $branch=& $clean $Matches[1] } elseif ($head -cmatch '^[0-9a-f]{40}') { $branch=$head.Substring(0,7) }
break
}
$up=[IO.Path]::GetDirectoryName($up)
}
if ($style -in 'twolines','blocks' -and [IO.File]::Exists([IO.Path]::Combine($at,'package.json'))) {
foreach ($n in '.nvmrc','.node-version') { if (-not $node) { $node=((& $read ([IO.Path]::Combine($at,$n)) 64) -split "[`r`n]")[0] } }
if (-not $node -and (& $read ([IO.Path]::Combine($at,'package.json')) 65536) -match '"engines"\s*:\s*\{[^{}]*?"node"\s*:\s*"([^"\\]{1,30})"') { $node=$Matches[1] }
$node=($node -replace '[^0-9a-zA-Z.<>=~^*| -]','') -replace '^v',''
if ($node.Length -gt 16) { $node=$node.Substring(0,16) }
}
} catch {} }
$cols=80; try { if ($Host.UI.RawUI.WindowSize.Width -gt 0) { $cols=$Host.UI.RawUI.WindowSize.Width } } catch {}
$dir=$at; if ($HOME -and ($at -eq $HOME -or $at.StartsWith($HOME+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase))) { $dir='~'+$at.Substring($HOME.Length) }
$dir=& $clean $dir
if ($style -eq 'blocks' -and $cols -lt 44) { $branch='' }
if ($branch) { $branch=& $short $branch ([Math]::Min(32,[Math]::Max(8,[int][Math]::Floor($(if ($cols -ge 56) { $cols*2/5 } else { $cols/4 }))))) }
$used=4; if ($branch) { $used+=$branch.Length+5 }; if ($style -eq 'arrows') { $used+=8; if ($cols -ge 60) { $used+=16 } else { $used+=1 } } elseif ($style -eq 'blocks') { $used+=19+"$last".Length } elseif ($style -eq 'clean' -and $cols -ge 60) { $used+=20 }
$dir=& $short $dir ([Math]::Min(48,[Math]::Max(6,$cols-$used)))
$c={ param($n) "$e[$($n)m" }
$off=& $c 0; $blue=& $c 34; $pink=& $c 35; $green=& $c 32; $red=& $c 31; $dim=& $c 90
$state=$green; $mark=[string][char]0x2713
if (-not $ok) { $state=$red; $mark=[string][char]0x2717; if ($last) { $mark+=" $last" } }
$br=[string][char]0xe0a0
$out="$e]9;9;$at$([char]7)"
if ($style -eq 'clean') {
$out+="$(& $c 1)$blue$dir$off"; if ($branch) { $out+=" $pink($branch)$off" }
$out+="$nb$state$([char]0x203a)$off "
} elseif ($style -eq 'arrows') {
$a=[string][char]0xe0b0; $rev=& $c 7; $plain=& $c 27; $nobg=& $c 49
$next=& $c 42; if (-not $ok) { $next=& $c 41 }
$out+="$dim$rev $([char]0xf17a) $plain$(& $c 44)$a$nobg$blue$rev $dir $plain"
if ($branch) { $out+="$blue$(& $c 45)$a$nobg$pink$rev $br $branch $plain$pink$next$a" } else { $out+="$blue$next$a" }
$out+="$nobg$state$rev $mark$nb$plain$a$off "
} else {
$clock=Get-Date -Format 'HH:mm'
$left=3+$dir.Length; if ($branch) { $left+=$branch.Length+4 }
$time=7; $right=$mark.Length+7; if ($style -eq 'blocks') { $time=10; $right+=9; $left+=9; if ($branch) { $left+=1 } }; if ($node) { $right+=$node.Length+8 }
if ($cols-$left-$right-1 -lt 2) { $clock=''; $right-=$time }
if ($cols-$left-$right-1 -lt 2 -and $node) { $right-=$node.Length+8; $node='' }
$gap=' ' * [Math]::Max(1,$cols-$left-$right-1)
if ($style -eq 'blocks') {
$a=[string][char]0xe0b0; $l=[string][char]0xe0b2; $rev=& $c 7; $plain=& $c 27; $nobg=& $c 49; $white=& $c 37
$res=$dim; $under=& $c 100; if (-not $ok) { $res=$red; $under=& $c 41 }
$out+="$dim$([char]0x256d)$([char]0x2500)$white$([char]0xe0b6)$rev $([char]0xf17a) $plain$(& $c 44)$a$nobg$blue$rev $([char]0xf07c) $dir $plain"
if ($branch) { $out+="$(& $c 43)$a$nobg$(& $c 33)$rev $br $branch $plain" }
$out+="$a$off$gap"
if ($node) { $out+="$green$l$rev node $node $plain$(& $c 42)" }
$out+="$res$l$nobg$rev $mark $plain"
if ($clock) { $out+="$under$white$l$nobg$rev $clock $([char]0xf017) $plain" }
$out+="$([char]0xe0b4)$dim$([char]0x2500)$([char]0x256e)$off"
} else {
$out+="$dim$([char]0x256d)$([char]0x2500)$off $(& $c 1)$blue$dir$off"; if ($branch) { $out+="  $pink$br $branch$off" }
$out+=$gap
if ($node) { $out+="$($green)node $node$off   " }
$out+="$state$mark$off"; if ($clock) { $out+="  $dim$clock$off" }
}
$out+="`n$dim$([char]0x2570)$([char]0x2500)$off$nb$state$([char]0x276f)$off "
}
$out
}
}
""";
}
