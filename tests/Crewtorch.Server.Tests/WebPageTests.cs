using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Crewtorch.Protocol;
using Crewtorch.Server.Auth;
using Crewtorch.Server.Data;
using Microsoft.Extensions.Configuration;

namespace Crewtorch.Server.Tests;

public class PageContentTests
{
    const string GitHub = "https://github.com/someone/crewtorch", Elsewhere = "https://codeberg.org/someone/crewtorch";

    static ServerSettings Settings(params (string Name, string Value)[] more) => ServerSettings.Read(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CREWTORCH_PUBLIC_URL"] = "https://crew.example",
            ["CREWTORCH_MONGODB"] = "mongodb://db",
            ["CREWTORCH_ANYONE_CAN_CREATE_GROUPS"] = "true",
        }.Concat(more.Select(m => KeyValuePair.Create(m.Name, (string?)m.Value)))).Build());

    static string Show(string page, string? address, params (string, string)[] settings) => Show(page, address, "en", settings);

    static string Show(string page, string? address, string language, params (string, string)[] settings)
    {
        var pages = new Pages(Settings(settings), address, "1.2.0");
        return (page == "home" ? pages.Home(language) : pages.Invite(language)).Html;
    }

    [Theory]
    [InlineData("home", "", "Spiel weiter, auch wenn der Host offline ist", "Keep playing")]
    [InlineData("invite", "invite/", "Du bist eingeladen", "You are invited")]
    public void Home_and_invite_are_in_one_language_and_lead_to_the_other(string page, string path, string german, string english)
    {
        foreach (var address in new[] { GitHub, Elsewhere, null })
        {
            var (de, en) = (Show(page, address, "de", (Imprint, "Anna")), Show(page, address, "en", (Imprint, "Anna")));
            Assert.Contains("<html lang=\"de\">", de);
            Assert.Contains(german, de);
            Assert.Contains(english, en);
            Assert.DoesNotMatch("(?i)\\b(the|your|you|with|download|paste|copy|ask|friends|privacy)\\b", Text(de));
            Assert.DoesNotMatch("(?i)\\b(der|die|das|und|mit|dein|einladung|datenschutz)\\b", Text(en));
            Assert.Contains($"href=\"https://crew.example/{path}en\" lang=\"en\" hreflang=\"en\">English</a>", de);
            Assert.Contains($"href=\"https://crew.example/{path}de\" lang=\"de\" hreflang=\"de\">Deutsch</a>", en);
            Assert.Contains("class=\"brand\" href=\"https://crew.example/de\"", de);
        }
    }

    /// <summary>What people read or hear, without the styles and the script.</summary>
    static string Text(string html) => Regex.Replace(Regex.Replace(html, "(?s)<(style|script)>.*?</\\1>", ""), "<[^>]*?(?:aria-label=\"([^\"]*)\"[^>]*)?>", " $1 ");

    [Theory]
    [InlineData(Codes.TooManyRequests, "Too many attempts.", "Warte eine Minute")]
    [InlineData(Codes.TryAgain, "Later.", "Versuche es noch einmal")]
    [InlineData(Codes.ServerError, "Unexpected error.", "Unerwarteter Fehler")]
    [InlineData(Codes.SignInFailed, null, "Jeder Anmeldelink funktioniert nur einmal")]
    [InlineData("SomethingNew", "Something new.", "Jeder Anmeldelink funktioniert nur einmal")]
    public void Failed_sign_in_gives_the_reason_in_the_language_of_the_page(string code, string? english, string german)
    {
        var problem = new Problem(english ?? "Not shown.", 400, code);
        var (de, en) = (Of().SignInFailed("de", problem).Html, Of().SignInFailed("en", problem).Html);
        Assert.Contains("Die Anmeldung hat nicht geklappt", de);
        Assert.Contains(german, de);
        Assert.DoesNotContain(problem.Title, de);
        Assert.Contains(english ?? "Each sign-in link works only once", en);
    }

    [Theory]
    [InlineData("home")]
    [InlineData("invite")]
    public void Source_on_GitHub_gives_the_app_and_the_links(string page)
    {
        var html = Show(page, GitHub);
        Assert.Contains($"href=\"{GitHub}/releases\"", html);
        Assert.Contains("class=\"win\"", html);
        Assert.Contains($"class=\"git\" href=\"{GitHub}\"", html);
        Assert.Contains($"href=\"{GitHub}/tree/v1.2.0\"", html);
    }

    [Theory]
    [InlineData("home")]
    [InlineData("invite")]
    public void Source_elsewhere_gives_only_the_link_to_it(string page)
    {
        var html = Show(page, Elsewhere);
        Assert.Contains($"href=\"{Elsewhere}/tree/v1.2.0\"", html);
        Assert.DoesNotContain("/releases", html);
        Assert.DoesNotContain("class=\"git\"", html);
        Assert.DoesNotContain("Download", html);
    }

    [Theory]
    [InlineData("home")]
    [InlineData("invite")]
    public void Without_a_source_address_there_are_no_links_to_it(string page)
    {
        var html = Show(page, null);
        Assert.DoesNotContain("Source code", html);
        Assert.DoesNotContain("Download", html);
        Assert.DoesNotContain("class=\"git\"", html);
    }

    [Fact]
    public void Invited_people_are_told_where_to_get_the_app()
    {
        Assert.DoesNotContain("person who invited you for the app", Show("invite", GitHub));
        Assert.Contains("person who invited you for the app", Show("invite", Elsewhere));
        Assert.Contains("person who invited you for the app", Show("invite", null));
    }

    const string Imprint = "CREWTORCH_IMPRINT", Privacy = "CREWTORCH_PRIVACY";

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData("Anna", null, "https://crew.example/imprint/en", "https://crew.example/privacy/en")]
    [InlineData(null, "Hosted in Town", null, "https://crew.example/privacy/en")]
    [InlineData("https://anna.example/?a=1&b=2", null, "https://anna.example/?a=1&amp;b=2", "https://crew.example/privacy/en")]
    [InlineData("Anna", "https://anna.example/privacy", "https://crew.example/imprint/en", "https://anna.example/privacy")]
    public void Pages_link_to_what_the_owner_has(string? imprint, string? privacy, string? imprintLink, string? privacyLink)
    {
        foreach (var page in new[] { "home", "invite" })
        {
            var html = Show(page, null, (Imprint, imprint ?? ""), (Privacy, privacy ?? ""));
            Assert.Equal(imprintLink is not null, html.Contains(">Impressum<"));
            Assert.Equal(privacyLink is not null, html.Contains(">Privacy policy<"));
            if (imprintLink is not null) Assert.Contains($"<a href=\"{imprintLink}\">Impressum</a>", html);
            if (privacyLink is not null) Assert.Contains($"<a href=\"{privacyLink}\">Privacy policy</a>", html);
        }
    }

    static Pages Of(params (string, string)[] settings) => new(Settings(settings), null, null);

    static int Count(string text, string part) => text.Split(part).Length - 1;

    [Theory]
    [InlineData("de", "§ 5 DDG", "Inhalte der Nutzer", "Content of the users")]
    [InlineData("en", "section 5 DDG", "Content of the users", "Inhalte der Nutzer")]
    public void Impressum_needs_only_the_details_of_the_owner(string language, string law, string own, string other)
    {
        var html = Of((Imprint, "Anna Example\\nRoad 1 <script>alert(1)</script>\nanna.b+c@mail.example.org")).Imprint(language)!.Html;
        Assert.Equal(1, Count(html, ">Anna Example\nRoad 1 &lt;script&gt;alert(1)&lt;/script&gt;\n<a href=\"mailto:anna.b+c@mail.example.org\">anna.b+c@mail.example.org</a><"));
        Assert.Contains(law, html);
        Assert.Contains(own, html);
        Assert.DoesNotContain(other, html);
        Assert.DoesNotContain("<script", html);
        Assert.Null(Of().Imprint(language));
        Assert.Null(Of((Imprint, "https://anna.example")).Imprint(language));
    }

    [Theory]
    [InlineData("de", "Was der Server speichert", "What the server stores", "Ergänzungen für diesen Server")]
    [InlineData("en", "What the server stores", "Was der Server speichert", "Additions for this server")]
    public void Privacy_policy_comes_with_the_Impressum(string language, string own, string other, string additions)
    {
        var html = Of((Imprint, "Anna Example\nanna@example.org")).Privacy(language)!.Html;
        Assert.Contains(own, html);
        Assert.DoesNotContain(other, html);
        Assert.DoesNotContain(additions, html);
        Assert.Equal(1, Count(html, ">Anna Example\n<a href=\"mailto:anna@example.org\">"));
        Assert.DoesNotMatch(@"\{[a-z]+\}", html[html.IndexOf("<main", StringComparison.Ordinal)..]);
        Assert.Contains("<a href=\"https://anna.example/me\">Impressum</a></p>", Of((Imprint, "https://anna.example/me")).Privacy(language)!.Html);
        Assert.Null(Of().Privacy(language));
        Assert.Null(Of((Imprint, "Anna"), (Privacy, "https://anna.example/privacy")).Privacy(language));

        var more = Of((Imprint, "Anna {more}"), (Privacy, "Hosted by {owner} & <b>Co</b>")).Privacy(language)!.Html;
        Assert.Contains(additions, more);
        Assert.Equal(1, Count(more, ">Hosted by {owner} &amp; &lt;b&gt;Co&lt;/b&gt;<"));
        Assert.Equal(1, Count(more, ">Anna {more}<"));
        Assert.Contains("Hosted in Town", Of((Privacy, "Hosted in Town")).Privacy(language)!.Html);
    }

    [Theory]
    [InlineData("de", "en", "English", "Datenschutz", "Quellcode dieser Version", "Privacy policy")]
    [InlineData("en", "de", "Deutsch", "Privacy policy", "Source code of this version", "Datenschutz")]
    public void Legal_pages_are_in_one_language_and_lead_to_the_other(string language, string other, string link, string privacy, string source, string foreign)
    {
        var pages = new Pages(Settings((Imprint, "Anna")), GitHub, "1.2.0");
        foreach (var (html, path) in new[] { (pages.Imprint(language)!.Html, "imprint"), (pages.Privacy(language)!.Html, "privacy") })
        {
            Assert.Contains($"<html lang=\"{language}\">", html);
            Assert.Contains($"href=\"https://crew.example/{path}/{other}\" lang=\"{other}\" hreflang=\"{other}\">{link}</a>", html);
            Assert.Contains($"<a href=\"https://crew.example/imprint/{language}\">Impressum</a><a href=\"https://crew.example/privacy/{language}\">{privacy}</a>", html);
            Assert.Contains(source, html);
            Assert.DoesNotContain(foreign, html);
        }
    }

    [Fact]
    public void Privacy_policy_follows_the_settings()
    {
        var usual = Of((Imprint, "Anna")).Privacy("en")!.Html;
        Assert.Contains("last 10 play sessions", usual);
        Assert.Contains("30 days", usual);
        Assert.Contains("The name you choose", usual);
        var changed = Of((Imprint, "Anna"), ("CREWTORCH_KEEP_RUNS", "77"), ("CREWTORCH_KEEP_SIDE_COPY_DAYS", "88"), ("CREWTORCH_STEAM_API_KEY", "TOPSECRET"));
        var (english, german) = (changed.Privacy("en")!.Html, changed.Privacy("de")!.Html);
        Assert.Contains("last 77 play sessions", english);
        Assert.Contains("88 days", english);
        Assert.Contains("Your name on Steam", english);
        Assert.DoesNotContain("The name you choose", english);
        Assert.Contains("letzten 77 Spielrunden", german);
        Assert.Contains("88 Tagen", german);
        Assert.Contains("Deinen Namen bei Steam", german);
        Assert.DoesNotContain("TOPSECRET", english + german);
    }

    /// <summary>When this fails, something new is stored. See whether Web/privacy-de.html and Web/privacy-en.html have to mention it, and then change the list.</summary>
    [Fact]
    public void Privacy_policy_knows_everything_that_is_stored()
    {
        static string Fields(Type type) => $"{type.Name}: " + string.Join(" ", type.GetProperties()
            .Where(p => p.GetMethod is { IsStatic: false }).Select(p => p.Name).Order(StringComparer.Ordinal));
        var stored = typeof(Database).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(Database).Namespace && (t.Name.EndsWith("Doc", StringComparison.Ordinal) || t == typeof(VersionEntry)))
            .OrderBy(t => t.Name, StringComparer.Ordinal).Select(Fields);
        Assert.Equal(
        [
            "ChunkDoc: Data GroupId Hash Id Size TouchedAt",
            "DeviceDoc: CreatedAt Id LastUsedAt Name SteamId TokenHash",
            "FileDoc: Chunks Path Sha256 Size",
            "GroupDoc: Id Members Name",
            "HandledDoc: By Head Id Session What",
            "InviteDoc: ExpiresAt GroupId Id",
            "LoginDoc: Challenge ExpiresAt Id Port SteamId",
            "MemberDoc: IsAdmin SteamId",
            "PictureDoc: Data Hash LookedAt SteamId",
            "SessionDoc: Host Id StartedAt",
            "UserDoc: DisplayName SteamId",
            "VersionDoc: Files GroupId Id TouchedAt WorldId",
            "VersionEntry: Author CreatedAt GameBuild Id Kind KindSince ParentId Pinned Progress RunId",
            "WorldDoc: Game GroupId Handled Head Id Name NameKey Revision Session Versions",
        ], stored);
    }
}

