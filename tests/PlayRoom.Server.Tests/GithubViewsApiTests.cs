using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static PlayRoom.Server.Tests.GithubSetup;

namespace PlayRoom.Server.Tests;

/// <summary>The board, job page, Releases, This week, games and assets of a project whose backlog is on GitHub: its
/// items come from RoomKit's memory, never from the frozen files, and an unread backlog is told from an empty
/// one.</summary>
public sealed class GithubViewsApiTests
{
    private const string Loading = "loading";

    private const string Failed = "github_failed";

    /// <summary>Text in job.py's stderr that no answer of these routes may hold.</summary>
    private const string Marker = "marker-stderr-4711";

    /// <summary>The follow-up of the prototype's verdict: an item only GitHub has.</summary>
    private const string FollowUpTitle = "Rope swing";

    private const string MergedSubject = "factory: merge " + GameSamples.JobId;

    /// <summary>The routes of these views, with the queries the tests' root answers.</summary>
    private static readonly string[] Routes =
    [
        "/api/board",
        "/api/job?id=" + GameSamples.PrototypeId,
        "/api/releases",
        "/api/week",
        "/api/games",
        "/api/assets?project=" + GameSamples.Game,
    ];

    /// <summary>Hopper on GitHub: other titles, marks and categories than its frozen <c>backlog.md</c>, where #2 is a
    /// feature and #4 is the only feel check, and where neither #8 nor #12 exists.</summary>
    private static readonly FakeItem[] Items =
    [
        new(2, " ", "Swing higher", "# Swing higher\n", "bug"),
        new(4, "x", "Feel check: jump arc", "# Feel check: jump arc\n"),
        new(5, "h", "Feel check: rope", "# Feel check: rope\n\n## What\n\nSwing.\n\nRun: `play`\n"),
        new(8, "h", "Feel check: lantern", "# Feel check: lantern\n"),
        new(12, "?", FollowUpTitle, "# Rope swing\n"),
    ];

    [Fact]
    public async Task Board_ShowsTheGithubFeelChecksNotTheFrozenOnes()
    {
        using GithubSetup setup = Views(GameSamples.Game, Factory);
        setup.Runner.Set(Factory, new FakeItem(3, "h", "Make a release"));
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);
        await setup.WaitReadable(client, Factory);

        JsonElement board = await Json(client, "/api/board");

