using System.Net.Http.Json;
using System.Text.Json;

namespace PlayRoom.Server.Tests;

/// <summary>A root with <c>Hopper</c>, the factory's own frozen backlog (in the root and in the develop folder) and
/// the file game; the named projects are GitHub rows whose items are not those of the files.</summary>
internal sealed class GithubSetup : IDisposable
{
    public const string Factory = "factory";

    /// <summary>A second game whose backlog is still a file.</summary>
    public const string FileGame = "Skipper";

    /// <summary>How often RoomKit reads a GitHub backlog (job.py's <c>CACHE_AGE</c>).</summary>
    public static readonly TimeSpan ReadInterval = TimeSpan.FromSeconds(30);

    /// <summary>The longest a test waits for work behind a background task.</summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan PollPause = TimeSpan.FromMilliseconds(10);

    public static readonly FakeItem Swing = new(2, " ", "Swing higher", "# Swing higher\n\nFrom GitHub.\n", "feature");

    public static readonly FakeItem Lantern = new(7, "?", "Lantern glow", "# Lantern glow\n\nSoft light.\n");

    public static readonly FakeItem Bare = new(9, " ", "No story yet");

    private readonly string develop;

    private ServerFactory? server;

    public GithubSetup(params string[] githubProjects)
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

    /// <summary>The services of the started server.</summary>
    public IServiceProvider Services => server!.Services;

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

    /// <summary>Adds <see cref="FileGame"/> with a story for its approved item, as a git repo on <c>develop</c>.</summary>
    public static string AddFileGame(TempFactoryRoot root)
    {
        string game = root.AddProject(FileGame, "# Skipper\n", GameSamples.Backlog);
        TempFactoryRoot.AddFile(game, "backlog/002-jump-arc.md", "# Jump arc\n\nHigher.\n");
        TempFactoryRoot.InitGit(game, "develop");
        return game;
    }

    public static async Task<JsonElement> Entry(HttpClient client, string project)
    {
        JsonElement backlogs = await client.GetFromJsonAsync<JsonElement>("/api/backlogs");
        return backlogs.GetProperty("projects").EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == project);
    }

    public static async Task Until(Func<Task<bool>> done, string what)
    {
        using CancellationTokenSource limit = new(WaitLimit);
        while (!await done())
        {
            Assert.False(limit.IsCancellationRequested, "Timed out waiting for " + what);
            await Task.Delay(PollPause);
        }
    }
}