public sealed class WebPageTests(Mongo mongo) : IClassFixture<Mongo>, IDisposable
{
    readonly TestServer server = new(mongo.ConnectionString);

    public void Dispose() => server.Dispose();

    static async Task<string> Page(HttpResponseMessage answer, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, answer.StatusCode);
        Assert.Equal("text/html", answer.Content.Headers.ContentType?.MediaType);
        Assert.Contains("default-src 'none'", answer.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", answer.Headers.GetValues("Referrer-Policy").Single());
        return await answer.Content.ReadAsStringAsync();
    }

    [Theory]
    [InlineData("/", "Keep playing when the host is offline")]
    [InlineData("/invite", "You are invited")]
    public async Task Browser_shows_what_this_is(string path, string text) =>
        Assert.Contains(text, await Page(await server.Browser().GetAsync(path)));

    [Fact]
    public async Task Home_page_tells_nothing_about_the_crews()
    {
        var before = await server.Browser().GetStringAsync("/");
        var (anna, _, _, group) = await server.Friends();
        await anna.AddWorld(group);
        Assert.Equal(before, await server.Browser().GetStringAsync("/"));
    }

    [Fact]
    public async Task Pages_follow_the_language_of_the_browser()
    {
        using var mine = new TestServer(mongo.ConnectionString, ("CREWTORCH_IMPRINT", "Anna Example"));
        foreach (var path in new[] { "", "/invite", "/imprint", "/privacy" })
        {
            foreach (var (languages, expected) in new[]
            {
                ("de-AT,de;q=0.9,en;q=0.8", "de"), ("en-US,en;q=0.9,de;q=0.8", "en"), ("fr,en;q=0.2,de;q=0.7", "de"), ("fr", "en"), ("*", "en"), ("", "en"), ("nonsense;;q=x", "en"),
            })
            {
                var browser = mine.Browser();
                browser.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", languages);
                Assert.Contains($"<html lang=\"{expected}\">", await Page(await browser.GetAsync(path)));
                // Whoever chose a language keeps it.
                Assert.Contains("<html lang=\"de\">", await Page(await browser.GetAsync(path + "/de")));
                Assert.Contains("<html lang=\"en\">", await Page(await browser.GetAsync(path + "/en")));
            }
            Assert.Equal(HttpStatusCode.NotFound, (await mine.Browser().GetAsync(path + "/fr")).StatusCode);
            if (path is "" or "/invite") continue;
            Assert.Equal(HttpStatusCode.NotFound, (await server.Browser().GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await server.Browser().GetAsync(path + "/de")).StatusCode);
        }
    }

