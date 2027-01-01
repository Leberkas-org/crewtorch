using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Crewtorch.Client.Files;
using Crewtorch.Client.Tests;
using Crewtorch.Client.Worlds;
using Crewtorch.Core;
using Crewtorch.Desktop.Models;
using Crewtorch.Desktop.Views;
using Crewtorch.Protocol;
using Crewtorch.Server.Tests;
using Microsoft.AspNetCore.WebUtilities;

namespace Crewtorch.Desktop.Tests;

/// <summary>Uses the real window, the real client and a real server. Only the game, Steam and the screen are fake.</summary>
public sealed class AppTests(Mongo mongo) : IClassFixture<Mongo>, IAsyncLifetime
{
    TestServer server = null!;
    TestPc anna = null!, ben = null!;
    World shared = null!;
    Guid group, world;

    public async Task InitializeAsync()
    {
        server = new(mongo.ConnectionString);
        var (a, b, _, g) = await server.Friends();
        (group, anna, ben) = (g, new(server, a), new(server, b));
        TestFolder.Write(anna.InGame(), TestFolder.Save(100, "start"));
        shared = await anna.Client.AddWorld(group, "Our valley", anna.Game, anna.Game.FindSaves(anna.Player)!.Single(), _ => { }, default);
        world = shared.Id;
        File.Delete(anna.InGame());
    }

    public async Task DisposeAsync()
    {
        await anna.DisposeAsync();
        await ben.DisposeAsync();
        await server.DisposeAsync();
    }

    /// <summary>Ben is a normal member, Anna is the admin.</summary>
    Task With(TestPc pc, Func<TestApp, Task> test) => Ui.Run(async () =>
    {
        await using var app = await TestApp.Start(pc);
        await app.Until(() => app.Model.State.HasSnapshot && app.Model.Worlds.Any(w => w.World is not null), "connected");
        await test(app);
    });

    /// <summary>Not on the UI thread. What waits for this clock would go on there and get stuck when the test ends.</summary>
    Task Pass(TimeSpan time) => Task.Run(() => server.Clock.Advance(time));

    async Task<World> Now() => await anna.Friend.Look(shared);

    [Fact]
    public Task Evening_from_host_to_stop_hosting() => With(ben, async app =>
    {
        await app.Click("Host");
        await app.Shows("Ready to play");
        Assert.Contains("first Valley entry", app.World.Text);
        Assert.Empty(app.Pc.Opened); // Nothing starts without a click.
        await app.Click("Start Dirt Town");
        Assert.Equal("steam://rungameid/5275590", app.Pc.Opened.Single().ToString());

        ben.Play.Start();
        await app.Shows("You are playing, 2 players");
        Assert.False(app.Window.Button("Stop hosting")!.IsEffectivelyEnabled);
        await Pass(TimeSpan.FromSeconds(1));
        ben.Save(200, "ben");
        await app.Until(() => !app.World.Status.HasUnsentSave && app.World.World!.Head.Progress == 200, "uploaded");
        ben.Play.Close();

        await app.Until(() => app.Model.HasQuestion, "asked after the game was closed");
        Assert.Equal("Done hosting Our valley?", app.Model.Question!.Title);
        Assert.Contains(app.Toasts, t => t.Title == "Done hosting Our valley?");
        app.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.False(app.Model.HasQuestion);
        await ben.Play.Looks();
        Assert.NotNull((await Now()).Hosting); // No answer is not a yes.
        Assert.Equal("You are still hosting", app.World.Title);

        await app.Click("Stop hosting");
        await app.Click("Keep hosting");
        Assert.NotNull((await Now()).Hosting);
        await app.Click("Stop hosting");
        await app.Click("Stop hosting"); // Now the one in the question.
        await app.Shows("Nobody is hosting");
        Assert.Null((await Now()).Hosting);
    });

