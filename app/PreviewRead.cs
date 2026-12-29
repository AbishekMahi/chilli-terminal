using System;
using System.Text.Json;

// "Use the open page" in the chat: the text of the page that the user has open in the browser of Chilli, after their click.
// It also works where they signed in, so nobody else may ask for it: no agent, no phone, no page. Used on both systems;
// how a script runs in the page is in PreviewPicker.cs and app-mac/MacPreviewPane.cs.
sealed class PreviewRead
{
    const int MostTitle = 200,
        MostJson = 2000000; // the text again, with all its signs escaped

    public string Title { get; private set; }
    public string Text { get; private set; }

    // null = the page has no text
    public static PreviewRead From(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MostJson)
            return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            string S(string key) =>
                d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()
                    : "";
            string text = ChatPage.Tidy(S("text"));
            return text.Length == 0 ? null : new PreviewRead { Title = ChatPage.OneLine(S("title"), MostTitle), Text = text };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // As a file of the message. The address without what looks like a key.
    public ChatFile File(string url)
    {
        string at = PreviewRedact.Url(url ?? ""),
            host = Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Length > 0 ? u.Host : "page",
            head = "Page: " + (Title.Length > 0 ? Title : host) + "\nAddress: " + at + "\n\n";
        return new ChatFile
        {
            Name = ChatCore.FileName(ChatCore.Cut((Title.Length > 0 ? Title.Replace('/', '-').Replace('\\', '-') + ", " : "") + host, 90) + ".txt"),
            Text = head + ChatCore.Cut(Text, ChatCore.MaxFileText - head.Length),
        };
    }
}
