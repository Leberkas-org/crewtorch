using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Crewtorch.Protocol.Tests;

public class WebPageTests
{
    static readonly WebPage Sample = new("Ben & <b>Cleo</b>", "<main>Hello</main>") { Script = "let a = 1 < 2;\r\nlet b = 2;" };

    static string Inside(string html, string tag) => Regex.Match(html, $"<{tag}>(.*?)</{tag}>", RegexOptions.Singleline).Groups[1].Value;
    static string Hash(string text) => $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}'";

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", null, false)]
    [InlineData("https://github.com/someone/crewtorch/", "https://github.com/someone/crewtorch", true)]
    [InlineData("https://GitHub.com/someone/crewtorch", "https://github.com/someone/crewtorch", true)]
    [InlineData("https://codeberg.org/someone/crewtorch", "https://codeberg.org/someone/crewtorch", false)]
    [InlineData("https://notgithub.com/someone/crewtorch", "https://notgithub.com/someone/crewtorch", false)]
    [InlineData("https://github.com.example.org/crewtorch", "https://github.com.example.org/crewtorch", false)]
    public void Source_address_is_known_to_be_on_GitHub(string? address, string? plain, bool isOnGitHub)
    {
        var source = SourceLink.AddressOf(address);
        Assert.Equal(plain, source?.ToString());
        Assert.Equal(isOnGitHub, SourceLink.IsOnGitHub(source));
    }

    [Fact]
    public void Page_is_a_whole_document_in_the_look_of_Crewtorch()
    {
        var html = Sample.Html;
        Assert.StartsWith("<!doctype html>", html);
        Assert.Equal("Ben &amp; &lt;b&gt;Cleo&lt;/b&gt;", Inside(html, "title"));
        Assert.Contains("<main>Hello</main>", html);
        Assert.Contains("<link rel=\"icon\" type=\"image/svg+xml\" href=\"data:image/svg+xml;base64,", html);
        Assert.Contains("prefers-color-scheme:dark", html);
        Assert.Contains("class=\"brand\"", html);
    }

    [Fact]
    public void Only_the_styles_and_the_script_of_the_page_are_allowed()
    {
        var policy = Sample.Headers.Single(h => h.Name == "Content-Security-Policy").Value;
        // Browsers compute the hash after they have turned every line break into a single character.
        Assert.DoesNotContain('\r', Sample.Html);
        Assert.Contains("default-src 'none'", policy);
        Assert.Contains($"style-src {Hash(Inside(Sample.Html, "style"))};", policy);
        Assert.Contains($"script-src {Hash(Inside(Sample.Html, "script"))};", policy);
        Assert.DoesNotContain("unsafe", policy);

        var quiet = new WebPage("Title", "") { Script = null };
        Assert.DoesNotContain("<script", quiet.Html);
        Assert.DoesNotContain("script-src", quiet.Headers.Single(h => h.Name == "Content-Security-Policy").Value);
    }

    public static TheoryData<string> Pages => new(Sample.Html, WebPage.SignInWorked("en").Html, WebPage.SignInFailed("de").Html);

    [Theory]
    [MemberData(nameof(Pages))]
    public void Page_needs_nothing_from_elsewhere_and_no_forbidden_styles(string html)
    {
        Assert.DoesNotMatch(@"\ssrc=|url\((?!#)|@import|\sstyle=", html);
        Assert.All(Regex.Matches(html, @"<(?:link|use)[^>]*href=""([^""]*)""").Select(m => m.Groups[1].Value),
            address => Assert.Matches("^(#|data:)", address));
    }

    [Fact]
    public void End_of_a_sign_in_says_what_to_do()
    {
        Assert.Contains("You are signed in", WebPage.SignInWorked("en").Html);
        Assert.Contains("go back to Crewtorch", WebPage.SignInWorked("en").Html);
        Assert.Contains("Signing in did not work", WebPage.SignInFailed("en").Html);
        Assert.Contains("start signing in again", WebPage.SignInFailed("en").Html);
        Assert.Contains("Wait &lt;a&gt; minute.", WebPage.SignInFailed("en", "Wait <a> minute.").Html);
        Assert.Contains("Du bist angemeldet", WebPage.SignInWorked("de").Html);
        Assert.Contains("Die Anmeldung hat nicht geklappt", WebPage.SignInFailed("de").Html);
        Assert.Contains("<html lang=\"de\">", WebPage.SignInFailed("de").Html);
    }

    [Theory]
    [InlineData("de", "de")]
    [InlineData("DE-at,de;q=0.9,en;q=0.8", "de")]
    [InlineData("en-US,en;q=0.9,de;q=0.8", "en")]
    [InlineData("fr,en;q=0.2,de;q=0.7", "de")]
    [InlineData("de;q=0,fr", "en")]
    [InlineData("den", "en")]
    [InlineData("*", "en")]
    [InlineData("nonsense;;q=x", "en")]
    [InlineData("", "en")]
    [InlineData(null, "en")]
    public void Language_is_the_one_the_browser_prefers(string? header, string language) => Assert.Equal(language, WebPage.LanguageFor(header));
}
