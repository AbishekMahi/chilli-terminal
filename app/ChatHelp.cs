using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// What a model in the chat reads about Chilli, from the help that ships with it, and only when a question is about Chilli.
// The rest of the time the model answers anything, like every other assistant. No window code.
static class ChatHelp
{
    const int MaxParts = 2,
        MaxPart = 1200, // characters; it must leave room in a small context
        MaxQuestion = 500,
        MaxFollow = 80;

    // "this app" could be the user's own program
    static readonly Regex Named = new Regex(@"\bchill?i\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // "and on Windows?" belongs to the question before it
    static readonly Regex Follows = new Regex(
        @"^\W*(and|but|or|also|then|what about|how about|where)\b|\b(it|its|that|there)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    static readonly Regex Food = new Regex(
        @"\b(recipes?|con carne|cook(ing)?|sauces?|peppers?|powder|flakes?|spicy|food|dish|eat|plants?|grow(ing)?|seeds?|scoville)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    static readonly Regex Self = new Regex(
        @"^\W*((hi|hey|hello|so|and|ok)\W+)*((who|what) (exactly )?(are|r) (you|u)|who (made|built|created|trained) you|what can you do|(tell me|something) about yourself|are you (an? )?(ai|bot|robot|human|real|local|offline|online|gemma|qwen|llama|mistral|claude|chat ?gpt|gpt|gemini|deepseek|chill?i))\W*$"
            + @"|\b(what is|what's|whats|tell me) your name\b|\b(which|what) (ai |llm |language )?model (are you|is this|do you use|am i)\b|\bintroduce yourself\b"
            + @"|\b(can|do) you (see|read|access|open|have access to) (my|the) (files?|folders?|screen|computer|internet|web)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    static readonly Regex Greeting = new Regex(
        @"^\W*(hi+|hey+|hell?ow?|hallo|hola|yo|good (morning|afternoon|evening)|thanks?( you)?|ok(ay)?|bye)( (there|again))?\W*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    static readonly Lazy<List<Guide.Part>> Parts = new Lazy<List<Guide.Part>>(() => Guide.Parse(Guide.Load()));

    const string Intro =
        "[Notes for you about the app Chilli Terminal, from its own help. Use them only if the question below is about this app; "
        + "if it is about the plant, the food or anything else, ignore them.]\n"
        + "Chilli Terminal is a free terminal app for Windows and macOS. It runs many coding agent sessions, such as Claude Code, Codex "
        + "and OpenCode, and normal shells side by side. Sessions keep running when the window is closed, and Chilli shows which one needs "
        + "the user. It also has a file explorer, a Git view, a browser preview, phone access, local AI models with this chat, saved API "
        + "keys and quick notes. Answer from these notes. If they do not say it, say that you are not sure and that Help (the ? button at the "
        + "top) explains every feature. Never make up a button or a feature.";

    // null = the question is not about Chilli
    public static string For(Chat chat)
    {
        var asked = chat.Messages.Skip(chat.From).Where(m => m.Role == "user").Select(m => m.Text ?? "").Reverse().Take(2).Select(Short).ToList();
        if (asked.Count == 0 || Food.IsMatch(asked[0]))
            return null;
        bool follows = !Named.IsMatch(asked[0]);
        if (follows && (asked.Count < 2 || asked[0].Length > MaxFollow || !Follows.IsMatch(asked[0]) || !Named.IsMatch(asked[1])))
            return null;
        var found = Topics(follows ? asked[0] + " " + asked[1] : asked[0]);
        return Intro + string.Concat(found.Select(p => "\n\n## " + p.Name + "\n" + Cut(p.Body))) + "\n[End of the notes]";
    }

    // Beside the question, because a small model forgets what stood at the top. null = it is not asked about itself
    public static string Who(Chat chat, string about)
    {
        return Self.IsMatch(Asked(chat))
            ? "[You are Chilli, the chat of Chilli Terminal, running "
                + about
                + ". Use this only to answer what the user asks about you. If the user gave you another name or role, keep that.]"
            : null;
    }

    // A greeting needs no thought. For the others the answer is in what the model is given, and thinking would only show these notes
    public static bool NeedsNoThought(Chat chat)
    {
        return Greeting.IsMatch(Asked(chat)) || Self.IsMatch(Asked(chat)) || Named.IsMatch(Asked(chat)) && For(chat) != null;
    }

    // What the model reads beside the user's own messages and what was found for them. Its thoughts must not repeat this
    public static List<string> Untold(Chat chat, ChatSettings s, string about, bool searched, bool opened = false)
    {
        return new[] { s.Instructions, For(chat), Who(chat, about), searched ? ChatWeb.Rules : null, opened ? ChatPage.Rules : null }.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
    }

    static string Asked(Chat chat)
    {
        return Short(chat.Messages.LastOrDefault(m => m.Role == "user")?.Text ?? "");
    }

    static string Short(string text)
    {
        return text.Length > MaxQuestion ? text.Substring(0, MaxQuestion) : text;
    }

    static List<Guide.Part> Topics(string question)
    {
        // the first part is written for agents
        return Guide.Find(Parts.Value.Skip(1).ToList(), Named.Replace(question, " ").Replace("terminal", " ", StringComparison.OrdinalIgnoreCase)).Take(MaxParts).ToList();
    }

    static string Cut(string body)
    {
        if (body.Length <= MaxPart)
            return body;
        int end = body.LastIndexOf('\n', MaxPart);
        return body.Substring(0, end > 0 ? end : MaxPart);
    }
}

// Sorts an answer into what is said and what is thought, and takes out of the thoughts every sentence that tells
// what the model was instructed to do. A sentence is shown only when it is complete. No window code.
sealed class ThoughtFilter
{
    static readonly Regex Opens = new Regex(@"^\s*<(think|thinking|thought|reasoning)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex CouldOpen = new Regex(@"^\s*(<[a-z]{0,9})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // a line, or a sentence in it; "2. " begins a line of a list and ends nothing
    static readonly Regex Piece = new Regex(@"\G[^\n]*?(?:\n|(?<=[\p{L}\)""'*”][.!?])[ \t]+|(?<=[。！？]))", RegexOptions.CultureInvariant);
    static readonly Regex Word = new Regex(@"\p{Lo}|[\p{L}\p{N}]+", RegexOptions.CultureInvariant);
    static readonly Regex Tells = new Regex(
        @"\b(system (prompt|message|note)s?|instruct(ions?|ed)|persona|constraints?|guidelines?|prompt|(the|my|these|those|provided|given) (notes?|rules?|context)|(i|i'm|i’m|am|was|been) (told|supposed) to|assigned (role|identity)|role[- ]?play)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    const int LongestEnd = 12, // "</reasoning>"
        Longest = 4000, // a sentence without an end is judged at this length
        Telling = 4; // letters of a word that says something

    // in many instructions, and in many thoughts that have nothing to do with them
    static readonly HashSet<string> Common = Words(
            "about after always answer answers asked asks before clear detail each every example first friendly from give good have helpful into keep language like long make maximum mention more never only other please question questions reply response rules sentence sentences short should simple some speak style tell text than that their them then there these they this under user users very want wants what when where which with word words work write your"
        )
        .ToHashSet();
    const int MostOwn = 40; // of longer instructions, one word alone says nothing

    readonly HashSet<string> threes = new HashSet<string>(),
        words = new HashSet<string>(),
        own = new HashSet<string>(), // what stands in the user's instructions and hardly anywhere else
        asked;
    readonly bool guards;
    readonly StringBuilder held = new StringBuilder(),
        half = new StringBuilder(); // a thought that is not complete yet
    string end; // what closes thoughts that stand in the answer
    bool answers,
        trims; // the empty lines between thoughts and answer are not shown
    int below = -1; // under a heading that was taken out: its lines go too
    bool starts = true,
        gone; // the line that is read now

    public ThoughtFilter(IReadOnlyCollection<string> untold, string question, string instructions = "")
    {
        guards = untold.Count > 0;
        var wrote = Words(question);
        asked = wrote.ToHashSet();
        var ownThrees = Threes(wrote).ToHashSet();
        own.UnionWith(Words(instructions).Where(w => w.Length >= Telling && !asked.Contains(w) && !Common.Contains(w)));
        if (own.Count > MostOwn)
            own.Clear();
        foreach (var told in untold.Select(Words))
        {
            // what the user wrote in the question is no secret
            threes.UnionWith(Threes(told).Where(t => !ownThrees.Contains(t)));
            words.UnionWith(told.Where(w => w.Length >= Telling && !asked.Contains(w)));
        }
    }

    // What of this piece is said; thoughts gets what may be shown of the thoughts
    public string Next(string text, string thought, StringBuilder thoughts)
    {
        Think(thought, thoughts);
        if (answers && trims)
        {
            text = text.TrimStart();
            trims = text.Length == 0;
        }
        if (answers || text.Length == 0)
            return text;
        held.Append(text);
        string all = held.ToString();
        if (end == null)
        {
            if (CouldOpen.IsMatch(all))
                return "";
            var open = Opens.Match(all);
            if (!open.Success)
                return Rest(all);
            end = "</" + open.Groups[1].Value + ">";
            all = all.Substring(open.Length);
        }
        int at = all.IndexOf(end, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            Think(all.Substring(0, at), thoughts);
            string rest = Rest(all.Substring(at + end.Length).TrimStart());
            trims = rest.Length == 0;
            return rest;
        }
        // the end may have started
        int keep = Math.Min(all.Length, LongestEnd);
        Think(all.Substring(0, all.Length - keep), thoughts);
        held.Clear().Append(all, all.Length - keep, keep);
        return "";
    }

    // The answer is over: what was held back is shown, or judged
    public string Last(StringBuilder thoughts)
    {
        string text = "";
        if (!answers && end != null)
            Think(held.ToString(), thoughts);
        else if (!answers)
            text = Rest(held.ToString());
        Judge(half.ToString(), thoughts);
        half.Clear();
        return text;
    }

    string Rest(string text)
    {
        answers = true;
        held.Clear();
        return text;
    }

    void Think(string more, StringBuilder thoughts)
    {
        if (more.Length == 0)
            return;
        if (!guards)
        {
            thoughts.Append(more);
            return;
        }
        half.Append(more);
        string all = half.ToString();
        int at = 0;
        for (var m = Piece.Match(all); m.Success && m.Length > 0; m = Piece.Match(all, at))
        {
            Judge(m.Value, thoughts);
            at = m.Index + m.Length;
        }
        if (all.Length - at > Longest)
        {
            Judge(all.Substring(at), thoughts);
            at = all.Length;
        }
        half.Clear().Append(all, at, all.Length - at);
    }

    void Judge(string piece, StringBuilder thoughts)
    {
        if (piece.Length == 0)
            return;
        bool ends = piece.EndsWith('\n'),
            empty = string.IsNullOrWhiteSpace(piece);
        if (starts && !empty)
        {
            int indent = piece.TakeWhile(c => c == ' ' || c == '\t').Sum(c => c == '\t' ? 4 : 1);
            if (indent <= below)
                below = -1;
            if (below < 0 && IsTold(piece) && piece.TrimEnd().TrimEnd('*', '_').EndsWith(':'))
                below = indent;
        }
        bool hide = !empty && (below >= 0 || IsTold(piece));
        if (!hide)
            // the rest of a line that lost its last sentence still ends the line
            thoughts.Append(piece);
        else if (ends && !starts && !gone)
            thoughts.Append('\n');
        gone = !ends && (starts ? hide : gone && hide);
        starts = ends;
    }

    bool IsTold(string piece)
    {
        if (Tells.IsMatch(piece))
            return true;
        var list = Words(piece);
        if (Threes(list).Any(threes.Contains))
            return true;
        var telling = list.Where(w => w.Length >= Telling && !asked.Contains(w)).ToList();
        return telling.Any(own.Contains) || telling.Count > 0 && telling.Count(words.Contains) * 4 >= telling.Count;
    }

    static List<string> Words(string text)
    {
        return Word.Matches(text ?? "").Select(m => m.Value.ToLowerInvariant()).ToList();
    }

    static IEnumerable<string> Threes(List<string> list)
    {
        for (int i = 0; i + 3 <= list.Count; i++)
            yield return list[i] + " " + list[i + 1] + " " + list[i + 2];
    }
}