        JsonElement[] tasks = [.. board.GetProperty("tasks").EnumerateArray()
            .Where(task => task.GetProperty("project").GetString() != FileGame)];
        Assert.Equal(
            ["Feel check: rope", "Feel check: lantern", "Make a release"],
            tasks.Select(task => task.GetProperty("title").GetString()));
        Assert.Equal([5, 8, 3], tasks.Select(task => task.GetProperty("number").GetInt32()));
        Assert.Equal([true, true, false], tasks.Select(task => task.GetProperty("feelCheck").GetBoolean()));
        // RoomKit gives no access to a GitHub story's text; the frozen story files (#5 has one) are not used either.
        Assert.All(tasks, task => Assert.Equal(JsonValueKind.Null, task.GetProperty("what").ValueKind));
        Assert.All(tasks, task => Assert.Equal(JsonValueKind.Null, task.GetProperty("run").ValueKind));
        Assert.Empty(board.GetProperty("unread").EnumerateArray());
    }

    [Theory]
    [InlineData(Loading)]
    [InlineData(Failed)]
    public async Task Board_ListsUnreadBacklogsAndAddsNoTasksForThem(string reason)
    {
        using GithubSetup setup = Views(GameSamples.Game, Factory);
        using HttpClient client = await StartUnread(setup, reason, GameSamples.Game, Factory);

        JsonElement board = await Json(client, "/api/board");

        Assert.Equal(
            [(GameSamples.Game, reason), (Factory, reason)],
            board.GetProperty("unread").EnumerateArray()
                .Select(item => (item.GetProperty("project").GetString()!, item.GetProperty("reason").GetString()!)));
        // The file game's tasks stay.
        Assert.All(
            board.GetProperty("tasks").EnumerateArray(),
            task => Assert.Equal(FileGame, task.GetProperty("project").GetString()));
        Assert.NotEmpty(board.GetProperty("tasks").EnumerateArray());
    }

    [Fact]
    public async Task Job_FollowUpIsFoundOnGithub()
    {
        using GithubSetup setup = Views(GameSamples.Game);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);

        JsonElement followUp = (await Json(client, Routes[1])).GetProperty("followUp");

        Assert.Equal(FollowUpTitle, followUp.GetProperty("title").GetString());
        Assert.Equal(12, followUp.GetProperty("number").GetInt32());
        Assert.Equal("?", followUp.GetProperty("mark").GetString());
        Assert.Equal(JsonValueKind.Null, followUp.GetProperty("reason").ValueKind);
    }

    [Theory]
    [InlineData(Loading, GameSamples.Game)]
    [InlineData(Failed, GameSamples.Game)]
    [InlineData(Loading, Factory)]
    [InlineData(Failed, Factory)]
    public async Task Job_LoadsWithTheReasonWhileTheBacklogIsUnread(string reason, string project)
    {
        using GithubSetup setup = Views(project);
        setup.Root.AddJob(GameSamples.PrototypeId, GameSamples.PrototypeState.Replace(
            GameSamples.Game, project, StringComparison.Ordinal));
        // Hopper's frozen file has this item, so a number would come from it.
        setup.Root.AddRecord(GameSamples.PrototypeId, "verdict.md", GameSamples.Verdict);
        using HttpClient client = await StartUnread(setup, reason, project);

        JsonElement job = await Json(client, Routes[1]);

        Assert.Equal("KEEP", job.GetProperty("verdict").GetString());
        JsonElement followUp = job.GetProperty("followUp");
        Assert.Equal("Grapple hook", followUp.GetProperty("title").GetString());
        Assert.Equal(reason, followUp.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, followUp.GetProperty("number").ValueKind);
        Assert.Equal(JsonValueKind.Null, followUp.GetProperty("mark").ValueKind);
    }

    [Fact]
    public async Task Releases_TakeTheCategoryFromGithub()
    {
        using GithubSetup setup = Views(GameSamples.Game);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);

        JsonElement release = await Release(client);

        // A bug on GitHub; the frozen story says feature, which would be a minor version.
        Assert.Equal("patch", release.GetProperty("bump").GetString());
        Assert.Equal("0.1.1", release.GetProperty("suggested").GetString());
    }

    [Theory]
    [InlineData(Loading)]
    [InlineData(Failed)]
    public async Task Releases_StillLoadAndSuggestAMinorWhileTheBacklogIsUnread(string reason)
    {
        using GithubSetup setup = Views(GameSamples.Game);
        // Both the frozen story and GitHub say bug: only an unread backlog gives a minor version.
        TempFactoryRoot.AddFile(
            Path.Combine(setup.Root.Path, GameSamples.Game), "backlog/002-jump-arc.md", "# Jump arc\n\nCategory: bug\n");
        using HttpClient client = await StartUnread(setup, reason, GameSamples.Game);

        JsonElement release = await Release(client);

        Assert.True(release.GetProperty("available").GetBoolean());
        Assert.Equal("minor", release.GetProperty("bump").GetString());
        Assert.Equal("0.2.0", release.GetProperty("suggested").GetString());
        Assert.Equal("v0.1.0", release.GetProperty("release").GetProperty("tag").GetString());
        Assert.Equal(1, release.GetProperty("commits").GetInt32());
        JsonElement row = Assert.Single(release.GetProperty("log").EnumerateArray());
        Assert.Equal(MergedSubject, row.GetProperty("subject").GetString());
        Assert.Equal(GameSamples.JobId, row.GetProperty("job").GetString());
    }

    [Fact]
    public async Task Week_ResolvesRefsFromGithub()
    {
        using GithubSetup setup = Views(GameSamples.Game);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);

        JsonElement week = await Json(client, "/api/week");

        Dictionary<string, JsonElement> tasks = week.GetProperty("plan").GetProperty("tasks").EnumerateArray()
            .ToDictionary(task => task.GetProperty("text").GetString()!);
        Assert.Equal("Swing higher", tasks["Swing"].GetProperty("item").GetProperty("title").GetString());
        Assert.Equal("open", tasks["Swing"].GetProperty("status").GetString());
        // Done on GitHub, waiting in the frozen file.
        Assert.Equal("done", tasks["Feel"].GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(Loading)]
    [InlineData(Failed)]
    public async Task Week_IsA502WithTheReasonWhileTheBacklogIsUnread(string reason)
    {
        using GithubSetup setup = Views(GameSamples.Game);
        using HttpClient client = await StartUnread(setup, reason, GameSamples.Game);

        using HttpResponseMessage response = await client.GetAsync("/api/week");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("week_failed", body.GetProperty("error").GetString());
        Assert.Equal(reason, body.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Badge_CountsTheGithubItems()
    {
        using GithubSetup setup = Views(GameSamples.Game);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);

        // Two in the frozen file, where #4 is not done.
        Assert.Equal(1, await Badge(setup));
    }

    [Theory]
    [InlineData(Loading)]
    [InlineData(Failed)]
    public async Task Badge_IsNullWhileTheBacklogIsUnread(string reason)
    {
        using GithubSetup setup = Views(GameSamples.Game);
        using HttpClient client = await StartUnread(setup, reason, GameSamples.Game);

        Assert.Null(await Badge(setup));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Games_CountTheGithubFeelChecks(bool backlogFile)
    {
        using GithubSetup setup = Views(GameSamples.Game, Factory);
        RemoveBacklogFile(setup, !backlogFile);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);

        JsonElement[] games = [.. (await Json(client, "/api/games")).EnumerateArray()];

        Assert.Equal([GameSamples.Game, FileGame], games.Select(game => game.GetProperty("name").GetString()));
        Assert.Equal([2, 1], games.Select(game => game.GetProperty("feelChecks").GetInt32()));
        Assert.All(games, game => Assert.Equal(JsonValueKind.Null, game.GetProperty("backlogReason").ValueKind));
    }

    [Theory]
    [InlineData(Loading, true)]
    [InlineData(Loading, false)]
    [InlineData(Failed, true)]
    [InlineData(Failed, false)]
    public async Task GamesAndAssets_KeepAGameWhoseBacklogIsUnread(string reason, bool backlogFile)
    {
        using GithubSetup setup = Views(GameSamples.Game, Factory);
        RemoveBacklogFile(setup, !backlogFile);
        using HttpClient client = await StartUnread(setup, reason, GameSamples.Game, Factory);

        JsonElement[] games = [.. (await Json(client, "/api/games")).EnumerateArray()];

        Assert.Equal([GameSamples.Game, FileGame], games.Select(game => game.GetProperty("name").GetString()));
        Assert.Equal(JsonValueKind.Null, games[0].GetProperty("feelChecks").ValueKind);
        Assert.Equal(reason, games[0].GetProperty("backlogReason").GetString());
        Assert.Equal(1, games[1].GetProperty("feelChecks").GetInt32());
        Assert.Equal(
            GameSamples.Game, (await Json(client, "/api/assets?project=Hopper")).GetProperty("project").GetString());
        using HttpResponseMessage factory = await client.GetAsync("/api/assets?project=" + Factory);
        Assert.Equal(HttpStatusCode.NotFound, factory.StatusCode);
    }

    [Fact]
    public async Task OneSnapshot_StillSaysLoadingAfterTheReadHasFinished()
    {
        using GithubSetup setup = Views(GameSamples.Game);
        setup.Runner.Hold();
        using HttpClient client = setup.Start();
        GithubBacklogs old = setup.Services.GetRequiredService<GithubBacklogReader>().Snapshot();
        setup.Runner.Release();
        await setup.WaitReadable(client, GameSamples.Game);

        string root = setup.Root.Path;
        BoardResponse board = BoardEndpoint.Build(root, old);
        Assert.Equal([new UnreadBacklog(GameSamples.Game, Loading)], board.Unread);
        Assert.DoesNotContain(board.Tasks, task => task.Project == GameSamples.Game);
        Assert.Equal(
            new FollowUp(FollowUpTitle, null, null, Loading),
            JobEndpoint.Build(root, GameSamples.PrototypeId, old)!.FollowUp);
        Assert.Equal("minor", (await ReleasesEndpoint.Build(
                root, setup.Services.GetRequiredService<BacklogWorktree>(), old))
            .Projects.Single(project => project.Name == GameSamples.Game).Bump);
        GameCard card = GamesEndpoint.Build(root, old).Single(game => game.Name == GameSamples.Game);
        Assert.Equal((null, Loading), (card.FeelChecks, card.BacklogReason));
        Assert.NotNull(await AssetsEndpoint.Build(root, GameSamples.Game, old));
        WeekAnswer week = await WeekEndpoint
            .Reader(setup.Services.GetRequiredService<FactoryRoot>(), setup.Services.GetRequiredService<IConfiguration>())
            .Answer(null, WeekEndpoint.Today(setup.Clock), old, CancellationToken.None);
        Assert.Equal(502, week.StatusCode);
        Assert.Contains(Loading, week.ErrorBody, StringComparison.Ordinal);

        // The routes take a new snapshot.
        Assert.Empty((await Json(client, "/api/board")).GetProperty("unread").EnumerateArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Requests_StartNoJobPyAndShowNoneOfItsErrorText(bool failed)
    {
        using GithubSetup setup = Views(GameSamples.Game);
        using HttpClient client = failed ? await StartUnread(setup, Failed, GameSamples.Game) : setup.Start();
        if (!failed)
        {
            await setup.WaitReadable(client, GameSamples.Game);
        }

        IReadOnlyList<JobCall> before = setup.Runner.Calls;
        foreach (string route in Routes)
        {
            using HttpResponseMessage response = await client.GetAsync(route);
            string text = await response.Content.ReadAsStringAsync();
            Assert.Equal(
                failed && route == "/api/week" ? HttpStatusCode.BadGateway : HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain(Marker, text, StringComparison.Ordinal);
        }

        await Badge(setup);
        Assert.Equal(before, setup.Runner.Calls);
    }

    /// <summary>The GitHub setup with a merged job after Hopper's tag <c>v0.1.0</c>, a prototype whose follow-up only
    /// GitHub has, and a plan for the clock's week with two of your tasks on Hopper.</summary>
    private static GithubSetup Views(params string[] githubProjects)
    {
        GithubSetup setup = new(githubProjects);
        if (githubProjects.Contains(GameSamples.Game))
        {
            setup.Runner.Set(GameSamples.Game, Items);
        }

        string game = Path.Combine(setup.Root.Path, GameSamples.Game);
        TempFactoryRoot.AddFile(game, "backlog/002-jump-arc.md", "# Jump arc\n\nCategory: feature\n");
        TempFactoryRoot.InitGit(game, "develop");
        TempFactoryRoot.Git(game, "tag", "v0.1.0");
        TempFactoryRoot.Git(game, "commit", "-q", "--allow-empty", "-m", MergedSubject);
        setup.Root.AddJob(
            GameSamples.JobId, "{\"project\":\"Hopper\",\"title\":\"#2 Jump arc\",\"stage\":\"done\",\"round\":1}");
        setup.Root.AddJob(GameSamples.PrototypeId, GameSamples.PrototypeState);
        setup.Root.AddRecord(
            GameSamples.PrototypeId, "verdict.md", "VERDICT: KEEP\n\n## Follow-up item\n\nTitle: " + FollowUpTitle + "\n");
        setup.Root.AddPlan(
            WeekSamples.Week49, WeekSamples.Week49From, WeekSamples.Week49To, "[]",
            "[{\"text\": \"Swing\", \"owner\": \"you\", \"ref\": \"Hopper#2\"},"
                + " {\"text\": \"Feel\", \"owner\": \"you\", \"ref\": \"Hopper#4\"}]",
            "[]");
        return setup;
    }

    /// <summary>Starts the server with these projects' backlogs loading (their first read is held) or failed.</summary>
    private static async Task<HttpClient> StartUnread(GithubSetup setup, string reason, params string[] projects)
    {
        if (reason == Loading)
        {
            setup.Runner.Hold();
        }
        else
        {
            foreach (string project in projects)
            {
                setup.Runner.Fail(project, "error: " + Marker + "\n");
            }
        }

        HttpClient client = setup.Start();
        foreach (string project in projects)
        {
            await setup.WaitReason(client, project, reason);
        }

        return client;
    }

    private static void RemoveBacklogFile(GithubSetup setup, bool remove)
    {
        if (remove)
        {
            File.Delete(Path.Combine(setup.Root.Path, GameSamples.Game, "backlog.md"));
        }
    }

    private static Task<int?> Badge(GithubSetup setup)
    {
        return setup.Services.GetRequiredService<IPushBadgeSource>().Current(CancellationToken.None);
    }

    private static async Task<JsonElement> Release(HttpClient client)
    {
        return (await Json(client, "/api/releases")).GetProperty("projects").EnumerateArray()
            .Single(project => project.GetProperty("name").GetString() == GameSamples.Game);
    }

    private static async Task<JsonElement> Json(HttpClient client, string route)
    {
        using HttpResponseMessage response = await client.GetAsync(route);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, route + ": " + response.StatusCode + " " + text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }
}
