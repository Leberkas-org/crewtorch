using System.Net;
using System.Text.RegularExpressions;
using Crewtorch.Protocol;

namespace Crewtorch.Server;

/// <summary>What somebody sees who opens the server in a browser. The approved look is in docs/mockups/web.</summary>
sealed class Pages
{
    const string GitHubIcon = """
        <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 0C3.58 0 0 3.58 0 8c0 3.54 2.29 6.53 5.47 7.59.4.07.55-.17.55-.38 0-.19-.01-.82-.01-1.49-2.01.37-2.53-.49-2.69-.94-.09-.23-.48-.94-.82-1.13-.28-.15-.68-.52-.01-.53.63-.01 1.08.58 1.23.82.72 1.21 1.87.87 2.33.66.07-.52.28-.87.51-1.07-1.78-.2-3.64-.89-3.64-3.95 0-.87.31-1.59.82-2.15-.08-.2-.36-1.02.08-2.12 0 0 .67-.21 2.2.82.64-.18 1.32-.27 2-.27s1.36.09 2 .27c1.53-1.04 2.2-.82 2.2-.82.44 1.1.16 1.92.08 2.12.51.56.82 1.27.82 2.15 0 3.07-1.87 3.75-3.65 3.95.29.25.54.73.54 1.48 0 1.07-.01 1.93-.01 2.2 0 .21.15.46.55.38A8.01 8.01 0 0 0 16 8c0-4.42-3.58-8-8-8Z"/></svg>
        """;
    const string WindowsIcon = """
        <svg class="win" viewBox="0 0 16 16" aria-hidden="true"><path d="M0 0H7.600V7.600H0ZM8.400 0H16V7.600H8.400ZM0 8.400H7.600V16H0ZM8.400 8.400H16V16H8.400Z"/></svg>
        """;
    static readonly string Script = WebPage.ReadFile(typeof(Pages).Assembly, "page.js");

    readonly string home;
    readonly Uri? address;
    readonly bool isOnGitHub;
    readonly ServerSettings settings;
    readonly Uri? source;
    readonly bool hasPolicy;

    public Pages(ServerSettings settings) : this(settings, SourceLink.SettingOf(typeof(Pages).Assembly), SourceLink.VersionOf(typeof(Pages).Assembly)) { }

    public Pages(ServerSettings settings, string? sourceAddress, string? version)
    {
        this.settings = settings;
        home = settings.PublicUrl + "/";
        address = SourceLink.AddressOf(sourceAddress);
        isOnGitHub = SourceLink.IsOnGitHub(address);
        source = SourceLink.Of(sourceAddress, version);
        hasPolicy = settings.Privacy?.Text is not null || (settings.Privacy is null && settings.Imprint is not null);
    }

    public WebPage Home(string language)
    {
        string In(string english, string german) => language == "de" ? german : english;
        return Page(language, "", "Crewtorch", $"""
            <main><div><h1>{In("Keep playing when the host is offline", "Spiel weiter, auch wenn der Host offline ist")}</h1>
            <p class="lead">{In("Crewtorch shares your co-op save with the whole crew. Anybody can host it, and you play online as always.",
                "Crewtorch teilt euren Koop-Spielstand mit der ganzen Crew. Jeder kann ihn hosten, und ihr spielt online wie immer.")}</p>
            {(isOnGitHub ? $"<div class=\"acts\">{Download(language, "btn main")}</div>" : "")}
            <p class="note">{In("This server keeps the saves of its crews. To join one, ask its admin for an invite.",
                "Dieser Server bewahrt die Spielstände seiner Crews auf. Wenn du mitspielen willst, bitte den Admin einer Crew um eine Einladung.")}</p></div>
            <svg class="net" id="home-net" hidden viewBox="0 0 460 400" role="group" aria-label="{Shows(language)} {In("Choose a friend to let them host.",
                "Wähle aus, wer hosten soll.")}"></svg></main>
            """, Script);
    }

