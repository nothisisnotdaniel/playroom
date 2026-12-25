using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PlayRoom.Server.Tests;

/// <summary>Backlogs kept on GitHub (a <c>projects.json</c> row with <c>"backlog": "github"</c>), for a game and for the
/// factory itself: read and changed through job.py (<see cref="FakeJobRunner"/>), never through the frozen local
/// files.</summary>
public sealed class GithubBacklogApiTests
{
    private const string Factory = "factory";

    /// <summary>A second game whose backlog is still a file.</summary>
    private const string FileGame = "Skipper";

    /// <summary>How often RoomKit reads a GitHub backlog (job.py's <c>CACHE_AGE</c>).</summary>
    private static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(30);

    /// <summary>The longest a test waits for work behind a background task.</summary>
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan PollPause = TimeSpan.FromMilliseconds(10);

    private static readonly FakeItem Swing = new(2, " ", "Swing higher", "# Swing higher\n\nFrom GitHub.\n", "feature");

    private static readonly FakeItem Lantern = new(7, "?", "Lantern glow", "# Lantern glow\n\nSoft light.\n");

    private static readonly FakeItem Bare = new(9, " ", "No story yet");

    [Theory]
    [InlineData(GameSamples.Game)]
    [InlineData(Factory)]
    public async Task Github_ListsItemsAndStoriesFromJobPy(string project)
    {
        using Setup setup = new(project);
        using HttpClient client = setup.Start();

        JsonElement entry = await setup.WaitReadable(client, project);

        Assert.Equal(["Swing higher", "No story yet"], Titles(entry, "open"));
        Assert.Equal(["Lantern glow"], Titles(entry, "approval"));
        Assert.Empty(Titles(entry, "user"));
        Assert.Empty(Titles(entry, "done"));
        (HttpStatusCode status, JsonElement story) = await Story(client, project, 2);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Swing higher", story.GetProperty("title").GetString());
        Assert.Equal(Swing.Story, story.GetProperty("markdown").GetString());
    }

    [Fact]
    public async Task Github_AnItemWithoutAStoryIsA404WithItsReason()
    {
        using Setup setup = new(GameSamples.Game);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);

