using System.Text.RegularExpressions;

namespace PlayRoom.Server;

/// <summary>One <c>[h]</c> backlog line in the <c>GET /api/board</c> response: a task for the user. A feel check
/// (title <c>Feel check: …</c>) carries what to try (its story's <c>## What</c> without the <c>Run:</c> line) and
/// the run command from that line; one from a GitHub backlog has neither, only its title.</summary>
internal sealed record BoardTask(
    string Project, int? Number, string Title, string Rest, bool FeelCheck, string? What, string? Run);

/// <summary>A GitHub backlog whose items could not be shown, and why (<see cref="ViewBacklog.Unread"/>).</summary>
internal sealed record UnreadBacklog(string Project, string Reason);

/// <summary>The <c>GET /api/board</c> response.</summary>
internal sealed record BoardResponse(
    IReadOnlyList<GameJob> Jobs, IReadOnlyList<BoardTask> Tasks, IReadOnlyList<UnreadBacklog> Unread);

/// <summary><c>GET /api/board</c>: every job (from <see cref="GameJobReader"/>) and the <c>[h]</c> lines of every
/// game's backlog and of the factory's own <c>factory/backlog.md</c>; a <c>needs-human</c> job carries its
/// <c>request</c>. A GitHub backlog comes from RoomKit's memory (<see cref="ViewBacklog"/>); one that is not read yet
/// adds no tasks and is listed in <c>unread</c>. Read-only, no parameters.</summary>
internal static partial class BoardEndpoint
{
    public const string Route = "/api/board";

    public const string FeelCheckPrefix = "Feel check:";

    public static void Map(WebApplication app)
    {
        app.MapMethods(Route, [HttpMethods.Get, HttpMethods.Head], (
            FactoryRoot root, GithubBacklogReader github, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(Build(root.Path, github.Snapshot()));
        });
    }

    public static BoardResponse Build(string factoryRoot, GithubBacklogs github)
    {
        return new BoardResponse(Jobs(factoryRoot), Tasks(factoryRoot, github), Unread(factoryRoot, github));
    }

    /// <summary>Every readable job in folder order, each <c>needs-human</c> one with its request's action
    /// (<see cref="JobAction.WithRequest"/>).</summary>
    public static IReadOnlyList<GameJob> Jobs(string factoryRoot)
    {
        List<GameJob> jobs = [];
        foreach (JobFolder folder in GameJobReader.ListFolders(factoryRoot))
        {
            GameJob? job = GameJobReader.Read(folder);
            if (job is not null)
            {
                jobs.Add(JobAction.WithRequest(job, folder));
            }
        }

        return jobs;
    }

    /// <summary>The <c>[h]</c> lines of every project in project order, then the factory's, each in file order; an
    /// unreadable or unread backlog adds none.</summary>
    public static IReadOnlyList<BoardTask> Tasks(string factoryRoot, GithubBacklogs github)
    {
        List<BoardTask> tasks = [];
        foreach (ProjectFolder project in Projects(factoryRoot, github))
        {
            Backlog? backlog = ViewBacklog.Read(github, project);
            if (backlog is null)
            {
                continue;
            }

            foreach (BacklogEntry entry in backlog.User)
            {
                tasks.Add(Task(project, entry, github.IsGithub(project.Name)));
            }
        }

        return tasks;
    }

    /// <summary>The GitHub projects, the factory's row included, whose items the snapshot doesn't have.</summary>
    private static List<UnreadBacklog> Unread(string factoryRoot, GithubBacklogs github)
    {
        List<UnreadBacklog> unread = [];
        foreach (ProjectFolder project in Projects(factoryRoot, github))
        {
            if (ViewBacklog.Unread(github, project.Name) is string reason)
            {
                unread.Add(new UnreadBacklog(project.Name, reason));
            }
        }

        return unread;
    }

    /// <summary>Every project, then the factory when it has a plain folder or a GitHub row.</summary>
    private static List<ProjectFolder> Projects(string factoryRoot, GithubBacklogs github)
    {
        List<ProjectFolder> projects = [.. ProjectFinder.Find(factoryRoot)];
        string factory = Path.Combine(factoryRoot, FactoryBacklog.Name);
        if (github.IsGithub(FactoryBacklog.Name) || PlaytestView.IsPlainFolder(factory))
        {
            projects.Add(new ProjectFolder(FactoryBacklog.Name, factory));
        }

        return projects;
    }

    /// <summary>The task of one <c>[h]</c> entry; for a feel check with a readable story, its What and Run.
    /// RoomKit gives no access to a GitHub story's text, so a GitHub entry never has them, and its project's frozen
    /// story files are not read.</summary>
    private static BoardTask Task(ProjectFolder project, BacklogEntry entry, bool onGithub)
    {
        bool feel = entry.Title.StartsWith(FeelCheckPrefix, StringComparison.Ordinal);
        string? story = feel && !onGithub ? ReadStory(project, entry.Story) : null;
        (string? what, string? run) = story is null ? (null, null) : StoryParts(story);
        return new BoardTask(project.Name, entry.Number, entry.Title, entry.Rest, feel, what, run);
    }

    /// <summary>A story file of the project, only for a link of the form <c>backlog/&lt;nnn&gt;-&lt;slug&gt;.md</c>;
    /// <c>null</c> otherwise or when it can't be read.</summary>
    public static string? ReadStory(ProjectFolder project, string? link)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (link is null || !StoryLink().IsMatch(link)
            || !PlaytestView.IsPlainFolder(Path.Combine(project.Path, "backlog")))
        {
            return null;
        }

        return SafeFileReader.ReadText(Path.Combine(project.Path, "backlog", link["backlog/".Length..]), GameFiles.MaxTextBytes);
    }

    /// <summary>The What of a story without its <c>Run: `cmd`</c> line, and the command of that line.</summary>
    public static (string? What, string? Run) StoryParts(string story)
    {
        string what = string.Join('\n', GameFiles.Section(story, "What")).Trim();
        Match run = RunLine().Match(what);
        if (run.Success)
        {
            what = what.Remove(run.Index, run.Length).Trim();
        }

        return (what.Length == 0 ? null : what, run.Success ? run.Groups[1].Value : null);
    }

    [GeneratedRegex(@"\Abacklog/[0-9]{3,6}-[a-z0-9-]{1,80}\.md\z", RegexOptions.CultureInvariant)]
    private static partial Regex StoryLink();

    [GeneratedRegex(@"^Run: `([^`]+)`[^\n]*", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex RunLine();
}
