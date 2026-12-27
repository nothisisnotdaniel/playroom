using System.Security.Cryptography;
using System.Text;

namespace PlayRoom.Server;

/// <summary><c>GET /api/changes</c>: cheap change fingerprints (<see cref="ChangeFingerprint"/>) the web app polls to
/// know when to fetch the board, the backlogs or the open story again. Read-only, no parameters; file metadata
/// only, never file content; per project also the <c>claims</c> fingerprint of its claim state
/// (<see cref="ClaimWatcher"/>, memory only, no git). A GitHub backlog's fingerprints come from RoomKit's memory, never
/// from job.py; when the factory's own row says github there is a <c>factory</c> entry too
/// (<see cref="WithFactory"/>).</summary>
internal static class ChangesEndpoint
{
    public const string Route = "/api/changes";

    public static void Map(WebApplication app)
    {
        app.MapMethods(Route, [HttpMethods.Get, HttpMethods.Head], (
            FactoryRoot root, BacklogWorktree worktree, ClaimWatcher claims, GithubBacklogReader github,
            HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(WithFactory(
                ChangeFingerprint.Build(root.Path, worktree, claims), github.Snapshot(), claims));
        });
    }

    /// <summary>Adds the factory's own entry when its backlog is on GitHub; RoomKit lists only project folders. RoomKit
    /// has no public fingerprint of the story texts, so <c>stories</c> follows <c>backlog</c>.</summary>
    private static ChangesResponse WithFactory(ChangesResponse changes, GithubBacklogs github, ClaimWatcher claims)
    {
        if (!github.IsGithub(FactoryBacklog.Name))
        {
            return changes;
        }

        string backlog = Fingerprint(github.State(FactoryBacklog.Name));
        Dictionary<string, ProjectChanges> projects = new(changes.Projects, StringComparer.Ordinal)
        {
            [FactoryBacklog.Name] = new ProjectChanges(
                backlog, backlog, ChangeFingerprint.Claims(claims.State(FactoryBacklog.Name))),
        };
        return changes with { Projects = projects };
    }

    /// <summary>A SHA-256 over the read state, the items' version and the error: it changes when one of them
    /// does. The error itself is never shown.</summary>
    private static string Fingerprint(GithubBacklog state)
    {
        string text = string.Join('\0', "factory", state.State.ToString(), state.Version, state.Error);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