    public WebPage Invite(string language)
    {
        string In(string english, string german) => language == "de" ? german : english;
        return Page(language, "invite", In("You are invited", "Du bist eingeladen") + " - Crewtorch", $"""
            <main><div><h1>{In("You are invited", "Du bist eingeladen")}</h1>
            <ol class="steps"><li><h2>{In("Get the app", "Hol dir die App")}</h2>
            {(isOnGitHub ? $"<p>{In("Install Crewtorch and sign in with Steam.", "Installiere Crewtorch und melde dich mit Steam an.")}</p>{Download(language, "btn")}"
                : $"<p>{In("Ask the person who invited you for the app. Install it and sign in with Steam.",
                    "Frag die Person, die dich eingeladen hat, nach der App. Installiere sie und melde dich mit Steam an.")}</p>")}</li>
            <li><h2>{In("Paste your invite", "Füge deine Einladung ein")}</h2><div>
            <p id="with-code">{In("Copy the link and paste it into the app. It works once and expires 7 days after it was made.",
                "Kopiere den Link und füge ihn in der App ein. Er funktioniert einmal und läuft 7 Tage nach dem Erstellen ab.")}</p>
            <p id="by-hand">{In("You find the link in the address bar of your browser.", "Du findest den Link in der Adresszeile deines Browsers.")}</p>
            <p id="without-code" hidden>{In("This link is not complete. Ask the person who invited you for a new one.",
                "Dieser Link ist nicht vollständig. Bitte die Person, die dich eingeladen hat, um einen neuen.")}</p>
            <button class="btn main" id="copy" aria-live="polite" hidden>{In("Copy invite link", "Einladungslink kopieren")}</button></div></li></ol></div>
            <svg class="net" id="invite-net" hidden viewBox="0 0 460 400" role="img" aria-label="{Shows(language)} {In("There is a free place for you.",
                "Ein Platz ist für dich frei.")}"></svg></main>
            """, Script);
    }

    static string Shows(string language) => language == "de"
        ? "Freunde spielen zusammen im Online-Spiel, auch wenn manche von ihnen offline sind. Der Crewtorch-Server teilt nur ihren Spielstand."
        : "Friends play together in the online game, even when some of them are offline. The Crewtorch server only shares their save.";

    /// <summary>Not the address of the latest release, because that one does not exist while there are only pre-releases.</summary>
    string Download(string language, string look) =>
        $"<a class=\"{look}\" href=\"{Encode(address)}/releases\">{WindowsIcon}{(language == "de" ? "Für Windows herunterladen" : "Download for Windows")}</a>";

    /// <summary>Null when the owner has one elsewhere or none at all. So is <see cref="Privacy"/>.</summary>
    public WebPage? Imprint(string language) => settings.Imprint?.Text is { } details
        ? Legal(language, "imprint", "Impressum", Fill($"imprint-{language}.html", new() { ["owner"] = Details(details) })) : null;

    /// <summary>It says what the software does, so it has to change together with that.</summary>
    public WebPage? Privacy(string language) => !hasPolicy ? null : language == "de"
        ? Legal(language, "privacy", "Datenschutzerklärung", Policy(language, "Die Person, die diesen Server betreibt. Ihre Angaben stehen unten bei den Ergänzungen.",
            "Ergänzungen für diesen Server", settings.SteamApiKey is null ? "Den Namen, den du dir aussuchst." : "Deinen Namen bei Steam.", " und deinen Namen",
            settings.Retention.SideCopyDays == 1 ? "einem Tag" : settings.Retention.SideCopyDays + " Tagen"))
        : Legal(language, "privacy", "Privacy policy", Policy(language, "The person who runs this server. Their details are in the additions below.",
            "Additions for this server", settings.SteamApiKey is null ? "The name you choose." : "Your name on Steam.", " and your name",
            settings.Retention.SideCopyDays == 1 ? "one day" : settings.Retention.SideCopyDays + " days"));

    public WebPage SignInFailed(string language, Problem problem) => WebPage.SignInFailed(language, problem.Code switch
    {
        Codes.SignInFailed or Codes.InvalidRequest => null,
        _ when language != "de" => problem.Title,
        Codes.TooManyRequests => "Zu viele Versuche. Warte eine Minute.",
        Codes.TryAgain => "Der Server kann das gerade nicht. Versuche es noch einmal.",
        Codes.ServerError => "Unerwarteter Fehler.",
        _ => null,
    }, home + language, $"<div class=\"side\">{GitHub}</div>", Footer(language));

