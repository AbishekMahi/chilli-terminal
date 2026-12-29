using System;
using System.Text.Json;
using System.Text.RegularExpressions;

// Which words on a button of a website mean that something counts: it costs money, deletes, sends or gives access. No window
// code, so it is tested. app/PreviewRisk.cs asks the user.
static class PreviewRisk
{
    const int MaxLabel = 80;
    // not NonBacktracking: .NET 8 on Windows refuses a pattern of this size. A label has at most 80 characters
    const RegexOptions How = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // English, German, Spanish, French: the words of the button, in the order in which they are looked for
    static readonly (string Kind, Regex Words)[] Kinds =
    {
        (
            "delete",
            new Regex(
                @"\b(delete|erase|wipe|destroy|remove (account|permanently|forever|everything|all)|empty (trash|bin)|(close|deactivate|cancel) (my |your |this )?(account|subscription|plan|order)|löschen|kündigen|eliminar|borrar|supprimer|résilier)\b",
                How
            )
        ),
        (
            "pay",
            new Regex(
                @"\b(buy|pay|purchase|donate|subscribe|place (your |my |the )?(order|bid)|order now|(complete|confirm|submit|finish) (your |my |the )?(order|purchase|payment|booking)|(send|transfer|withdraw) (money|funds)|book now|start (free )?trial|upgrade now|kaufen|bezahlen|zahlungspflichtig|bestellen|comprar|pagar|acheter|payer|commander)\b",
                How
            )
        ),
        (
            "access",
            new Regex(
                @"\b(authori[sz]e|(allow|grant|give) (all )?(access|permissions?)|make (public|owner|admin)|(create|open) (an |my |your )?account|sign up|(change|reset) (your |my )?password|transfer ownership|autorisieren|autorizar|autoriser)\b",
                How
            )
        ),
        (
            "send",
            new Regex(
                @"^(send|post|publish|tweet|submit|share|reply|comment|invite|apply)( (now|it|all|email|message|mail|comment|reply|review|post|application|request|form|invites?|invitations?|publicly|to \w+))?$|\b(publish|send) (to|release)\b|^(senden|absenden|veröffentlichen|enviar|publicar|envoyer|publier)$",
                How
            )
        ),
    };

    // "Send (Ctrl+Enter)", "Send →"
    static readonly Regex Shortcut = new Regex(@"\s*[(\[][^()\[\]]{0,40}[)\]]\W*$", How),
        Extra = new Regex(@"^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$", How),
        Leads = new Regex(@"\b(sign up|account|password)\b", How); // as a link these only open a form

    // What the button does, or null when nothing speaks for it. link = it only leads to another page, tick = a box to tick
    public static string Kind(string label, bool link = false, bool tick = false)
    {
        label = Extra.Replace(Shortcut.Replace(Label(label), ""), "");
        foreach (var (kind, words) in Kinds)
            if (words.IsMatch(label))
                return link && kind != "delete" && (kind != "access" || Leads.IsMatch(label)) || tick && kind != "delete" && kind != "access" ? null : kind;
        return null;
    }

    public static string Label(string s)
    {
        s = Regex.Replace(TextClean.Clean(s ?? "", MaxLabel * 4), @"\s+", " ").Trim();
        return s.Length > MaxLabel ? s.Substring(0, MaxLabel) + "…" : s;
    }

    public static string Says(string kind, string label, string site)
    {
        string on = (label.Length > 0 ? "\"" + label + "\"" : "a button") + " on " + site;
        return kind == "frame" ? "wants to use a part of another website inside " + site + ". Chilli cannot see what the button does."
            : kind == "unknown" ? "wants to click on " + site + ". Chilli cannot see what the button does."
            : kind == "pay" ? "wants to click " + on + ". It can cost money."
            : kind == "delete" ? "wants to click " + on + ". It can delete something."
            : kind == "access" ? "wants to click " + on + ". It can give access or open an account."
            : "wants to click " + on + ". Others may see what it sends.";
    }

    public struct Found
    {
        public string Label;
        public bool Good, // the page gave an answer
            Link,
            Card,
            Frame,
            Sends, // Enter in a box for messages
            Pays, // the last button of an order
            Tick;
        public int Id; // of the element, as long as the page stays
    }

    // The answer of web/preview-risk.js, which comes out of a page.
    public static Found Read(string json)
    {
        var none = new Found { Label = "" };
        try
        {
            using (var d = JsonDocument.Parse(json))
            {
                var r = d.RootElement;
                bool B(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
                return new Found
                {
                    Label = r.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String ? Label(l.GetString()) : "",
                    Good = B("good"),
                    Link = B("link"),
                    Card = B("card"),
                    Frame = B("frame"),
                    Tick = B("tick"),
                    Sends = B("sends"),
                    Pays = B("pays"),
                    Id = r.TryGetProperty("id", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out int i) ? i : 0,
                };
            }
        }
        catch (Exception)
        {
            return none;
        }
    }
}
