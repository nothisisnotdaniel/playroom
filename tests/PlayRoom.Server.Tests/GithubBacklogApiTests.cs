using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static PlayRoom.Server.Tests.GithubSetup;

namespace PlayRoom.Server.Tests;

/// <summary>Backlogs kept on GitHub (a <c>projects.json</c> row with <c>"backlog": "github"</c>), for a game and for the
/// factory itself: read and changed through job.py (<see cref="FakeJobRunner"/>), never through the frozen local
/// files.</summary>
public sealed class GithubBacklogApiTests
{
    [Theory]
    [InlineData(GameSamples.Game)]
    [InlineData(Factory)]
    public async Task Github_ListsItemsAndStoriesFromJobPy(string project)
    {
        using GithubSetup setup = new(project);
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
        using GithubSetup setup = new(GameSamples.Game);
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
        using GithubSetup setup = new(project);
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
                new JobCall("backlog title --project=" + project + " 2 -- Swing lower", null),
                new JobCall(
                    "backlog story --project=" + project + " --expect-story=" + storyVersion + " 2",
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
        using GithubSetup setup = new(project);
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
        using GithubSetup setup = new(project);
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
        using GithubSetup setup = new(GameSamples.Game);
        using HttpClient client = setup.Start();
        JsonElement entry = await setup.WaitReadable(client, GameSamples.Game);

        await Change(client, new
        {
            project = GameSamples.Game,
            version = Version(entry),
            action = "drop",
            line = Line(entry, 2),
        });

        Assert.Equal([new JobCall("backlog drop --project=Hopper 2", null)], setup.Runner.Writes);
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
    public async Task Github_DropRemovesATaskForYouAndItsStory()
    {
        using GithubSetup setup = new(GameSamples.Game);
        setup.Runner.Set(
            GameSamples.Game, Swing, new FakeItem(5, "h", "Pick a name", "# Pick a name\n\nName it.\n"));
        using HttpClient client = setup.Start();
        JsonElement entry = await setup.WaitReadable(client, GameSamples.Game);
        Assert.Equal(["Pick a name"], Titles(entry, "user"));
        (HttpStatusCode status, _) = await Story(client, GameSamples.Game, 5);
        Assert.Equal(HttpStatusCode.OK, status);

        await Change(client, new
        {
            project = GameSamples.Game,
            version = Version(entry),
            action = "drop",
            line = Line(entry, 5, "user"),
        });

        Assert.Equal([new JobCall("backlog drop --project=Hopper 5", null)], setup.Runner.Writes);
        await Until(
            async () => Titles(await Entry(client, GameSamples.Game), "user").Count == 0,
            "the dropped task to go");
        (status, _) = await Story(client, GameSamples.Game, 5);
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task File_DropRemovesATaskForYouAndItsStoryFile()
    {
        using TempFactoryRoot root = new();
        string game = AddFileGame(root);
        TempFactoryRoot.AddFile(game, "backlog/005-pick-a-name.md", "# Pick a name\n\nName it.\n");
        TempFactoryRoot.Git(game, "add", "-A");
        TempFactoryRoot.Git(game, "commit", "-q", "-m", "story");
        string story = Path.Combine(game, "backlog", "005-pick-a-name.md");
        using ServerFactory factory = new(root.Path);
        using HttpClient client = factory.CreateTokenClient();
        JsonElement entry = await Entry(client, FileGame);
        Assert.Contains("Pick a name", Titles(entry, "user"));

        await Change(client, new
        {
            project = FileGame,
            version = Version(entry),
            action = "drop",
            line = Line(entry, 5, "user"),
        });

        Assert.DoesNotContain("Pick a name", Titles(await Entry(client, FileGame), "user"));
        Assert.DoesNotContain(
            "[#5]", await File.ReadAllTextAsync(Path.Combine(game, "backlog.md")), StringComparison.Ordinal);
        Assert.False(File.Exists(story));
    }

    [Fact]
    public async Task AFailedReadAfterAGoodOneShowsTheFailureAndTheNextGoodOneTheItems()
    {
        using GithubSetup setup = new(GameSamples.Game);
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
        using GithubSetup setup = new(GameSamples.Game, Factory);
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
            new[] { "backlog show --project=Hopper --stories", "backlog show --project=factory --stories" }));
    }

    [Theory]
    [InlineData(GameSamples.Game)]
    [InlineData(Factory)]
    public async Task Changes_FollowTheReadStateTheItemsAndTheError(string project)
    {
        using GithubSetup setup = new(project);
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
        using GithubSetup setup = new(GameSamples.Game);
        using HttpClient client = setup.Start();

        JsonElement projects = (await Changes(client)).GetProperty("projects");

        Assert.False(projects.TryGetProperty(Factory, out _));
        Assert.True(projects.TryGetProperty(GameSamples.Game, out _));
    }

    /// <summary>The file game beside the GitHub backlog lists its items and takes an edit into its own file.</summary>
    private static async Task AssertFileBacklogWorks(GithubSetup setup, HttpClient client)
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

    private static int Line(JsonElement entry, int number, string group = "open")
    {
        return entry.GetProperty(group).EnumerateArray()
            .Single(item => item.GetProperty("number").GetInt32() == number)
            .GetProperty("line").GetInt32();
    }
}