    [Fact]
    public Task Takeover_names_the_host_and_can_be_cancelled() => With(ben, async app =>
    {
        await anna.Host(world);
        await app.Until(() => app.World.World?.Hosting is not null, "sees Anna");
        await anna.StopApp();
        await ben.Passes(server, () => app.Model.IsOnline && app.World.Title == "Anna is hosting but offline");
        await app.Click("Take over");
        var question = app.Model.Question!;
        Assert.Equal("Take over from Anna?", question.Title);
        Assert.Contains("last online", question.Texts[0]);
        Assert.Contains("progress is not included", question.Texts[0]);
        var before = (await Now()).Hosting!.SessionId;
        await app.Click("Wait for Anna");
        Assert.False(app.Model.HasQuestion);
        Assert.Equal(before, (await Now()).Hosting!.SessionId);

        await app.Click("Take over");
        await app.Click("Take over");
        await app.Shows("Ready to play");
        Assert.Equal(ben.Friend.SteamId, (await Now()).Hosting!.Host.SteamId);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Mismatch_shows_both_versions_and_waits_for_a_choice(bool push) => With(anna, async app =>
    {
        await app.Click("Host");
        await app.Shows("Ready to play");
        anna.Play.Start();
        await app.Until(() => app.World.Status.Phase == Phase.Playing, "playing");
        anna.Cable.Unplug();
        anna.Save(250, "anna offline");
        await app.Until(() => app.World.Status.HasUnsentSave && !app.Model.IsOnline, "offline");
        Assert.Contains("cannot be reached", app.World.Text);
        await ben.SeesHostOffline(world, server);
        await ben.Ask(world, new Wish.TakeOver((await ben.Friend.Look(shared)).Hosting!.SessionId));
        await ben.Until(world, Phase.Ready);
        ben.Play.Start();
        ben.Save(300, "ben");
        await ben.Until(world, s => s.World!.Head.Progress == 300, "Ben's save is there");
        anna.Play.Close();
        anna.Cable.Plug();
        await app.Shows("There are two versions");
        await app.Until(() => app.Toasts.Any(t => t.Title == "Our valley needs your decision"), "told");

        await app.Click("Decide now");
        var cards = app.Model.Question!.Versions!;
        Assert.Equal(["Your version", "Version of Ben"], cards.Select(c => c.Title));
        Assert.False(cards[0].Choose.IsEnabled); // Ben is still hosting.
        Assert.Equal("Possible as soon as Ben stops hosting.", cards[0].Why);
        app.Window.Shoot("two-busy");
        await app.Click("Decide later");
        Assert.Equal("There are two versions", app.World.Title);
        Assert.Equal(300, (await Now()).Head.Progress);

        // The same question is open after an update of the app.
        await app.Stop();
        app.Updates.Ready = "9.9.9";
        app.Begin(isOffline: true);
        await app.Shows("There are two versions");
        Assert.Equal(("Our valley", "Dirt Town"), (app.World.Name, app.World.GameName));
        Assert.Equal(["A", "B", "C"], app.World.Crew.Select(m => m.Initial));
        Assert.False(app.Model.IsOnline);
        await app.Model.FindUpdate();
        await app.Until(() => app.Model.HasQuestion, "asked about the update"); // It comes after the first look at the save.
        await app.Click("At the next start"); // An open decision can wait, so it does not block an update.
        app.Window.Shoot("two-offline");
        await app.Click("Decide now");
        Assert.False(app.Model.HasQuestion);
        Assert.Contains("cannot be reached", app.Model.Notice);
        anna.Cable.Plug();
        ben.Play.Close();
        await ben.Until(world, Phase.Ready);
        await ben.Ask(world, new Wish.HandBack());
        await app.Until(() => app.World.Status.World is { Hosting: null }, "Ben has finished");
        await app.Click("Decide now");
        await app.Click(push ? "Use my version" : "Keep the version of Ben");
        await app.Shows("Nobody is hosting");
        Assert.Equal(push ? 250 : 300, (await Now()).Head.Progress);
        Assert.Equal(3, (await anna.Friend.History(shared)).Count);
    });

    [Fact]
    public Task Another_save_in_the_slot_is_never_uploaded_without_an_answer() => With(anna, async app =>
    {
        await app.Click("Host");
        await app.Shows("Ready to play");
        anna.Play.Save(anna.InGame(), TestFolder.Save(3, "my new world", mark: 99));
        await app.Shows("Your decision is needed");
        await app.Click("Decide now");
        Assert.Equal("Is this still Our valley?", app.Model.Question!.Title);
        app.Window.Shoot("question-wrong");
        await app.Click("Decide later");
        await anna.Play.Looks();
        Assert.Equal(100, (await Now()).Head.Progress);
        await app.Click("Decide now");
        await app.Click("No, it is my own save");
        await app.Shows("Ready to play");
        Assert.Equal(TestFolder.Save(3, "my new world", mark: 99), File.ReadAllBytes(anna.InGame()));
        Assert.True(File.Exists(anna.InGame("valley.2.save")));
    });

    [Fact]
    public Task Older_game_is_a_question_and_not_a_surprise() => With(ben, async app =>
    {
        ben.Play.InstalledBuild = "50";
        await app.Click("Host");
        await app.Shows("Your decision is needed");
        await app.Click("Decide now");
        await app.Click("Close");
        Assert.False(File.Exists(ben.InGame()));
        await app.Click("Decide now");
        await app.Click("Place it anyway");
        await app.Shows("Ready to play");
    });

    [Fact]
    public Task Signs_in_with_an_invite_link_and_a_name() => Ui.Run(async () =>
    {
        const ulong dario = 76561198000000004;
        var invite = await anna.Friend.Post<Invite>($"/v1/groups/{group}/invites");
        await using var app = await TestApp.Start(new(server, await server.SignIn(dario)), isSignedIn: false);
        app.Pc.OnOpen = page => _ = Browser(page, dario);
        var address = app.Window.GetVisualDescendants().OfType<TextBox>().First(b => b.IsEffectivelyVisible);
        address.Focus();
        app.Window.KeyTextInput("http://crew.example");
        await app.Click("Sign in with Steam");
        Assert.Contains(app.Window.Shown(), t => t.Contains("https"));
        app.Window.Shoot("sign-in");

        address.SelectAll();
        app.Window.KeyTextInput("http://localhost/invite" + new Uri(invite.Url).Fragment);
        await app.Click("Sign in with Steam");
        await app.Until(() => app.Model.Page is SignInModel { AsksName: true }, "asks for the name");
        app.Window.GetVisualDescendants().OfType<TextBox>().First(b => b.IsEffectivelyVisible).Text = "Dario";
        app.Window.Shoot("name");
        await app.Click("Continue");
        await app.Until(() => app.Model.Worlds.Any(w => w.Name == "Our valley"), "sees the crew");
        Assert.Equal(app.Model.Overview, app.Model.Page);
        await app.Until(() => app.World.Crew.Any(m => m.Name == "Dario"), "has a name");
    });

    async Task Browser(Uri page, ulong player)
    {
        using var local = new HttpClient();
        var browser = server.Browser();
        var steam = (await browser.GetAsync(page.PathAndQuery)).Headers.Location!;
        var back = await browser.GetAsync(QueryHelpers.AddQueryString("/v1/auth/callback?state=" + TestServer.StateOf(steam), FakeSteam.SignIn(steam.ToString(), player)));
        await local.GetStringAsync(back.Headers.Location);
    }

    [Fact]
    public Task Cancelled_sign_in_can_be_started_again() => Ui.Run(async () =>
    {
        await using var app = await TestApp.Start(new(server, ben.Friend), isSignedIn: false);
        ((SignInModel)app.Model.Page).Address = "http://localhost";
        await app.Click("Sign in with Steam");
        await app.Until(() => app.Pc.Opened.Count == 1, "browser opened");
        app.Window.Shoot("waiting");
        await app.Click("Cancel");
        await app.Until(() => app.Window.Button("Sign in with Steam") is not null, "back at the start");
        Assert.Null(app.Pc.Account);
    });

    [Fact]
    public Task Admin_manages_the_crew() => With(anna, async app =>
    {
        await app.Click("Crew");
        var crew = ((CrewsModel)app.Model.Page).Crew!;
        Assert.Equal(["Anna (you)", "Ben", "Cleo"], crew.Members.Select(m => m.Name).Order());
        app.Window.Shoot("crew");
        await app.Click("Invite a friend");
        var link = ((InviteModel)app.Model.Question!.Form!).Link;
        await app.Click("Close");
        Assert.Equal("Dave", (await (await server.SignIn(76561198000000005, "Dave")).Post<Group>("/v1/invites/use", new UseInvite(link[(link.IndexOf('#') + 1)..]))).Members.Single(m => m.Player.DisplayName == "Dave").Player.DisplayName);
        await app.Until(() => crew.Members.Count == 4, "Dave is in");

        MemberRow Row(string name) => crew.Members.Single(m => m.Name == name);
        async Task Do(string name, string act) => await Row(name).Acts.Single(a => a.Label == act).Command.ExecuteAsync(null);
        await Do("Ben", "Make admin");
        await app.Until(() => Row("Ben").IsAdmin, "Ben is an admin");
        await Do("Cleo", "Remove");
        Assert.Equal("Remove Cleo from the crew?", app.Model.Question!.Title);
        await app.Until(() => app.Window.FocusManager?.GetFocusedElement() is Button { Content: "Cancel" }, "the harmless button is chosen");
        app.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null); // Closes the question and removes nobody.
        await app.Until(() => !app.Model.HasQuestion, "closed");
        Assert.Equal(4, crew.Members.Count);
        await Do("Cleo", "Remove");
        await app.Click("Cancel");
        Assert.Equal(4, crew.Members.Count);
        await Do("Cleo", "Remove");
        app.Window.Shoot("question-remove");
        await app.Model.Question!.Acts[^1].Command.ExecuteAsync(null);
        await app.Until(() => crew.Members.Count == 3, "Cleo is out");
    });

    [Fact]
    public Task Member_sees_no_admin_actions() => With(ben, async app =>
    {
        await app.Click("Crew");
        var crew = ((CrewsModel)app.Model.Page).Crew!;
        Assert.False(crew.IsAdmin);
        Assert.Null(app.Window.Button("Invite a friend"));
        Assert.Empty(crew.Members.SelectMany(m => m.Acts));
        Assert.Equal(["Leave crew"], crew.Acts.Select(a => a.Label));
        await crew.Acts[0].Command.ExecuteAsync(null);
        await app.Click("Leave crew");
        await app.Until(() => app.Model.State.Groups.IsEmpty && !app.Model.Worlds.Any(), "left");
        await app.Click("Saves");
        Assert.Contains("You are not in a crew yet", app.Window.Shown());
        app.Window.Shoot("no-crew");
        Assert.Null(app.Window.Button("Create crew")); // This server lets only its owner do it.
    });

    [Fact]
    public Task Devices_can_be_removed_and_this_one_signed_out() => With(anna, async app =>
    {
        await server.SignIn(TestServer.Admin, "Anna");
        await app.Click("Settings");
        var settings = (SettingsModel)app.Model.Page;
        await app.Until(() => settings.Devices.Count == 2, "both devices");
        Assert.Equal("This PC", settings.Devices[0].Note);
        app.Window.Shoot("settings");
        await app.Click("Remove");
        await app.Until(() => settings.Devices.Count == 1, "one is gone");
        await app.Click("Sign out");
        await app.Until(() => app.Model.Page is SignInModel, "signed out");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anna.Friend.Send(HttpMethod.Get, "/v1/me")).StatusCode);
    });

    [Fact]
    public Task Dark_look_is_used_at_once_and_after_a_restart() => With(anna, async app =>
    {
        Assert.Equal(ThemeVariant.Default, Application.Current!.RequestedThemeVariant); // The one of Windows.
        await app.Click("Settings");
        var page = (SettingsModel)app.Model.Page;
        await app.Until(() => !page.Devices.IsEmpty, "devices");
        app.Window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.ItemCount == 3).SelectedIndex = 2;
        Assert.Equal(ThemeVariant.Dark, app.Window.ActualThemeVariant);
        await page.LoadDevices(); // Shows the whole page again, which must not bring back the old choice.
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ThemeVariant.Dark, app.Window.ActualThemeVariant);
        await app.Stop();
        app.Begin();
        Assert.Equal(ThemeVariant.Dark, app.Window.ActualThemeVariant);
        await app.Until(() => app.Model.State.HasSnapshot && app.Model.Worlds.Any(w => w.World is not null), "connected");

        foreach (var look in new[] { 2, 1 })
        {
            var settings = new SettingsModel(app.Model) { Theme = look };
            app.Model.Go(settings);
            await app.Until(() => !settings.Devices.IsEmpty, "devices");
            app.Window.Shoot($"look{look}-settings");
            app.Model.Go(app.Model.Overview);
            app.Window.Shoot($"look{look}-overview");
            app.Model.OpenWorld(app.World);
            await app.Until(() => app.Model.Page is WorldPageModel { History.IsEmpty: false }, "history");
            app.Window.Shoot($"look{look}-world");
            app.Model.Go(new ShareModel(app.Model));
            app.Window.Shoot($"look{look}-share");
            var crews = new CrewsModel(app.Model);
            app.Model.Go(crews);
            Dispatcher.UIThread.RunJobs();
            var more = app.Window.GetVisualDescendants().OfType<MoreButton>().First();
            more.Flyout!.ShowAt(more);
            app.Window.Shoot($"look{look}-crew");
            more.Flyout.Hide();
            await crews.Crew!.Invite.Command.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var box = app.Window.GetVisualDescendants().OfType<TextBox>().First(b => b.IsEffectivelyVisible && b.IsReadOnly);
            await app.Until(() => box.Text?.Length > 0 && box.Text == box.SelectedText, "the link is selected");
            Assert.True(Contrast(box.SelectionBrush, box.SelectionForegroundBrush) > 4.5);
            Assert.Equal(look == 2 ? "#ff3e8a90" : "#ff0d2028", Application.Current.FindResource(app.Window.ActualThemeVariant, "SystemAccentColor")!.ToString()!.ToLowerInvariant());
            Assert.True(Contrast(app.Window.Background, app.Window.Foreground) > 7);
            app.Window.Shoot($"look{look}-invite");
            app.Model.CloseQuestion();
            await app.Model.Try(() => throw new IOException("example"));
            await crews.Crew.Members[1].Acts[1].Command.ExecuteAsync(null);
            app.Window.Shoot($"look{look}-remove");
            app.Model.CloseQuestion();
        }
    });

    internal static double Contrast(IBrush? one, IBrush? other)
    {
        static double Light(IBrush? brush)
        {
            var c = ((ISolidColorBrush)brush!).Color;
            static double Part(byte value) => value / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        }
        var (a, b) = (Light(one), Light(other));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    [Fact]
    public Task Shared_save_is_a_copy_of_the_private_one() => With(anna, async app =>
    {
        var mine = TestFolder.Save(777, "my own", mark: 5);
        TestFolder.Write(anna.InGame("valley.3.save"), mine);
        await app.Click("Share a save");
        var page = (ShareModel)app.Model.Page;
        Assert.Equal("Valley", page.Selected!.Name);
        page.Name = "Second try";
        app.Window.Shoot("share");
        await app.Click("Share");
        await app.Until(() => app.Model.Worlds.Any(w => w.Name == "Second try"), "shared");
        Assert.Equal(app.Model.Overview, app.Model.Page);
        Assert.Equal(mine, File.ReadAllBytes(anna.InGame("valley.3.save")));
        Assert.Equal(777, app.Model.Worlds.Single(w => w.Name == "Second try").World!.Head.Progress);
    });

    [Fact]
    public Task Placed_saves_are_not_offered_again() => With(anna, async app =>
    {
        await app.Click("Host");
        await app.Shows("Ready to play");
        await app.Click("Share a save");
        Assert.True(((ShareModel)app.Model.Page).HasNoSaves);
        Assert.False(app.Window.Button("Share")!.IsEffectivelyEnabled);
    });

    async Task<WorldPageModel> History(TestApp app)
    {
        var session = await ben.Friend.Host(shared);
        var head = await ben.Friend.Play(shared, session, shared.Head.Id, "second");
        await ben.Friend.HandBack(shared, session, head);
        await app.Until(() => app.World.World is { Hosting: null } w && w.Head.Id == head, "Ben has played");
        await app.Click("Our valley");
        var page = (WorldPageModel)app.Model.Page;
        await app.Until(() => page.History.Count == 2, "history");
        return page;
    }

    [Fact]
    public Task Admin_restores_pins_and_deletes_versions() => With(anna, async app =>
    {
        var page = await History(app);
        Assert.Equal(["Pin", "Restore,Pin,Delete"], page.History.Select(v => string.Join(",", v.Acts.Select(a => a.Label))));
        app.Window.Shoot("world");
        await app.Click("Restore");
        Assert.Contains("stays in the history", app.Model.Question!.Texts[0]);
        await app.Click("Cancel");
        Assert.Equal(2, (await anna.Friend.History(shared)).Count);
        await app.Click("Restore");
        await app.Model.Question!.Acts[^1].Command.ExecuteAsync(null);
        await app.Until(() => page.History.Count == 3 && page.History[0].Kind.Contains("Restored"), "restored");

        await page.History[2].Acts.Single(a => a.Label == "Pin").Command.ExecuteAsync(null);
        await app.Until(() => page.History[2].Kind == "Pinned", "pinned");
        await page.History[2].Acts.Single(a => a.Label == "Unpin").Command.ExecuteAsync(null);
        await page.History[2].Acts.Single(a => a.Label == "Delete").Command.ExecuteAsync(null);
        Assert.Contains("cannot be restored", app.Model.Question!.Texts[0]);
        Assert.Equal(3, page.History.Count);
        await app.Model.Question!.Acts[^1].Command.ExecuteAsync(null);
        await app.Until(() => page.History.Count == 2, "deleted");
    });

    [Fact]
    public Task Member_cannot_delete_but_restore_pin_and_rename() => With(ben, async app =>
    {
        var page = await History(app);
        Assert.Equal(["Pin", "Restore,Pin"], page.History.Select(v => string.Join(",", v.Acts.Select(a => a.Label))));
        await app.Click("Rename");
        page.NewName = "Big hole";
        await app.Click("Save name");
        await app.Until(() => app.World.Name == "Big hole", "renamed");
    });

    [Fact]
    public Task Quitting_while_hosting_warns_and_closing_only_hides() => With(ben, async app =>
    {
        app.Window.Close();
        Assert.False(app.Window.IsVisible);
        Assert.False(app.HasEnded);
        app.Window.Show();
        await app.Click("Host");
        await app.Shows("Ready to play");
        app.Model.Quit();
        Assert.Equal("Quit while you are hosting?", app.Model.Question!.Title);
        await app.Click("Keep running");
        Assert.False(app.HasEnded);
        app.Model.Quit();
        app.Window.Shoot("question-quit");
        await app.Click("Quit anyway");
        await app.Until(() => app.HasEnded, "ended");
    });

    [Fact]
    public Task Update_never_restarts_while_hosting() => With(ben, async app =>
    {
        await app.Click("Host");
        await app.Shows("Ready to play");
        app.Updates.Ready = "9.9.9";
        await app.Model.FindUpdate();
        Assert.False(app.Model.HasQuestion);
        await app.Click("Our valley");
        await app.Click("Stop hosting");
        await app.Model.Question!.Acts[^1].Command.ExecuteAsync(null);
        await app.Until(() => app.Model.HasQuestion, "asked after hosting ended");
        Assert.Equal("Version 9.9.9 is ready", app.Model.Question!.Title);

        // Hosting begins while the question is open.
        await app.Model.Answer(app.World, new Wish.Host());
        await app.Shows("Ready to play");
        var restart = app.Model.Question?.Acts[^1];
        if (restart is not null) await restart.Command.ExecuteAsync(null);
        Assert.Equal(0, app.Updates.Installed);
        Assert.False(app.HasEnded);
    });

    [Fact]
    public Task Update_waits_for_the_answer_of_the_player() => With(ben, async app =>
    {
        app.Updates.Trouble = new HttpRequestException("No network.");
        await app.Model.FindUpdate();
        Assert.Null(app.Model.Notice);
        await app.Model.FindUpdate(tell: true);
        Assert.Contains("did not work", app.Model.Notice);
        (app.Updates.Trouble, app.Updates.Ready) = (null, "9.9.9");
        await app.Model.FindUpdate();
        await app.Click("At the next start");
        await app.Model.FindUpdate();
        Assert.False(app.Model.HasQuestion);
        Assert.Equal(0, app.Updates.Installed);
        await app.Model.FindUpdate(tell: true);
        await app.Click("Restart now");
        await app.Until(() => app.HasEnded, "ended");
        Assert.Equal(1, app.Updates.Installed);
    });

    [Fact]
    public Task Game_that_is_not_installed_is_offered_on_Steam() => With(anna, async app =>
    {
        app.Pc.HasGame = false;
        await ben.Host(world);
        ben.Play.Start();
        await app.Shows("Ben is playing, 2 players");
        await app.Click("Get Dirt Town on Steam");
        Assert.Equal("steam://store/5275590", app.Pc.Opened.Single().ToString());
    });

    [Fact]
    public Task Icon_comes_from_Steam_or_is_the_first_letter() => With(anna, async app =>
    {
        GameIcon Icon() => app.Window.GetVisualDescendants().OfType<GameIcon>().First(i => i.IsEffectivelyVisible);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((false, "D"), (Icon().HasPicture, Icon().Letter));
        app.Pc.Icon = Path.Combine(anna.Root, "damaged.jpg");
        File.WriteAllText(app.Pc.Icon, "not a picture");
        app.Model.Tick();
        Dispatcher.UIThread.RunJobs();
        Assert.False(Icon().HasPicture);
        app.Pc.Icon = Path.Combine(anna.Root, "icon.png");
        app.Window.CaptureRenderedFrame()!.Save(app.Pc.Icon, new PngBitmapEncoderOptions());
        app.Model.Tick();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Icon().HasPicture);
    });

    [Fact]
    public Task Saves_are_known_without_a_connection_but_not_who_hosts() => With(ben, async app =>
    {
        await anna.Host(world);
        await app.Shows("Anna is hosting but not playing");
        await app.Stop();
        app.Toasts.Clear();
        app.Begin(isOffline: true);
        await app.Shows("Waiting for the server");
        Assert.Equal(("Our valley", "Dirt Town"), (app.World.Name, app.World.GameName));
        Assert.False(app.Window.Button("Host")!.IsEffectivelyEnabled);
        app.Window.Shoot("started-offline");
        ben.Cable.Plug();
        await app.Shows("Anna is hosting but not playing");
        Assert.Empty(app.Toasts); // It is not news.
    });

    /// <summary>Every page and question in both languages: nothing is cut off, and the keyboard reaches every button.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public Task Every_screen_fits_and_works_with_the_keyboard(string language) => Ui.Run(async () =>
    {
        await using var app = await TestApp.Start(anna, language: language);
        await app.Until(() => app.Model.State.HasSnapshot && app.Model.Worlds.Any(w => w.World is not null), "connected");
        var world = app.World;
        app.Window.Width = 820;
        foreach (var (name, open) in new (string, Action)[]
        {
            ("overview", () => app.Model.Go(app.Model.Overview)), ("world", () => app.Model.OpenWorld(world)), ("share", () => app.Model.Go(new ShareModel(app.Model))),
            ("crew", () => app.Model.Go(new CrewsModel(app.Model))), ("settings", () => app.Model.Go(new SettingsModel(app.Model))),
        })
        {
            open();
            await app.Until(() => app.Model.Page switch
            {
                WorldPageModel p => !p.History.IsEmpty,
                SettingsModel p => !p.Devices.IsEmpty,
                CrewsModel p => p.Join.CanCreate,
                _ => true,
            }, name);
            app.Window.Shoot($"{language}-{name}");
            Fits(app.Window);
            ReachesEverything(app.Window);
        }

        foreach (var question in Enum.GetValues<Question>().Where(q => q is not (Question.None or Question.PushOrPull)))
        {
            world.Update(world.Status with { Phase = Phase.NeedsDecision, Question = question, Message = new(Client.Say.OtherWorldInPlace) });
            await app.Model.AskToDecide(world);
            Assert.True(app.Model.HasQuestion, question.ToString());
            app.Window.Shoot($"{language}-{question}");
            Fits(app.Window);
            ReachesEverything(app.Window);
            app.Model.CloseQuestion();
        }

        app.Model.Go(new CrewsModel(app.Model));
        var page = (CrewsModel)app.Model.Page;
        await app.Until(() => page.Join.CanCreate, "may create a crew");
        foreach (var (name, open) in new (string, ActModel)[] { ("invite", page.Crew!.Invite), ("join", page.Another), ("rename", page.Crew!.Acts[0]) })
        {
            await open.Command.ExecuteAsync(null);
            Assert.NotNull(app.Model.Question?.Form);
            app.Window.Shoot($"{language}-dialog-{name}");
            Fits(app.Window);
            ReachesEverything(app.Window);
            app.Model.CloseQuestion();
        }
        Assert.Equal(language, app.Model.Texts.Language);
    });

    static void Fits(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Button && c.IsEffectivelyVisible && c.Bounds.Width > 0))
        {
            var place = control.Bounds.WithX(0).WithY(0).TransformToAABB(control.TransformToVisual(window)!.Value);
            Assert.True(place.X >= -0.5 && place.Right <= window.Bounds.Width + 0.5, $"\"{(control as TextBlock)?.Text ?? (control as Button)?.Content}\" is cut off: {place}");
            if (control is Button { Parent: not null } button) Assert.True(button.DesiredSize.Width <= button.Bounds.Width + button.Margin.Left + button.Margin.Right + 0.5, $"\"{button.Content}\" is too narrow.");
        }
    }

    static void ReachesEverything(Window window)
    {
        var root = window.GetVisualDescendants().OfType<Control>().First(c => c.Name == "Shade") is { IsVisible: true } shade ? shade : (Control)window;
        // The arrow keys move between radio buttons, and parts of other controls have no stop of their own.
        var wanted = root.GetVisualDescendants().OfType<Control>().Where(c => (c is TextBox or ComboBox || c is Button and not RadioButton { IsChecked: false })
            && c is { Focusable: true, IsTabStop: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true, TemplatedParent: null }).ToHashSet();
        Assert.NotEmpty(wanted);
        for (var i = 0; i < 80 && wanted.Count > 0; i++)
        {
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            if (window.FocusManager?.GetFocusedElement() is Control now)
            {
                wanted.Remove(now);
                Assert.True(root == window || root.IsVisualAncestorOf(now), $"The keyboard left the question: {now}");
            }
        }
        Assert.True(wanted.Count == 0, "Not reached with the keyboard: " + string.Join(", ", wanted.Select(b => (b as Button)?.Content ?? b.Name)));
    }
}
