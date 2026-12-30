namespace PlayRoom.Server;

/// <summary>The backlog a PlayRoom view shows, from one snapshot of RoomKit's GitHub memory: a project whose
/// <c>factory/projects.json</c> row says <c>github</c> comes only from the snapshot, never from its frozen files; every
/// other project is read from its files.</summary>
internal static class ViewBacklog
{
    public const string Loading = "loading";

    public const string GithubFailed = "github_failed";

    /// <summary>Why a GitHub project has no items in this snapshot (<see cref="Loading"/> or
    /// <see cref="GithubFailed"/>, never job.py's error); <c>null</c> when it was read or is no GitHub project.</summary>
    public static string? Unread(GithubBacklogs github, string project)
    {
        ArgumentNullException.ThrowIfNull(github);
        if (!github.IsGithub(project))
        {
            return null;
        }

        return github.State(project).State switch
        {
            GithubReadState.Ready => null,
            GithubReadState.Loading => Loading,
            _ => GithubFailed,
        };
    }

    /// <summary>The project's items; <c>null</c> while a GitHub backlog is unread (<see cref="Unread"/>) or when a
    /// file backlog can't be read.</summary>
    public static Backlog? Read(GithubBacklogs github, ProjectFolder project)
    {
        ArgumentNullException.ThrowIfNull(github);
        ArgumentNullException.ThrowIfNull(project);
        return github.IsGithub(project.Name) ? FromGithub(github, project.Name) : BacklogReader.Read(project);
    }

    /// <summary>The items of a GitHub project; <c>null</c> while they are unread.</summary>
    public static Backlog? FromGithub(GithubBacklogs github, string project)
    {
        return Unread(github, project) is null ? github.State(project).Backlog : null;
    }
}
