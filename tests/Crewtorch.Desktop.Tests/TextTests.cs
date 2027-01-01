using System.Reflection;
using System.Text.RegularExpressions;
using Crewtorch.Client;
using Crewtorch.Core;
using Crewtorch.Desktop.Models;
using Crewtorch.Games.DirtTown;
using Crewtorch.Games.ScheduleOne;

namespace Crewtorch.Desktop.Tests;

public sealed partial class TextTests
{
    static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2027, 1, 2)));

    [Fact]
    public void Both_languages_have_the_same_texts_with_the_same_values()
    {
        Assert.Equal(Texts.English.Keys.Order(), Texts.German.Keys.Order());
        foreach (var key in Texts.English.Keys)
        {
            Assert.Equal((key, Values(Texts.English[key])), (key, Values(Texts.German[key])));
            Assert.NotEqual("", Texts.German[key]);
        }
    }

    [Fact]
    public void Every_sentence_of_the_client_and_the_games_is_translated()
    {
        var sentences = new[] { typeof(Say), typeof(DirtTownSentences), typeof(ScheduleOneSentences) }.SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static)).Select(f => (string)f.GetValue(null)!).ToList();
        Assert.True(sentences.Count > 50);
        Assert.All(sentences, s => Assert.True(Texts.German.Knows(s), s));
        Assert.All(sentences, s => Assert.Equal(Values(s), Values(Texts.German.Say(new(s)))));
    }

    /// <summary>The texts are read from the source, because the server builds them where they are needed.</summary>
    [Fact]
    public void Refusals_of_the_server_that_a_player_can_cause_are_translated()
    {
        var source = string.Concat(Directory.EnumerateFiles(Path.Combine(Repository, "src", "Crewtorch.Server"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).Select(File.ReadAllText));
        var refusals = Refusal().Matches(source).Select(m => m.Groups["text"].Value).ToList();
        Assert.True(refusals.Count > 10);
        Assert.All(refusals, r => Assert.True(Texts.German.Knows(r), r));
    }

    [Fact]
    public void Unknown_sentences_stay_english_and_inner_ones_are_translated_too()
    {
        Assert.Equal("Something new.", Texts.German.Say(new("Something new.")));
        Assert.Equal("Jemand hostet diesen Spielstand. (Ben)", Texts.German.Say(new(Say.RefusedBecauseOf, new Sentence("Somebody is hosting this save."), "Ben")));
        Assert.Equal("A file could not be used: {odd}", Texts.English.Say(new(Say.FileProblem, "{odd}")));
    }

    [Fact]
    public void Times_and_sizes_are_easy_to_read()
    {
        Assert.Equal("just now", Texts.English.Ago(Now.AddSeconds(-20), Now));
        Assert.Equal("vor 1 Minute", Texts.German.Ago(Now.AddMinutes(-1), Now));
        Assert.Equal("4 minutes ago", Texts.English.Ago(Now.AddMinutes(-4), Now));
        Assert.StartsWith("heute ", Texts.German.When(Now.AddHours(-2), Now));
        Assert.StartsWith("yesterday ", Texts.English.When(Now.AddHours(-14), Now));
        Assert.Contains("12", Texts.German.When(Now.AddDays(-5), Now));
        Assert.Equal("5 h 04 min", Texts.English.Played(new(5, 4, 59)));
        Assert.Equal("59 min", Texts.English.Played(new(0, 59, 59)));
        Assert.Equal($"1{Texts.German.Culture.NumberFormat.NumberDecimalSeparator}5 MB", Texts.German.Size(1536 * 1024));
    }

    [Theory]
    [InlineData("https://crew.example/invite#abc", "https://crew.example/", "abc", null)]
    [InlineData("https://crew.example/invite/de#abc", "https://crew.example/", "abc", null)]
    [InlineData("  crew.example ", "https://crew.example/", null, null)]
    [InlineData("crew.example:8443/invite#abc", "https://crew.example:8443/", "abc", null)]
    [InlineData("http://localhost:18080", "http://localhost:18080/", null, null)]
    [InlineData("http://crew.example", null, null, "needsHttps")]
    [InlineData("https://me:secret@crew.example", null, null, "badAddress")]
    [InlineData("ftp://crew.example", null, null, "badAddress")]
    [InlineData("file:///C:/x", null, null, "badAddress")]
    [InlineData("", null, null, "badAddress")]
    public void Server_is_found_in_a_link_or_an_address(string typed, string? server, string? invite, string? wrong)
    {
        var (link, problem) = ServerLink.Read(typed);
        Assert.Equal((server, invite, wrong), (link?.Server.ToString(), link?.Invite, problem));
    }

    [Theory]
    [InlineData("https://github.com/someone/crewtorch", "1.2.0", "https://github.com/someone/crewtorch/tree/v1.2.0")]
    [InlineData("https://github.com/someone/crewtorch/", "1.2.0-beta.1", "https://github.com/someone/crewtorch/tree/v1.2.0-beta.1")]
    [InlineData(null, "1.2.0", null)]
    public void Source_link_belongs_to_the_built_version(string? address, string version, string? link) =>
        Assert.Equal(link, Protocol.SourceLink.Of(address, version)?.ToString());

    static string Repository
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder!.FullName, "Crewtorch.slnx"))) folder = folder.Parent;
            return folder.FullName;
        }
    }

    static string Values(string text) => string.Join(",", Value().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order());

    [GeneratedRegex(@"\{(\d)")]
    private static partial Regex Value();

    [GeneratedRegex("""(?:=> \(4\d\d, |Codes\.(?:LastAdmin|InviteInvalid|InviteExpired|SignInFailed|GroupFull|NotAdmin|NotFound), )"(?<text>[^"]+)"(?!\s*\+)""")]
    private static partial Regex Refusal();
}

public sealed class AccountTests
{
    [Fact]
    public void Token_and_settings_survive_a_restart_and_the_token_is_not_readable()
    {
        if (!OperatingSystem.IsWindows()) return; // Windows encrypts the token for the current user.
        var pc = new Platform.WindowsPc();
        var root = Directory.CreateTempSubdirectory("crewtorch-desktop-").FullName;
        try
        {
            using (var folder = new ClientFolder(root))
            {
                Assert.Null(pc.SignedIn(folder));
                pc.Remember(folder, new("https://crew.example"), new("secret-token", "76561198000000001", null));
                folder.Settings = folder.Settings with { Language = "de", TellWhenFree = true };
            }
            Assert.All(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories), f => Assert.DoesNotContain("secret-token", File.ReadAllText(f)));
            using var again = new ClientFolder(root);
            Assert.Equal((new Uri("https://crew.example"), new SteamId(76561198000000001), "secret-token"), pc.SignedIn(again));
            Assert.True(again.Settings is { Language: "de", TellWhenFree: true });
        }
        finally { Directory.Delete(root, true); }
    }
}
