using System.Net;
using Microsoft.Extensions.DependencyInjection;

namespace PlayRoom.Server.Tests;

/// <summary>The app badge source: the current week's open tasks you own, resolved from the test host's services as
/// RoomKit's push sender gets it.</summary>
public sealed class WeekBadgeTests
{
    [Fact]
    public async Task Badge_CountsYourTasksThatAreNotDone()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());

        Assert.Equal(WeekSamples.Week49Badge, await Badge(factory).Current(CancellationToken.None));
    }

    [Fact]
    public async Task Badge_CountsARunningTaskOfYours()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        root.AddJob(
            WeekSamples.RunningJob,
            "{\"project\": \"Hopper\", \"stage\": \"build\", \"stories\": [\"Hopper/backlog/001-jump.md\"]}");
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());

        Assert.Equal(WeekSamples.Week49Badge, await Badge(factory).Current(CancellationToken.None));
    }

    [Fact]
    public async Task Badge_IsZeroWhenNoPlanHoldsToday()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        using ServerFactory factory = new(root.Path, WeekSamples.NoPlan());

        Assert.Equal(0, await Badge(factory).Current(CancellationToken.None));
    }

    [Fact]
    public async Task Badge_IsNullWhenThePlansFolderIsBroken()
    {
        using TempFactoryRoot root = new();
        root.AddProject("Hopper", "# Hopper\n", WeekSamples.Backlog);
        File.WriteAllText(root.PlansPath, "not a folder\n");
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());

        Assert.Null(await Badge(factory).Current(CancellationToken.None));
    }

    [Fact]
    public async Task Badge_IsNullWhenTheCurrentPlanBreaksTheRules()
    {
        using TempFactoryRoot root = new();
        root.AddProject("Hopper", "# Hopper\n", WeekSamples.Backlog);
        root.AddPlan(
            WeekSamples.Week49, WeekSamples.Week49From, WeekSamples.Week49To,
            "[]", "[{\"text\": \"T\", \"owner\": \"you\", \"extra\": 1}]", "[]");
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());

        Assert.Null(await Badge(factory).Current(CancellationToken.None));
    }

    [Fact]
    public async Task Badge_StopsReadingWhenCancelled()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());
        IPushBadgeSource badge = Badge(factory);
        Assert.Equal(WeekSamples.Week49Badge, await badge.Current(CancellationToken.None));

        // The plan is readable, so only a reader that sees the token gives no badge.
        Assert.Null(await badge.Current(new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task Badge_AlwaysCountsTheCurrentWeek()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());
        using HttpClient client = factory.CreateTokenClient();
        using HttpResponseMessage response = await client.GetAsync("/api/week?week=" + WeekSamples.Week50);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Week 50 has one task of yours; the badge still counts week 49, the week that holds today.
        Assert.Equal(WeekSamples.Week49Badge, await Badge(factory).Current(CancellationToken.None));
    }

    [Fact]
    public void Count_IgnoresOtherOwnersAndDoneTasks()
    {
        WeekPlan plan = new(
            new WeekDates(WeekSamples.Week49From, WeekSamples.Week49To),
            "202649_2026-12-01-2026-12-07.json",
            [],
            [
                PlanTask("you", "open"), PlanTask("you", "running"), PlanTask("you", "blocked"), PlanTask("you", "done"),
                PlanTask("collaborator", "open"), PlanTask("factory", "running"),
            ],
            []);

        Assert.Equal(3, WeekBadge.Count(plan));
    }

    /// <summary>AC-8: RoomKit's push sender takes the one registered <see cref="IPushBadgeSource"/> and puts its
    /// count on every push as <c>"badge":&lt;count&gt;</c>. RoomKit's <c>PushSender</c> and <c>PushTransport</c> are
    /// internal (no public constructor takes a fake transport), so this checks that the source RoomKit resolves is
    /// PlayRoom's <see cref="WeekBadge"/>, one instance, with the current week's count.</summary>
    [Fact]
    public async Task PushBadgeSource_IsTheWeekBadge()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());

        IPushBadgeSource[] sources = [.. factory.Services.GetServices<IPushBadgeSource>()];

        IPushBadgeSource source = Assert.Single(sources);
        Assert.IsType<WeekBadge>(source);
        Assert.Equal(WeekSamples.Week49Badge, await source.Current(CancellationToken.None));
    }

    private static IPushBadgeSource Badge(ServerFactory factory)
    {
        return factory.Services.GetRequiredService<IPushBadgeSource>();
    }

    private static WeekTask PlanTask(string owner, string status)
    {
        return new WeekTask(owner + " " + status, owner, null, null, status, [], null);
    }
}