    [Theory]
    [InlineData("/v1/auth/callback?state=x", "Development")]
    [InlineData("/v1/auth/start?challenge=short&port=50000", "Development")]
    [InlineData("/v1/auth/start?port=none", "Development")]
    [InlineData("/v1/auth/callback?state=x", "Production")]
    [InlineData("/v1/auth/start?port=none", "Production")]
    [InlineData("/v1/auth/callback", "Production")]
    public async Task Failed_sign_in_ends_on_a_page(string address, string environment)
    {
        using var mine = new TestServer(mongo.ConnectionString, ("environment", environment), ("CREWTORCH_IMPRINT", "Anna"), ("CREWTORCH_PRIVACY", "Nothing"));
        var html = await Page(await mine.Browser().GetAsync(address), HttpStatusCode.BadRequest);
        Assert.Contains("Signing in did not work", html);
        Assert.Contains("start signing in again", html);
        Assert.Contains(">Impressum<", html);
        Assert.Contains(">Privacy policy<", html);

        var german = mine.Browser();
        german.DefaultRequestHeaders.Add("Accept-Language", "de");
        Assert.Contains("Die Anmeldung hat nicht geklappt", await Page(await german.GetAsync(address), HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Too_many_attempts_end_on_a_page_but_not_for_the_app()
    {
        var browser = server.Browser();
        for (var i = 0; i < AuthRoutes.AttemptsPerMinute; i++) await browser.GetAsync("/v1/auth/callback?state=x");
        Assert.Contains("Wait a minute", await Page(await browser.GetAsync("/v1/auth/callback?state=x"), HttpStatusCode.TooManyRequests));
        await IsProblem(await Exchange(browser), HttpStatusCode.TooManyRequests, Codes.TooManyRequests);
    }

    [Fact]
    public async Task Errors_for_the_app_stay_as_they_were()
    {
        await IsProblem(await Exchange(server.Browser()), HttpStatusCode.BadRequest, Codes.SignInFailed);
        var ben = await server.SignIn(TestServer.Ben);
        await IsProblem(await ben.Send(HttpMethod.Get, $"/v1/groups/{Guid.NewGuid()}/worlds"), HttpStatusCode.NotFound, Codes.NotFound);
    }

    static Task<HttpResponseMessage> Exchange(HttpClient app) =>
        app.PostAsJsonAsync("/v1/auth/token", new ExchangeCode("x", "x", "PC"), ProtocolJson.Default.ExchangeCode);

    static async Task IsProblem(HttpResponseMessage answer, HttpStatusCode status, string code)
    {
        Assert.Equal(status, answer.StatusCode);
        Assert.Equal("application/problem+json", answer.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, (await answer.Content.ReadFromJsonAsync(ProtocolJson.Default.Problem))!.Code);
    }
}