        (HttpStatusCode status, JsonElement body) = await Story(client, GameSamples.Game, 9);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("github_backlog", body.GetProperty("reason").GetString());
    }

    [Theory]
    [InlineData(GameSamples.Game)]
    [InlineData(Factory)]
    public async Task Github_EditsGoThroughJobPyAndLeaveTheFilesAlone(string project)
    {
        using Setup setup = new(project);
        Dictionary<string, string> before = setup.LocalFiles();
        using HttpClient client = setup.Start();
        JsonElement entry = await setup.WaitReadable(client, project);

        await Change(client, new
        {
            project,
            version = Version(entry),
            action = "title",
            line = Line(entry, 2),
            title = "Swing lower",
        });
        entry = await Entry(client, project);
        (_, JsonElement story) = await Story(client, project, 2);
        string storyVersion = story.GetProperty("storyVersion").GetString()!;
        await Change(client, new
        {
            project,
            version = Version(entry),
            action = "story",
            line = Line(entry, 2),
            storyVersion,
            markdown = "# Swing lower\n\nEdited.\n",
        });

        Assert.Equal(
            [
                new JobCall("backlog title --project " + project + " 2 -- Swing lower", null),
                new JobCall(
                    "backlog story --project " + project + " --expect-story=" + storyVersion + " 2",
                    "# Swing lower\n\nEdited.\n"),
            ],
            setup.Runner.Writes);
        Assert.Contains("Swing lower", Titles(await Entry(client, project), "open"));
        (_, story) = await Story(client, project, 2);
        Assert.Equal("# Swing lower\n\nEdited.\n", story.GetProperty("markdown").GetString());
        Assert.Equal(before, setup.LocalFiles());
    }

    [Theory]
    [InlineData(GameSamples.Game)]
    [InlineData(Factory)]
    public async Task Loading_IsUnreadableWithItsReasonUntilTheFirstReadEnds(string project)
    {
        using Setup setup = new(project);
        setup.Runner.Hold();
        using HttpClient client = setup.Start();

        AssertUnreadable(await Entry(client, project), "loading");
        (HttpStatusCode status, JsonElement body) = await Story(client, project, 2);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("loading", body.GetProperty("reason").GetString());
        await AssertFileBacklogWorks(setup, client);

        setup.Runner.Release();
        await setup.WaitReadable(client, project);
    }

    [Theory]
    [InlineData(GameSamples.Game)]
    [InlineData(Factory)]
    public async Task Failed_IsUnreadableWithItsReason(string project)
    {
        using Setup setup = new(project);
        setup.Runner.Fail(project, "error: gh is not logged in\n");
        using HttpClient client = setup.Start();

        AssertUnreadable(await setup.WaitReason(client, project, "github_failed"), "github_failed");
        (HttpStatusCode status, JsonElement body) = await Story(client, project, 2);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("github_failed", body.GetProperty("reason").GetString());
        await AssertFileBacklogWorks(setup, client);
    }

    [Fact]
    public async Task Github_DropRemovesTheItemAndItsStory()
    {
        using Setup setup = new(GameSamples.Game);
        using HttpClient client = setup.Start();
        JsonElement entry = await setup.WaitReadable(client, GameSamples.Game);

        await Change(client, new
        {
            project = GameSamples.Game,
            version = Version(entry),
            action = "drop",
            line = Line(entry, 2),
        });

        Assert.Equal([new JobCall("backlog drop --project Hopper 2", null)], setup.Runner.Writes);
        await Until(
            async () => !Titles(await Entry(client, GameSamples.Game), "open").Contains("Swing higher"),
            "the dropped item to go");
        (HttpStatusCode status, _) = await Story(client, GameSamples.Game, 2);
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task File_DropRemovesTheApprovedLineAndItsStoryFile()
    {
        using TempFactoryRoot root = new();
        string game = AddFileGame(root);
        string story = Path.Combine(game, "backlog", "002-jump-arc.md");
        Assert.True(File.Exists(story));
        using ServerFactory factory = new(root.Path);
        using HttpClient client = factory.CreateTokenClient();
        JsonElement entry = await Entry(client, FileGame);

        await Change(client, new { project = FileGame, version = Version(entry), action = "drop", line = Line(entry, 2) });

        Assert.DoesNotContain("Jump arc", Titles(await Entry(client, FileGame), "open"));
        Assert.DoesNotContain(
            "[#2]", await File.ReadAllTextAsync(Path.Combine(game, "backlog.md")), StringComparison.Ordinal);
        Assert.False(File.Exists(story));
    }

    [Fact]
    public async Task AFailedReadAfterAGoodOneShowsTheFailureAndTheNextGoodOneTheItems()
    {
        using Setup setup = new(GameSamples.Game);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);

        setup.Runner.Fail(GameSamples.Game, "error: rate limited\n");
        await setup.NextRead(GameSamples.Game);
        AssertUnreadable(await setup.WaitReason(client, GameSamples.Game, "github_failed"), "github_failed");

        setup.Runner.Fail(GameSamples.Game, null);
        await setup.NextRead(GameSamples.Game);
        Assert.Contains("Swing higher", Titles(await setup.WaitReadable(client, GameSamples.Game), "open"));
    }

    [Fact]
    public async Task JobPyReadsRunOnStartAndThenAtMostEvery30Seconds()
    {
        using Setup setup = new(GameSamples.Game, Factory);
        using HttpClient client = setup.Start();
        await setup.WaitReadable(client, GameSamples.Game);
        await setup.WaitReadable(client, Factory);

        for (int i = 0; i < 3; i++)
        {
            await Entry(client, GameSamples.Game);
            await Story(client, GameSamples.Game, 2);
            await Changes(client);
        }

        setup.Clock.Advance(ReadInterval - TimeSpan.FromSeconds(1));
        Assert.Equal(1, setup.Runner.Shows(GameSamples.Game));
        Assert.Equal(1, setup.Runner.Shows(Factory));

        DateTimeOffset start = setup.Clock.GetUtcNow();
        await setup.NextRead(GameSamples.Game);
        // One read per started interval at most (NextRead may have needed more than one).
        int intervals = 1 + (int)((setup.Clock.GetUtcNow() - start) / ReadInterval);
        Assert.InRange(setup.Runner.Shows(GameSamples.Game), 2, 1 + intervals);
        // Only the GitHub backlogs are read, and nothing else runs.
        Assert.All(setup.Runner.Calls, call => Assert.Contains(
            call.Line,
            new[] { "backlog show --project Hopper --stories", "backlog show --project factory --stories" }));
    }

    [Theory]
    [InlineData(GameSamples.Game)]
    [InlineData(Factory)]
    public async Task Changes_FollowTheReadStateTheItemsAndTheError(string project)
    {
        using Setup setup = new(project);
        setup.Runner.Hold();
        using HttpClient client = setup.Start();
        List<string> seen = [await BacklogPrint(client, project)];

        setup.Runner.Release();
        await setup.WaitReadable(client, project);
        seen.Add(await BacklogPrint(client, project));

        setup.Runner.Set(project, Lantern);
        await setup.NextRead(project);
        await Until(async () => Titles(await Entry(client, project), "open").Count == 0, "the new items");
        seen.Add(await BacklogPrint(client, project));

        // The same items again: the same value.
        await setup.NextRead(project);
        Assert.Equal(seen[^1], await BacklogPrint(client, project));

        foreach (string error in new[] { "first error", "second error" })
        {
            setup.Runner.Fail(project, error);
            await setup.NextRead(project);
            await Until(async () => (await Entry(client, project)).TryGetProperty("error", out JsonElement text)
                && text.GetString() == error, error);
            seen.Add(await BacklogPrint(client, project));
        }

        Assert.Equal(seen.Count, seen.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Changes_HaveNoFactoryEntryWithoutItsGithubRow()
    {
        using Setup setup = new(GameSamples.Game);
        using HttpClient client = setup.Start();

        JsonElement projects = (await Changes(client)).GetProperty("projects");

        Assert.False(projects.TryGetProperty(Factory, out _));
        Assert.True(projects.TryGetProperty(GameSamples.Game, out _));
    }

    /// <summary>The file game beside the GitHub backlog lists its items and takes an edit into its own file.</summary>
    private static async Task AssertFileBacklogWorks(Setup setup, HttpClient client)
    {
        JsonElement entry = await Entry(client, FileGame);
        Assert.True(entry.GetProperty("readable").GetBoolean());
        Assert.Equal(["Jump arc"], Titles(entry, "open"));

        await Change(client, new
        {
            project = FileGame,
            version = Version(entry),
            action = "title",
            line = Line(entry, 2),
            title = "Longer jump",
        });

        Assert.Equal(["Longer jump"], Titles(await Entry(client, FileGame), "open"));
        Assert.Contains(
            "Longer jump",
            await File.ReadAllTextAsync(Path.Combine(setup.Root.Path, FileGame, "backlog.md")),
            StringComparison.Ordinal);
        Assert.Empty(setup.Runner.Writes);
    }

    private static void AssertUnreadable(JsonElement entry, string reason)
    {
        Assert.False(entry.GetProperty("readable").GetBoolean());
        Assert.Equal(reason, entry.GetProperty("reason").GetString());
        foreach (string group in new[] { "open", "approval", "user", "done" })
        {
            Assert.Empty(Titles(entry, group));
        }
    }

    /// <summary>Adds <see cref="FileGame"/> with a story for its approved item, as a git repo on <c>develop</c>.</summary>
    private static string AddFileGame(TempFactoryRoot root)
    {
        string game = root.AddProject(FileGame, "# Skipper\n", GameSamples.Backlog);
        TempFactoryRoot.AddFile(game, "backlog/002-jump-arc.md", "# Jump arc\n\nHigher.\n");
        TempFactoryRoot.InitGit(game, "develop");
        return game;
    }

    private static async Task<JsonElement> Entry(HttpClient client, string project)
    {
        JsonElement backlogs = await client.GetFromJsonAsync<JsonElement>("/api/backlogs");
        return backlogs.GetProperty("projects").EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == project);
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> Story(HttpClient client, string project, int number)
    {
        using HttpResponseMessage response = await client.GetAsync("/api/story?project=" + project + "&number=" + number);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    private static async Task<JsonElement> Changes(HttpClient client)
    {
        return await client.GetFromJsonAsync<JsonElement>("/api/changes");
    }

    private static async Task<string> BacklogPrint(HttpClient client, string project)
    {
        return (await Changes(client)).GetProperty("projects").GetProperty(project).GetProperty("backlog").GetString()!;
    }

    private static async Task Change(HttpClient client, object body)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/backlog/change", body);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, response.StatusCode + " " + text);
    }

    private static List<string> Titles(JsonElement entry, string group)
    {
        return [.. entry.GetProperty(group).EnumerateArray().Select(item => item.GetProperty("title").GetString()!)];
    }

    private static string Version(JsonElement entry) => entry.GetProperty("version").GetString()!;

    private static int Line(JsonElement entry, int number)
    {
        return entry.GetProperty("open").EnumerateArray()
            .Single(item => item.GetProperty("number").GetInt32() == number)
            .GetProperty("line").GetInt32();
    }

    private static async Task Until(Func<Task<bool>> done, string what)
    {
        using CancellationTokenSource limit = new(WaitLimit);
        while (!await done())
        {
            Assert.False(limit.IsCancellationRequested, "Timed out waiting for " + what);
            await Task.Delay(PollPause);
        }
    }

    /// <summary>A root with <c>Hopper</c>, the factory's own frozen backlog (in the root and in the develop folder) and
    /// the file game; the named projects are GitHub rows whose items are not those of the files.</summary>
    private sealed class Setup : IDisposable
    {
        private readonly string develop;

        private ServerFactory? server;

        public Setup(params string[] githubProjects)
        {
            GameSamples.AddGame(Root);
            AddFileGame(Root);
            develop = Root.Path + "-factory-develop";
            foreach (string root in new[] { Root.Path, develop })
            {
                TempFactoryRoot.AddFile(root, "factory/backlog.md", "- [ ] [#2](backlog/002-frozen.md) Frozen item\n");
                TempFactoryRoot.AddFile(root, "factory/backlog/002-frozen.md", "# Frozen item\n");
            }

            Root.AddProjectRows(githubProjects);
            foreach (string project in githubProjects)
            {
                Runner.Set(project, Swing, Lantern, Bare);
            }
        }

        public TempFactoryRoot Root { get; } = new();

        public FakeJobRunner Runner { get; } = new();

        public ManualClock Clock { get; } = new();

        public HttpClient Start()
        {
            server = new ServerFactory(Root.Path, Clock, Runner);
            return server.CreateTokenClient();
        }

        /// <summary>Every backlog file of Hopper and the factory (root and develop folder), by path.</summary>
        public Dictionary<string, string> LocalFiles()
        {
            string[] folders = [Path.Combine(Root.Path, GameSamples.Game), Path.Combine(Root.Path, Factory), develop];
            return folders
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                .ToDictionary(file => file, file => Convert.ToHexString(File.ReadAllBytes(file)), StringComparer.Ordinal);
        }

        public async Task<JsonElement> WaitReadable(HttpClient client, string project)
        {
            await Until(
                async () => (await Entry(client, project)).GetProperty("readable").GetBoolean(),
                project + " to be readable");
            return await Entry(client, project);
        }

        public async Task<JsonElement> WaitReason(HttpClient client, string project, string reason)
        {
            await Until(
                async () => (await Entry(client, project)).TryGetProperty("reason", out JsonElement value)
                    && value.GetString() == reason,
                project + " to be " + reason);
            return await Entry(client, project);
        }

        /// <summary>Moves the clock on by whole intervals until a scheduled read of the project has started. RoomKit
        /// skips a tick while the round before is just ending, so one step is not always enough.</summary>
        public async Task NextRead(string project)
        {
            int before = Runner.Shows(project);
            await Until(
                () =>
                {
                    if (Runner.Shows(project) == before)
                    {
                        Clock.Advance(ReadInterval);
                    }

                    return Task.FromResult(Runner.Shows(project) > before);
                },
                "the next read of " + project);
        }

        public void Dispose()
        {
            Runner.Release();
            server?.Dispose();
            Root.Dispose();
            if (Directory.Exists(develop))
            {
                Directory.Delete(develop, recursive: true);
            }
        }
    }
}
