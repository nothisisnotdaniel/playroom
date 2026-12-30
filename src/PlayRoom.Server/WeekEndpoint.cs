namespace PlayRoom.Server;

/// <summary><c>GET|HEAD /api/week[?week=YYYYWW]</c>: the weekly plan resolved in process by RoomKit's
/// <see cref="WeekPlanReader"/> (plans from <c>FACTORY_PLANS_DIR</c>, default <c>&lt;root&gt;/plans</c>), with the
/// list of weeks that have a plan. No query: the week whose dates hold today (the <see cref="TimeProvider"/>'s
/// local date). Read-only and <c>no-store</c>. The query is checked by <see cref="WeekPlanReader.TryReadQuery"/>
/// before anything is read; error bodies are RoomKit's fixed texts (<c>invalid</c>, <c>no_plan</c>,
/// <c>week_failed</c>), never a path or exception text. Refs into a GitHub backlog come from RoomKit's memory; while a
/// plan needs one that is unread the answer is <c>502</c> with <c>week_failed</c> and its <c>reason</c>
/// (<c>loading</c> or <c>github_failed</c>).</summary>
internal static class WeekEndpoint
{
    public const string Route = "/api/week";

    public static void Map(WebApplication app)
    {
        app.MapMethods(Route, [HttpMethods.Get, HttpMethods.Head], async (
            FactoryRoot root, IConfiguration config, TimeProvider time, GithubBacklogReader github, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!WeekPlanReader.TryReadQuery(context.Request.Query, out string? week))
            {
                return Results.Content(WeekPlanReader.InvalidBody, "application/json", statusCode: 400);
            }

            WeekAnswer answer = await Reader(root, config).Answer(week, Today(time), github.Snapshot());
            return answer.Response is null
                ? Results.Content(answer.ErrorBody, "application/json", statusCode: answer.StatusCode)
                : Results.Json(answer.Response);
        });
    }

    /// <summary>The reader for the root: plans from <c>FACTORY_PLANS_DIR</c>, the factory backlog from
    /// <c>FACTORY_DEVELOP_DIR</c>, and GameFactory's job states (<c>factory/jobs/&lt;id&gt;/state.json</c>).</summary>
    public static WeekPlanReader Reader(FactoryRoot root, IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(config);
        return new WeekPlanReader(
            root.Path,
            config[WeekPlanReader.PlansConfigKey],
            config[FactoryBacklog.ConfigKey],
            new WeekJobFiles(PlayRoomApp.Jobs.JobsFolderPath, GameJobReader.StateFileName));
    }

    /// <summary>Today as the clock's local date.</summary>
    public static DateOnly Today(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return DateOnly.FromDateTime(time.GetLocalNow().DateTime);
    }
}
