namespace PlayRoom.Server.Tests;

/// <summary>The repository root: found by walking up from the test output to the folder that holds
/// <c>PlayRoom.slnx</c>.</summary>
internal static class RepoRoot
{
    public static string Find()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "PlayRoom.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        return folder.FullName;
    }
}
