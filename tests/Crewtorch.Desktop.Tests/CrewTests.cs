using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crewtorch.Client.Tests;
using Crewtorch.Core;
using Crewtorch.Desktop.Models;
using Crewtorch.Desktop.Views;
using Crewtorch.Protocol;
using Crewtorch.Server.Tests;

namespace Crewtorch.Desktop.Tests;

public sealed class MemberTests
{
    static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2027, 1, 2)));
    static readonly Player Anna = new("1", "Anna"), Ben = new("2", "Ben"), Nobody = new("76561198000000009");

    static World Save(string name, Player lastPlayedBy, int daysAgo, Hosting? hosting = null) => new(Guid.NewGuid(), Guid.Empty, name, "dirt-town",
        new(Guid.NewGuid(), lastPlayedBy, Now, "1", [], VersionKind.Run, false), lastPlayedBy, Now.AddDays(-daysAgo), hosting);

    static Hosting By(Player host, HostActivity activity, int? players = null) => new(Guid.NewGuid(), host, Now, activity, players);

    public static TheoryData<string, string?, bool, bool> Cases => new()
    {
        { "hosting", "Hosting Valley", true, false },
        { "three players", "Hosting Valley, 3 players", true, false },
        { "offline", "Hosting Valley, but offline", true, true },
        { "no connection", "Last played Valley, " + Texts.English.When(Now.AddDays(-5), Now), false, false },
        { "last played", "Last played Motel, " + Texts.English.When(Now.AddDays(-2), Now), false, false },
        { "nothing", null, false, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Row_says_what_a_member_plays(string what, string? text, bool holdsTorch, bool isGone)
    {
        ImmutableList<World> saves = what switch
        {
            "hosting" => [Save("Valley", Anna, 1, By(Ben, HostActivity.Idle))],
            "three players" => [Save("Valley", Anna, 1, By(Ben, HostActivity.Playing, 3))],
            "offline" => [Save("Valley", Anna, 1, By(Ben, HostActivity.Offline))],
            "no connection" => [Save("Valley", Ben, 5, By(Ben, HostActivity.Playing))],
            "last played" => [Save("Valley", Ben, 5), Save("Motel", Ben, 2)],
            _ => [Save("Valley", Anna, 1)],
        };
        var row = MemberRow.Of(new(Ben, false), isMe: false, saves, isOnline: what != "no connection", Texts.English, Now);
        Assert.Equal((holdsTorch, isGone, "B", "Ben"), (row.HoldsTorch, row.IsGone, row.Initial, row.Name));
        Assert.Equal(text, row.What);
    }

    [Fact]
    public void Row_marks_admins_the_player_and_members_without_a_name()
    {
        var me = MemberRow.Of(new(Anna, true), isMe: true, [], true, Texts.English, Now);
        Assert.Equal(("Anna (you)", true), (me.Name, me.IsAdmin));
        var added = MemberRow.Of(new(Nobody, false), isMe: false, [], true, Texts.English, Now);
        Assert.Equal((Nobody.SteamId, "No name yet", false), (added.Name, added.What, added.IsAdmin));
    }

    static Group Crew(params ulong[] ids) => new(Guid.Empty, "Diggers", [.. ids.Select(i => new Member(new(i.ToString()), false))], 0, 1);

    [Fact]
    public void Everybody_in_a_crew_has_a_color_of_their_own()
    {
        const ulong first = 76561198000000001;
        var all = Enumerable.Range(0, FaceColors.All.Length).Select(i => first + (ulong)i).ToArray();
        Assert.Equal(all.Length, FaceColors.Of(Crew(all)).Values.Distinct().Count());
        Assert.Equal(all.Length + 5, FaceColors.Of(Crew([.. all, .. Enumerable.Range(100, 5).Select(i => first + (ulong)i)])).Count);

        // Whoever joins later changes nothing for the others.
        var before = FaceColors.Of(Crew(all[..4]));
        var after = FaceColors.Of(Crew(all));
        Assert.All(before, c => Assert.Same(c.Value, after[c.Key]));
        // Friends of different crews usually do not get the same few colors.
        Assert.True(Enumerable.Range(0, 200).Select(i => FaceColors.Of(Crew(first + (ulong)i)).Values.Single()).GroupBy(c => c).Max(g => g.Count()) < 40);
    }

    [Fact]
    public void White_letters_are_readable_on_every_color() =>
        Assert.All(FaceColors.All, c => Assert.True(AppTests.Contrast(c, Avalonia.Media.Brushes.White) >= 4.5, c.ToString()));

    [Theory]
    [InlineData(89, false)]
    [InlineData(90, true)]
    [InlineData(130, true)]
    public void Storage_warns_from_90_percent(long used, bool isAlmostFull)
    {
        var storage = new StorageUse(used, 100, Texts.English);
        Assert.Equal((isAlmostFull, Math.Min(used, 100)), (storage.IsAlmostFull, storage.Percent));
    }
}

/// <summary>The page of a crew in the real window, with a real server.</summary>
public sealed class CrewTests(Mongo mongo) : IClassFixture<Mongo>, IAsyncLifetime
{
    TestServer server = null!;
    TestPc anna = null!, ben = null!;
    World shared = null!;
    Guid group;

    public async Task InitializeAsync()
    {
        server = new(mongo.ConnectionString);
        var (a, b, _, g) = await server.Friends();
        (group, anna, ben) = (g, new(server, a), new(server, b));
        shared = await a.AddWorld(group);
    }

    public async Task DisposeAsync()
    {
        await anna.DisposeAsync();
        await ben.DisposeAsync();
        await server.DisposeAsync();
    }

    static Task With(TestPc pc, Func<TestApp, Task> test) => Ui.Run(async () =>
    {
        await using var app = await TestApp.Start(pc);
        await app.Until(() => app.Model.State.HasSnapshot && app.Model.IsOnline, "connected");
        await test(app);
    });

    static CrewsModel Page(TestApp app) => (CrewsModel)app.Model.Page;
    static IEnumerable<string> Menu(TestApp app) => app.Model.CrewLinks.Select(l => l.Name);
    static T Form<T>(TestApp app) where T : PageModel => Assert.IsType<T>(app.Model.Question?.Form);
    static T Find<T>(TestApp app) where T : Control => app.Window.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible);

    [Fact]
    public Task Crews_are_in_the_side_menu_when_there_are_several() => With(ben, async app =>
    {
        await app.Click("Crew");
        Assert.Equal("Diggers", Page(app).Crew!.Name);
        Assert.Empty(app.Model.CrewLinks);

        var second = await anna.Friend.Post<Group>("/v1/groups", new CreateGroup("Night shift"));
        await anna.Friend.Post<Group>($"/v1/groups/{second.Id}/members", new AddMember(ben.Friend.SteamId));
        await app.Until(() => app.Model.CrewLinks.Count == 2, "both crews");
        Assert.Equal(["Diggers", "Night shift"], Menu(app));
        Assert.Equal("Diggers", Page(app).Crew!.Name); // Nobody has chosen the new one.
        var link = app.Model.CrewLinks[1];
        await app.Click("Night shift");
        Assert.Equal("Night shift", Page(app).Crew!.Name);
        Assert.Equal([false, true], app.Model.CrewLinks.Select(l => l.IsHere));
        Assert.Same(link, app.Model.CrewLinks[1]);
        app.Window.Shoot("crew-two");

        // It is remembered, until it is gone.
        await app.Click("Settings");
        Assert.All(app.Model.CrewLinks, l => Assert.False(l.IsHere));
        await app.Click("Crew");
        Assert.Equal("Night shift", Page(app).Crew!.Name);
        await anna.Friend.Delete($"/v1/groups/{second.Id}/members/{ben.Friend.SteamId}");
        await app.Until(() => Page(app).Crew?.Name == "Diggers" && app.Model.CrewLinks.IsEmpty, "back in the first crew");
        await anna.Friend.Delete($"/v1/groups/{group}/members/{ben.Friend.SteamId}");
        await app.Until(() => Page(app).Crew is null && app.Window.Shown().Contains("You are not in a crew yet"), "in no crew");
    });

    [Fact]
    public Task Host_is_on_top_with_the_torch() => With(anna, async app =>
    {
        await app.Click("Crew");
        var rows = Page(app).Crew!.Members;
        Assert.Equal("Anna (you)", rows[0].Name);
        await ben.Friend.Host(shared);
        await app.Until(() => Page(app).Crew!.Members[0] is { Name: "Ben", HoldsTorch: true }, "Ben holds the torch");
        Assert.StartsWith("Hosting Our valley", Page(app).Crew!.Members[0].What);
        app.Window.Shoot("crew-hosting");
        anna.Cable.Unplug();
        await app.Until(() => !app.Model.IsOnline && !Page(app).Crew!.Members.Any(m => m.HoldsTorch), "nobody is shown as host");
        Assert.Equal(3, Page(app).Crew!.Members.Count);
    });

    [Fact]
    public Task Invite_link_is_new_every_time_and_copied_with_a_click() => With(anna, async app =>
    {
        string? copied = null;
        app.Model.Copy = text => { copied = text; return Task.CompletedTask; };
        await app.Click("Crew");
        await app.Click("Invite a friend");
        var form = Form<InviteModel>(app);
        Assert.Null(copied);
        Assert.Contains(app.Window.Shown(), t => t.Contains("once and for 7 days"));
        await app.Until(() => app.Window.FocusManager?.GetFocusedElement() is TextBox, "the link is chosen");
        var box = Assert.IsType<TextBox>(app.Window.FocusManager!.GetFocusedElement());
        Assert.Equal(form.Link, box.Text);
        for (var i = 0; i < 12; i++)
        {
            app.Window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(app.Window.FindControl<Border>("Shade")!.IsVisualAncestorOf((Control)app.Window.FocusManager.GetFocusedElement()!));
        }
        await app.Click("Copy link");
        Assert.StartsWith("https://crew.example/invite#", copied);
        Assert.Equal("Copied ✓", form.Copy.Label);
        Assert.NotNull(app.Window.Button("Copied ✓"));
        app.Window.Shoot("dialog-invite");

        await app.Until(() => form.Copy.Label == "Copy link", "can be copied again");
        await app.Click("Close");

        await app.Click("Invite a friend");
        Assert.NotEqual(copied, Form<InviteModel>(app).Link);
    });

    static IEnumerable<FaceIcon> Faces(TestApp app)
    {
        Dispatcher.UIThread.RunJobs();
        return app.Window.GetVisualDescendants().OfType<FaceIcon>().Where(f => f.IsEffectivelyVisible);
    }

    static bool HasPicture(TestApp app, string initial) => Faces(app).Single(f => f.Initial == initial).HasPicture;

    /// <summary>Somebody signs in again, so the server looks at Steam.</summary>
    async Task ShowOnSteam(ulong player, byte[] image)
    {
        server.Steam.Show(player, image);
        await server.SignIn(player);
    }

    [Fact]
    public Task Pictures_are_shown_everywhere_and_without_a_connection() => With(anna, async app =>
    {
        await ShowOnSteam(TestServer.Ben, FakeSteam.Landscape);
        await ben.Friend.Host(shared);
        await app.Until(() => HasPicture(app, "B"), "the picture on the saves");
        Assert.False(HasPicture(app, "C"));
        app.Window.Shoot("pictures-saves");
        await app.Click("Crew");
        Assert.True(HasPicture(app, "B"));
        foreach (var look in new[] { "light", "dark" })
        {
            app.Model.Paint(look);
            app.Window.Shoot("pictures-crew-" + look);
        }
        Assert.Single(anna.Cable.Sent, s => s.Contains("/v1/pictures/"));

        await app.Stop();
        app.Begin(isOffline: true);
        await app.Until(() => Faces(app).Any(), "the saves without a connection");
        Assert.True(HasPicture(app, "B"));
    });

    [Fact]
    public Task Letter_is_shown_for_a_damaged_picture() => With(anna, async app =>
    {
        // Starts like a picture, so the server cannot know better.
        await ShowOnSteam(TestServer.Ben, [.. FakeSteam.Landscape[..8], 1, 2, 3]);
        await app.Until(() => app.Model.PictureOf(app.Model.State.Groups[0].Members[1].Player) is not null, "the file");
        Assert.False(HasPicture(app, "B"));
        Assert.Null(app.Model.Notice);
        Assert.Contains("B", app.Window.Shown());
    });

    [Fact]
    public Task Server_without_pictures_is_no_problem() => With(anna, async app =>
    {
        anna.Cable.Fails = r => r.RequestUri!.AbsolutePath.Contains("/pictures/");
        await ShowOnSteam(TestServer.Ben, FakeSteam.Landscape);
        await app.Until(() => app.Model.State.Groups[0].Members[1].Player.Picture is not null, "the name of the picture");
        await app.Click("Crew");
        Assert.False(HasPicture(app, "B"));
        Assert.Null(app.Model.Notice);
        // The next change tries again.
        anna.Cable.Fails = _ => false;
        await anna.Friend.Put($"/v1/groups/{group}", new CreateGroup("Night shift"));
        await app.Until(() => HasPicture(app, "B"), "the picture");
    });

    [Fact]
    public Task Member_is_added_to_another_crew_from_the_menu() => With(anna, async app =>
    {
        await app.Click("Crew");
        IEnumerable<string> Offered(string name) => Page(app).Crew!.Members.Single(m => m.Name == name).Acts.Select(a => a.Label);
        Assert.Equal(["Make admin", "Remove"], Offered("Ben"));
        var second = await anna.Friend.Post<Group>("/v1/groups", new CreateGroup("Night shift"));
        await app.Until(() => Offered("Ben").Contains("Add to Night shift"), "offered");
        await Page(app).Crew!.Members.Single(m => m.Name == "Ben").Acts.Single(a => a.Label == "Add to Night shift").Command.ExecuteAsync(null);
        Assert.Equal("Ben is now in Night shift.", app.Model.Notice);
        await app.Until(() => !Offered("Ben").Contains("Add to Night shift"), "not offered twice");
        Assert.Contains("Add to Night shift", Offered("Cleo"));
        await Patient.Until(() => ben.Client.State.Groups.Any(g => g.Id == second.Id), "Ben is in without a link");
    });

    [Fact]
    public Task Only_crews_where_the_player_is_an_admin_are_offered() => With(ben, async app =>
    {
        var second = await anna.Friend.Post<Group>("/v1/groups", new CreateGroup("Night shift"));
        await anna.Friend.Post<Group>($"/v1/groups/{second.Id}/members", new AddMember(ben.Friend.SteamId));
        await app.Click("Crew");
        await app.Until(() => app.Model.CrewLinks.Count == 2, "both crews");
        Assert.All(Page(app).Crew!.Members, m => Assert.False(m.HasActs));
        await anna.Friend.Put($"/v1/groups/{second.Id}/members/{ben.Friend.SteamId}", new SetRole(true));
        await app.Until(() => Page(app).Crew!.Members.Single(m => m.Name == "Cleo").HasActs, "offered");
        // In this crew Ben is still a normal member.
        Assert.Equal(["Add to Night shift"], Page(app).Crew!.Members.SelectMany(m => m.Acts).Select(a => a.Label));
    });

    [Fact]
    public Task Another_crew_is_joined_or_created_in_a_dialog_and_then_shown() => With(anna, async app =>
    {
        await app.Click("Crew");
        await app.Until(() => app.Window.Button("Join or create another crew") is not null, "may create a crew");
        await app.Click("Join or create another crew");
        var form = Form<JoinModel>(app);
        form.Link = "https://crew.example/invite#used";
        await app.Click("Join");
        Assert.Contains("does not work", form.WrongLink);
        Assert.Equal("https://crew.example/invite#used", form.Link);
        app.Window.Shoot("dialog-join");
        form.Name = "Night shift";
        await app.Click("Create crew");
        await app.Until(() => !app.Model.HasQuestion && Page(app).Crew?.Name == "Night shift", "new crew is shown");
    });

    [Fact]
    public Task Who_may_not_create_a_crew_is_not_told_about_it() => With(ben, async app =>
    {
        int Asked() => ben.Cable.Sent.Count(s => s == "GET /v1/me");
        var before = Asked();
        await app.Click("Crew");
        await app.Until(() => Asked() > before && ben.Cable.Running == 0, "knows what is allowed");
        await app.Until(() => app.Window.Button("Join another crew") is not null, "may join one");
        await ben.Friend.Delete($"/v1/groups/{group}/members/{ben.Friend.SteamId}");
        await app.Until(() => Page(app).Crew is null && app.Window.Shown().Contains("You are not in a crew yet"), "in no crew");
        Assert.DoesNotContain(app.Window.Shown(), t => t.Contains("create", StringComparison.OrdinalIgnoreCase));
        await app.Click("Saves");
        await app.Until(() => app.Window.Shown().Contains("You are not in a crew yet"), "the same on the other page");
        Assert.DoesNotContain(app.Window.Shown(), t => t.Contains("create", StringComparison.OrdinalIgnoreCase));
    });

    [Fact]
    public Task Owner_without_a_crew_may_create_one_on_both_pages() => Ui.Run(async () =>
    {
        foreach (var friend in new[] { ben.Friend.SteamId, TestServer.Cleo.ToString() }) await anna.Friend.Put($"/v1/groups/{group}/members/{friend}", new SetRole(true));
        await anna.Friend.Delete($"/v1/groups/{group}/members/{anna.Friend.SteamId}");
        await using var app = await TestApp.Start(anna);
        await app.Until(() => app.Window.Button("Create crew") is not null, "on the page of the saves");
        await app.Click("Crew");
        await app.Until(() => app.Window.Button("Create crew") is not null, "on the page of the crew");
        app.Window.Shoot("no-crew-owner");
    });

    [Fact]
    public Task Only_admin_sees_why_leaving_is_not_possible() => With(anna, async app =>
    {
        await app.Click("Crew");
        var crew = Page(app).Crew!;
        Assert.Equal(["Rename crew", "Leave crew"], crew.Acts.Select(a => a.Label));
        Assert.Equal((false, "Make somebody else admin first."), (crew.Acts[1].IsEnabled, crew.Acts[1].Why));
        Assert.Empty(crew.Members.Single(m => m.Name == "Anna (you)").Acts);

        Dispatcher.UIThread.RunJobs();
        var button = Find<MoreButton>(app);
        var items = ((MenuFlyout)button.Flyout!).Items.Cast<MenuItem>().ToList();
        Assert.Equal(2, items.Count);
        button.Flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        Assert.True(items[0].IsEffectivelyEnabled);
        Assert.False(items[1].IsEffectivelyEnabled);
        app.Window.Shoot("crew-menu");
        button.Flyout.Hide();

        await crew.Members.Single(m => m.Name == "Ben").Acts.Single(a => a.Label == "Make admin").Command.ExecuteAsync(null);
        await app.Until(() => crew.Acts[1].IsEnabled, "may leave now");
    });

    [Fact]
    public Task New_name_of_the_crew_reaches_everybody() => With(anna, async app =>
    {
        await app.Click("Crew");
        await Page(app).Crew!.Acts[0].Command.ExecuteAsync(null);
        var form = Form<RenameCrewModel>(app);
        Assert.Equal("Diggers", form.Name);
        app.Window.Shoot("dialog-rename");
        form.Name = " ";
        await app.Click("Save name");
        Assert.NotNull(form.Wrong);
        form.Name = "Deep diggers";
        await app.Click("Save name");
        Assert.False(app.Model.HasQuestion);
        await app.Until(() => Page(app).Crew!.Name == "Deep diggers", "renamed");
        await Patient.Until(() => ben.Client.State.Groups.Single().Name == "Deep diggers", "Ben sees it");
    });

    [Fact]
    public Task Storage_includes_what_was_uploaded_later() => With(anna, async app =>
    {
        long Known() => app.Model.State.Groups.Single().UsedBytes;
        var before = Known();
        var session = await ben.Friend.Host(shared);
        var head = await ben.Friend.Play(shared, session, shared.Head.Id, new string('x', 5000));
        await app.Click("Crew");
        await app.Until(() => Page(app).Crew!.Storage.Used >= before + 1000, "first upload counts");
        Assert.Equal(before, Known()); // The server does not send it by itself.
        var first = Page(app).Crew!.Storage.Used;
        await ben.Friend.Play(shared, session, head, string.Concat(Enumerable.Range(0, 5000)));
        await app.Until(() => Page(app).Crew!.Storage.Used != first, "second upload counts while the page is open");

        var crew = app.Model.State.Groups.Single();
        Assert.DoesNotContain(app.Window.Shown(), t => t.StartsWith("Almost full"));
        Page(app).Crew!.ShowStorage(crew with { UsedBytes = crew.LimitBytes / 100 * 95 });
        Assert.Contains(app.Window.Shown(), t => t.StartsWith("Almost full"));
        app.Window.Shoot("crew-full");
    });

    [Fact]
    public Task Faces_leave_no_gap_when_nobody_holds_the_torch() => With(anna, async app =>
    {
        await app.Until(() => app.Model.Worlds.Any(w => w.World is not null), "save");
        Dispatcher.UIThread.RunJobs();
        var line = Find<CrewLine>(app);
        var height = line.Bounds.Height;
        Assert.InRange(height, 34, 42);
        await ben.Friend.Host(shared);
        await app.Until(() => { Dispatcher.UIThread.RunJobs(); return line.Bounds.Height > height + 10; }, "room for the torch");
    });
}
