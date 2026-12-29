using System;
using System.Linq;
using System.Text.RegularExpressions;

// Services that Chilli knows: what the page shows for them, where their key goes and the harmless request that tests it.
// The only list of them: the page gets it with the keys (VaultHost.cs).
sealed class VaultService
{
    public string Id,
        Label,
        Name, // of a new key
        Url = "",
        Example = "",
        Test = "", // below the address; it only reads
        Header = "", // "" = Authorization: Bearer
        Where;
    public int Wrong = 401; // its answer to a wrong key
    public bool Login; // user name and password
    public bool Own; // everyone has an address of their own, so Url stays empty
}

static class VaultServices
{
    public const string Other = "other";

    public static readonly VaultService[] All =
    {
        new VaultService
        {
            Id = "coolify",
            Label = "Coolify",
            Name = "COOLIFY_TOKEN",
            Own = true,
            Example = "https://coolify.example.com",
            Test = "/api/v1/version",
            Where = "In Coolify: Keys & Tokens > API tokens. Tick only read-only. Add deploy only if Claude should deploy for you, and leave root and read:sensitive off.",
        },
        new VaultService
        {
            Id = "posthog",
            Label = "PostHog",
            Name = "POSTHOG_KEY",
            Url = "https://us.posthog.com",
            Example = "https://us.posthog.com",
            Test = "/api/users/@me/",
            Where = "In PostHog: Settings > Personal API keys. Choose one project and only the read scopes you need. In the EU the address is https://eu.posthog.com.",
        },
        new VaultService
        {
            Id = "umami",
            Label = "Umami",
            Name = "UMAMI_API_KEY",
            Own = true,
            Example = "https://umami.example.com/api",
            Test = "/websites",
            Where = "In Umami: your profile > Settings > API keys > Create key. The address is your server with /api, or https://api.umami.is/v1 for Umami Cloud.",
        },
        new VaultService
        {
            Id = "github",
            Label = "GitHub",
            Name = "GITHUB_TOKEN",
            Url = "https://api.github.com",
            Example = "https://api.github.com",
            Test = "/user",
            Where = "In GitHub: Settings > Developer settings > Fine-grained tokens. Choose only the repositories you need and read-only rights.",
        },
        new VaultService
        {
            Id = "stripe",
            Label = "Stripe",
            Name = "STRIPE_SECRET_KEY",
            Url = "https://api.stripe.com",
            Example = "https://api.stripe.com",
            Test = "/v1/balance",
            Where = "In Stripe: Developers > API keys. Use a restricted key with read rights, and a test key for development.",
        },
        new VaultService
        {
            Id = "sentry",
            Label = "Sentry",
            Name = "SENTRY_AUTH_TOKEN",
            Url = "https://sentry.io",
            Example = "https://sentry.io",
            Test = "/api/0/organizations/",
            Where = "In Sentry: your account > User settings > Personal tokens. Read rights are enough to look at issues.",
        },
        new VaultService
        {
            Id = "vercel",
            Label = "Vercel",
            Name = "VERCEL_TOKEN",
            Url = "https://api.vercel.com",
            Example = "https://api.vercel.com",
            Test = "/v2/user",
            Wrong = 403,
            Where = "In Vercel: Account settings > Tokens. Choose one team and an end date. These tokens can also change things.",
        },
        new VaultService
        {
            Id = "cloudflare",
            Label = "Cloudflare",
            Name = "CLOUDFLARE_API_TOKEN",
            Url = "https://api.cloudflare.com/client/v4",
            Example = "https://api.cloudflare.com/client/v4",
            Test = "/user/tokens/verify",
            Wrong = 400,
            Where = "In Cloudflare: My profile > API tokens. Create a token with read rights for one zone, not the global key.",
        },
        new VaultService
        {
            Id = "gitlab",
            Label = "GitLab",
            Name = "GITLAB_TOKEN",
            Url = "https://gitlab.com/api/v4",
            Example = "https://gitlab.com/api/v4",
            Test = "/user",
            Where = "In GitLab: Preferences > Access tokens. The rights read_api and read_user are enough to look at projects.",
        },
        new VaultService
        {
            Id = "jira",
            Label = "Jira",
            Name = "JIRA_API_TOKEN",
            Own = true,
            Example = "https://your-team.atlassian.net",
            Test = "/rest/api/3/myself",
            Login = true,
            Where = "At id.atlassian.com: Security > API tokens. The user name is your email address. The token can do what you can do.",
        },
        new VaultService
        {
            Id = "netlify",
            Label = "Netlify",
            Name = "NETLIFY_AUTH_TOKEN",
            Url = "https://api.netlify.com/api/v1",
            Example = "https://api.netlify.com/api/v1",
            Test = "/user",
            Where = "In Netlify: User settings > Applications > Personal access tokens. These tokens can also change things.",
        },
        new VaultService
        {
            Id = "render",
            Label = "Render",
            Name = "RENDER_API_KEY",
            Url = "https://api.render.com/v1",
            Example = "https://api.render.com/v1",
            Test = "/owners",
            Where = "In Render: Account settings > API keys. These keys can also change things.",
        },
        new VaultService
        {
            Id = "digitalocean",
            Label = "DigitalOcean",
            Name = "DIGITALOCEAN_TOKEN",
            Url = "https://api.digitalocean.com/v2",
            Example = "https://api.digitalocean.com/v2",
            Test = "/account",
            Where = "In DigitalOcean: API > Tokens. Choose read rights only, with account:read for the test.",
        },
        new VaultService
        {
            Id = "hetzner",
            Label = "Hetzner Cloud",
            Name = "HETZNER_TOKEN",
            Url = "https://api.hetzner.cloud/v1",
            Example = "https://api.hetzner.cloud/v1",
            Test = "/locations",
            Where = "In the Hetzner Cloud console: your project > Security > API tokens. Choose Read.",
        },
        new VaultService
        {
            Id = "supabase",
            Label = "Supabase account",
            Name = "SUPABASE_ACCESS_TOKEN",
            Url = "https://api.supabase.com/v1",
            Example = "https://api.supabase.com/v1",
            Test = "/projects",
            Where = "In Supabase: Account > Access tokens. This is not the key of one project, and it can also change things.",
        },
        new VaultService
        {
            Id = "grafana",
            Label = "Grafana",
            Name = "GRAFANA_TOKEN",
            Own = true,
            Example = "https://grafana.example.com",
            Test = "/api/org",
            Where = "In Grafana: Administration > Service accounts. Add one with the role Viewer and create a token.",
        },
        new VaultService
        {
            Id = "n8n",
            Label = "n8n",
            Name = "N8N_API_KEY",
            Own = true,
            Example = "https://n8n.example.com/api/v1",
            Test = "/workflows",
            Header = "X-N8N-API-KEY",
            Where = "In n8n: Settings > n8n API. The address is your server with /api/v1.",
        },
        new VaultService
        {
            Id = "openai",
            Label = "OpenAI",
            Name = "OPENAI_API_KEY",
            Url = "https://api.openai.com/v1",
            Example = "https://api.openai.com/v1",
            Test = "/models",
            Where = "At platform.openai.com: API keys. Use a key for one project and set a spending limit.",
        },
        new VaultService
        {
            Id = "openrouter",
            Label = "OpenRouter",
            Name = "OPENROUTER_API_KEY",
            Url = "https://openrouter.ai/api/v1",
            Example = "https://openrouter.ai/api/v1",
            Test = "/key",
            Where = "In OpenRouter: Keys. Set a credit limit for the key.",
        },
        new VaultService
        {
            Id = "groq",
            Label = "Groq",
            Name = "GROQ_API_KEY",
            Url = "https://api.groq.com/openai/v1",
            Example = "https://api.groq.com/openai/v1",
            Test = "/models",
            Where = "At console.groq.com: API keys.",
        },
        new VaultService
        {
            Id = "mistral",
            Label = "Mistral",
            Name = "MISTRAL_API_KEY",
            Url = "https://api.mistral.ai/v1",
            Example = "https://api.mistral.ai/v1",
            Test = "/models",
            Where = "At console.mistral.ai: API keys. Set an end date.",
        },
        new VaultService
        {
            Id = "elevenlabs",
            Label = "ElevenLabs",
            Name = "ELEVENLABS_API_KEY",
            Url = "https://api.elevenlabs.io/v1",
            Example = "https://api.elevenlabs.io/v1",
            Test = "/user",
            Header = "xi-api-key",
            Where = "In ElevenLabs: Developers > API keys. Choose only the rights you need, with User read for the test.",
        },
        new VaultService
        {
            Id = "huggingface",
            Label = "Hugging Face",
            Name = "HUGGINGFACE_TOKEN",
            Url = "https://huggingface.co",
            Example = "https://huggingface.co",
            Test = "/api/whoami-v2",
            Where = "In Hugging Face: Settings > Access tokens. Choose the type Read.",
        },
        new VaultService
        {
            Id = "figma",
            Label = "Figma",
            Name = "FIGMA_TOKEN",
            Url = "https://api.figma.com",
            Example = "https://api.figma.com",
            Test = "/v1/me",
            Header = "X-Figma-Token",
            Where = "In Figma: Settings > Security > Personal access tokens. Choose read rights only.",
        },
        new VaultService
        {
            Id = "airtable",
            Label = "Airtable",
            Name = "AIRTABLE_TOKEN",
            Url = "https://api.airtable.com",
            Example = "https://api.airtable.com",
            Test = "/v0/meta/whoami",
            Where = "At airtable.com/create/tokens. Choose read rights and only the bases you need.",
        },
        new VaultService
        {
            Id = "hubspot",
            Label = "HubSpot",
            Name = "HUBSPOT_TOKEN",
            Url = "https://api.hubapi.com",
            Example = "https://api.hubapi.com",
            Test = "/account-info/v3/details",
            Where = "In HubSpot: Settings > Integrations > Private apps. Choose read rights only.",
        },
        new VaultService
        {
            Id = "sendgrid",
            Label = "SendGrid",
            Name = "SENDGRID_API_KEY",
            Url = "https://api.sendgrid.com/v3",
            Example = "https://api.sendgrid.com/v3",
            Test = "/scopes",
            Where = "In SendGrid: Settings > API keys. Choose Restricted access.",
        },
        new VaultService
        {
            Id = "brevo",
            Label = "Brevo",
            Name = "BREVO_API_KEY",
            Url = "https://api.brevo.com/v3",
            Example = "https://api.brevo.com/v3",
            Test = "/account",
            Header = "api-key",
            Where = "In Brevo: SMTP & API > API keys. These keys can also send mail.",
        },
        new VaultService
        {
            Id = Other,
            Label = "Another service",
            Name = "MY_SERVICE_KEY",
            Own = true,
            Example = "https://api.example.com",
            Where = "Make a key only for this, with as few rights as the service allows.",
        },
    };

