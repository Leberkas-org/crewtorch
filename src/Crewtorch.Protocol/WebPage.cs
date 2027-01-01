using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Crewtorch.Protocol;

/// <summary>A page for the browser in the look of Crewtorch. The server and the app both show some. It is one document that loads nothing else.</summary>
/// <param name="title">The only part that is encoded here. Everything else is HTML.</param>
public sealed class WebPage(string title, string main)
{
    const string Ring = "<path class=\"ringmark\" mask=\"url(#cut)\" d=\"M78.2 22.6A38 38 0 1 0 78.2 73.4\"/>";
    const string Logo = $"<svg viewBox=\"0 0 100 100\" aria-hidden=\"true\">{Ring}<use href=\"#lit\"/></svg>";
    const string LogoWithoutFlame = $"""
        <svg viewBox="0 0 100 100" aria-hidden="true">{Ring}<use href="#handle" class="handle"/><path class="out" transform="translate(50 37) scale(.44) translate(-50 -51)" d="M50 12C55 30 77 41 77 63A27 27 0 0 1 23 63C23 50 32 44 35 32C40 37 43 41 45 46C51 37 51 24 50 12Z"/></svg>
        """;

    static readonly string Styles = ReadFile(typeof(WebPage).Assembly, "page.css"), LogoParts = ReadFile(typeof(WebPage).Assembly, "logo.svg"),
        Icon = Convert.ToBase64String(Encoding.UTF8.GetBytes(ReadFile(typeof(WebPage).Assembly, "icon.svg")));

    /// <summary>Where the logo leads. Null when there is no such page.</summary>
    public string? Home { get; init; }
    /// <summary>"en" or "de".</summary>
    public string Language { get; init; } = "en";
    public string Header { get; init; } = "";
    public string Footer { get; init; } = "";
    public string? Script { get; init => field = value?.ReplaceLineEndings("\n"); }

    /// <summary>What a browser sent as Accept-Language, as one of the languages there is.</summary>
    public static string LanguageFor(string? accepted) => (accepted ?? "").Split(',')
        .Select(l => StringWithQualityHeaderValue.TryParse(l, out var language) ? language : null).OfType<StringWithQualityHeaderValue>()
        .Where(l => l.Quality != 0).OrderByDescending(l => l.Quality ?? 1)
        .Select(l => l.Value.Split('-')[0].ToLowerInvariant()).FirstOrDefault(l => l is "de" or "en") ?? "en";

    // These two have no link to the other language, because their addresses work only once.
    public static WebPage SignInWorked(string language) => language == "de"
        ? End(language, "Du bist angemeldet", Logo, "Du kannst diese Seite schließen und zu Crewtorch zurückgehen.")
        : End(language, "You are signed in", Logo, "You can close this page and go back to Crewtorch.");

    public static WebPage SignInFailed(string language, string? text = null, string? home = null, string header = "", string footer = "") => language == "de"
        ? End(language, "Die Anmeldung hat nicht geklappt", LogoWithoutFlame,
            text ?? "Geh zurück zu Crewtorch und beginne die Anmeldung noch einmal. Jeder Anmeldelink funktioniert nur einmal.", home, header, footer)
        : End(language, "Signing in did not work", LogoWithoutFlame,
            text ?? "Go back to Crewtorch and start signing in again. Each sign-in link works only once.", home, header, footer);

    static WebPage End(string language, string title, string logo, string text, string? home = null, string header = "", string footer = "") => new(title + " - Crewtorch",
        $"<main class=\"status\">{logo}<div><h1>{title}</h1><p class=\"lead\">{WebUtility.HtmlEncode(text)}</p></div></main>")
    { Language = language, Home = home, Header = header, Footer = footer };

    public string Html => $"""
        <!doctype html>
        <html lang="{Language}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{WebUtility.HtmlEncode(title)}</title>
        <link rel="icon" type="image/svg+xml" href="data:image/svg+xml;base64,{Icon}">
        <style>{Styles}</style></head><body>
        {LogoParts}
        <header class="top">{(Home is null ? $"<span class=\"brand\">{Logo}Crewtorch</span>" : $"<a class=\"brand\" href=\"{WebUtility.HtmlEncode(Home)}\">{Logo}Crewtorch</a>")}{Header}</header>
        {main}
        <footer class="foot"><p>{Footer}{(Language == "de" ? "Gehört nicht zu Valve oder den Herstellern der Spiele." : "Not affiliated with Valve or the makers of the games.")}</p></footer>
        {(Script is null ? "" : $"<script>{Script}</script>")}</body></html>
        """.ReplaceLineEndings("\n");

    /// <summary>Lets the browser refuse everything that is not part of the page.</summary>
    public ImmutableArray<(string Name, string Value)> Headers =>
    [
        ("Content-Security-Policy", $"default-src 'none'; style-src {Hash(Styles)}; {(Script is null ? "" : $"script-src {Hash(Script)}; ")}"
            + "img-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"),
        // The addresses of a sign-in are nobody else's business.
        ("Referrer-Policy", "no-referrer"),
        ("X-Content-Type-Options", "nosniff"),
        ("Cache-Control", "no-store"),
    ];

    /// <summary>With the line breaks that a browser sees, because the hashes depend on them.</summary>
    public static string ReadFile(Assembly assembly, string name)
    {
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name));
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    static string Hash(string text) => $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}'";
}
