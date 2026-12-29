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

    // The model reads more than the user's own messages: its thoughts could repeat it, so nobody gets to see them
    public static bool HidesThoughts(Chat chat, ChatSettings s, bool searched)
    {
        return searched || !string.IsNullOrWhiteSpace(s.Instructions) || Self.IsMatch(Asked(chat)) || For(chat) != null;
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

// Takes the thoughts out of an answer that begins with them, as models do whose thoughts the engine does not know
sealed class ThoughtFilter
{
    static readonly Regex Opens = new Regex(@"^\s*<(think|thinking|thought|reasoning)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex CouldOpen = new Regex(@"^\s*(<[a-z]{0,9})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    const int LongestEnd = 12; // "</reasoning>"
    readonly StringBuilder held = new StringBuilder();
    string end; // what closes the thoughts
    bool answers,
        trims; // the empty lines between thoughts and answer are not shown

    // What of this piece may be shown
    public string Next(string piece)
    {
        if (answers && trims)
        {
            piece = piece.TrimStart();
            trims = piece.Length == 0;
        }
        if (answers || piece.Length == 0)
            return piece;
        held.Append(piece);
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
            string rest = Rest(all.Substring(at + end.Length).TrimStart());
            trims = rest.Length == 0;
            return rest;
        }
        // only a started end is still needed
        held.Clear().Append(all.Length > LongestEnd ? all.Substring(all.Length - LongestEnd) : all);
        return "";
    }

    // The answer is over: a short one that only looked like a start is shown
    public string Last()
    {
        return answers || end != null ? "" : Rest(held.ToString());
    }

    string Rest(string text)
    {
        answers = true;
        held.Clear();
        return text;
    }
}