    public static VaultService Get(string id)
    {
        return All.FirstOrDefault(s => s.Id == id) ?? All[^1];
    }

    public static bool Known(string id)
    {
        return All.Any(s => s.Id == id);
    }

    // What a key belongs to, by its name. With an address on another server than the known one it is only "another service":
    // the name of a service may not make a foreign address look right.
    public static VaultService Guess(string name, string url)
    {
        // a whole word of the name: PRERENDER_KEY is not one of Render
        var s =
            All.FirstOrDefault(x => x.Id != Other && Regex.IsMatch(name ?? "", "(^|_)" + x.Id + "(_|\\z)", RegexOptions.IgnoreCase)) ?? All[^1];
        if (s.Own || string.IsNullOrEmpty(url))
            return s;
        string server = VaultCore.Address(url)?.Host ?? "",
            home = new Uri(s.Url).Host;
        return server == home || s.Id == "posthog" && server.EndsWith(".posthog.com", StringComparison.Ordinal) ? s : All[^1];
    }

    // The service whose usual name this is, null = not clear. SUPABASE_ANON_KEY or STRIPE_WEBHOOK_SECRET are other things than
    // the key of the API, and PostHog has two addresses
    public static VaultService Exactly(string name)
    {
        return All.FirstOrDefault(s => !s.Own && s.Id != "posthog" && s.Name == name);
    }

