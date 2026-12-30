namespace PlayRoom.Server;

/// <summary>The app badge on every push RoomKit sends: the number of tasks in the current week's plan that are the
/// owner's (<c>owner == "you"</c>) and not done. Always the week whose dates hold today, never a week a client asked
/// for. <c>0</c> when no plan holds today; <c>null</c> (no badge) when the week can't be read,
/// also while a GitHub backlog it needs is unread.</summary>
internal sealed class WeekBadge(FactoryRoot root, IConfiguration config, TimeProvider time, GithubBacklogReader github)
    : IPushBadgeSource
{
    public const string Owner = "you";

    public const string DoneStatus = "done";

    public async Task<int?> Current(CancellationToken cancellationToken)
    {
        try
        {
            WeekAnswer answer = await WeekEndpoint.Reader(root, config)
                .Answer(null, WeekEndpoint.Today(time), github.Snapshot(), cancellationToken)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            if (answer.Response is null)
            {
                return null;
            }

            return answer.Response.Plan is null ? 0 : Count(answer.Response.Plan);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Any failure means no badge; RoomKit then sends the push without one.
            return null;
        }
    }

    /// <summary>The plan's tasks that are the owner's and not done.</summary>
    public static int Count(WeekPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Tasks.Count(task => string.Equals(task.Owner, Owner, StringComparison.Ordinal)
            && !string.Equals(task.Status, DoneStatus, StringComparison.Ordinal));
    }
}
