using System;
using System.Text;

// The one gate before an address goes to the default browser: "Open in browser" of the preview, and links in the page
// and in terminals. Only http and https (mailto where the caller allows it), at most 4096 characters, with a host and
// without a user name or password. Control characters, spaces, non-ASCII and backslashes are refused, never cleaned.
// Quotes and brackets are percent-encoded, so the address can never end the command line of the browser early.
static class ExternalUrl
{
    public const int Max = 4096;
    const string Encode = "\"<>`{}|^";

    // The text to hand over, or null when the address is refused.
    public static string Safe(string url, bool allowMailto = false)
    {
        if (string.IsNullOrEmpty(url) || url.Length > Max)
            return null;
        bool http =
            url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        bool mail = allowMailto && url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
        if (!http && !mail)
            return null;
        var sb = new StringBuilder(url.Length + 16);
        foreach (char c in url)
        {
            if (c < 0x21 || c > 0x7e || c == '\\')
                return null;
            if (Encode.IndexOf(c) >= 0)
                sb.Append('%').Append(((int)c).ToString("X2"));
            else
                sb.Append(c);
        }
        string s = sb.ToString();
        if (s.Length > Max)
            return null;
        if (mail)
            return s.Length > "mailto:".Length ? s : null;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u))
            return null;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)
            return null;
        if (string.IsNullOrEmpty(u.Host) || !string.IsNullOrEmpty(u.UserInfo))
            return null;
        return s;
    }
}