    // The request that tests a key, null = there is none that only reads
    public static Uri TestOf(VaultKey k)
    {
        string path = k.Test.Length > 0 ? k.Test : Get(k.Kind).Test;
        var target = !VaultCore.UsualAddress(k.Url) ? null
            : path.Length > 0 ? VaultCore.Target(k.Url, path)
            : VaultCore.Address(k.Url);
        // the address itself can be one that does something
        return target != null && VaultCore.Changes(k.Kind, "GET", target.PathAndQuery) ? null : target;
    }

    // What the answer says about the key. The words for the user are in web/vault-core.js
    //   works, refused, limited (known, but not for this), answers (nothing asked for the key), address, trouble, offline
    public static string State(VaultKey k, VaultCall.Answer a)
    {
        var service = Get(k.Kind);
        bool asked = k.Test.Length > 0 || service.Test.Length > 0;
        return a.Problem != null ? "offline"
            : a.Status == 401 || a.Status == service.Wrong ? "refused"
            // an unknown service can mean both with it
            : a.Status == 403 ? (service.Id == Other ? "refused" : "limited")
            : a.Status >= 200 && a.Status < 300 ? (asked ? "works" : "answers")
            : a.Status >= 300 && a.Status < 400 || a.Status == 404 && asked ? "address"
            : a.Status == 404 ? "answers"
            : "trouble";
    }

    public static readonly string[] States = { "", "works", "refused", "limited", "answers", "address", "trouble", "offline" };
}