    public void Map(WebApplication app)
    {
        Add("", Home);
        Add("invite", Invite);
        Add("imprint", Imprint);
        Add("privacy", Privacy);

        void Add(string path, Func<string, WebPage?> page)
        {
            if (page("de") is not { } german || page("en") is not { } english) return;
            app.MapGet("/" + path, (HttpContext context) => Show(LanguageOf(context) == "de" ? german : english));
            app.MapGet("/" + In("de", path), () => Show(german));
            app.MapGet("/" + In("en", path), () => Show(english));
        }
    }

    public static string LanguageOf(HttpContext context) => WebPage.LanguageFor(context.Request.Headers.AcceptLanguage.ToString());

    /// <summary>The address of a page that stays in this language, whatever the browser prefers.</summary>
    static string In(string language, string path) => path == "" ? language : $"{path}/{language}";

    WebPage Legal(string language, string path, string title, string text) =>
        Page(language, path, title + " - Crewtorch", $"<main class=\"text\"><h1>{title}</h1>\n{text}</main>", script: null);

    WebPage Page(string language, string path, string title, string main, string? script)
    {
        var (other, name) = language == "de" ? ("en", "English") : ("de", "Deutsch");
        return new(title, main)
        {
            Language = language,
            Home = home + language,
            Header = $"<div class=\"side\"><a href=\"{Encode(home + In(other, path))}\" lang=\"{other}\" hreflang=\"{other}\">{name}</a>{GitHub}</div>",
            Footer = Footer(language),
            Script = script,
        };
    }

    string GitHub => isOnGitHub ? $"<a class=\"git\" href=\"{Encode(address)}\" aria-label=\"GitHub\">{GitHubIcon}<span>GitHub</span></a>" : "";

    string Footer(string language) =>
        Link(settings.Imprint is not null, settings.Imprint?.Address, In(language, "imprint"), "Impressum")
        + Link(hasPolicy || settings.Privacy is not null, settings.Privacy?.Address, In(language, "privacy"), language == "de" ? "Datenschutz" : "Privacy policy")
        + Link(source is not null, source, "", language == "de" ? "Quellcode dieser Version (AGPL-3.0)" : "Source code of this version (AGPL-3.0)");

    /// <summary>In one go, so that nothing the owner wrote is taken for a placeholder.</summary>
    static string Fill(string file, Dictionary<string, string> values) =>
        Regex.Replace(WebPage.ReadFile(typeof(Pages).Assembly, file), @"\{([a-z]+)\}", m => values[m.Groups[1].Value]);

    string Policy(string language, string somebody, string additions, string name, string andName, string days)
    {
        var values = new Dictionary<string, string>
        {
            ["owner"] = settings.Imprint switch
            {
                { Text: { } details } => Details(details),
                { Address: { } address } => $"<p><a href=\"{Encode(address.AbsoluteUri)}\">Impressum</a></p>",
                _ => $"<p>{somebody}</p>",
            },
            ["name"] = name,
            ["steam"] = settings.SteamApiKey is null ? "" : andName,
            ["runs"] = settings.Retention.Runs.ToString(),
            ["days"] = days,
            ["more"] = settings.Privacy?.Text is { } more ? $"<h2>{additions}</h2>\n{Details(more)}" : "",
        };
        return Fill($"privacy-{language}.html", values);
    }

    /// <summary>What the owner wrote, with links for mail addresses.</summary>
    static string Details(string text) =>
        $"<p class=\"own\">{Regex.Replace(Encode(text), @"[\w.+-]+@[\w-]+(\.[\w-]+)+", m => $"<a href=\"mailto:{m.Value}\">{m.Value}</a>")}</p>";

    public static IResult Show(WebPage page, int status = 200) => new Answer(page, status);

    string Link(bool isThere, Uri? elsewhere, string path, string name) =>
        isThere ? $"<a href=\"{Encode(elsewhere?.AbsoluteUri ?? home + path)}\">{name}</a>" : "";

    static string Encode(object? text) => WebUtility.HtmlEncode(text?.ToString() ?? "");

    sealed class Answer(WebPage page, int status) : IResult
    {
        public Task ExecuteAsync(HttpContext context)
        {
            foreach (var (name, value) in page.Headers) context.Response.Headers[name] = value;
            return Results.Text(page.Html, "text/html", statusCode: status).ExecuteAsync(context);
        }
    }
}
