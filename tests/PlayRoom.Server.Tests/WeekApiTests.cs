using System.Net;
using System.Text.Json;

namespace PlayRoom.Server.Tests;

/// <summary><c>GET /api/week[?week=YYYYWW]</c>: the weekly plan resolved in process by RoomKit's
/// <see cref="WeekPlanReader"/>, behind the token, <c>no-store</c>, with fixed error bodies.</summary>
public sealed class WeekApiTests
{
    [Fact]
    public async Task Week_WithoutToken_Is401()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        using ServerFactory factory = new(root.Path, WeekSamples.InWeek49());
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/week");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Week_NoQuery_IsTheWeekThatHoldsToday()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);

        (HttpStatusCode status, JsonElement body) = await Get(root, WeekSamples.InWeek49(), "/api/week");

        Assert.Equal(HttpStatusCode.OK, status);
        JsonElement[] weeks = [.. body.GetProperty("weeks").EnumerateArray()];
        Assert.Equal([WeekSamples.Week49, WeekSamples.Week50], weeks.Select(w => w.GetProperty("week").GetString()));
        Assert.Equal([true, false], weeks.Select(w => w.GetProperty("current").GetBoolean()));
        Assert.Equal(WeekSamples.Week49From, weeks[0].GetProperty("from").GetString());
        Assert.Equal(WeekSamples.Week49To, weeks[0].GetProperty("to").GetString());
        Assert.Equal(WeekSamples.Week49, body.GetProperty("week").GetString());

        JsonElement plan = body.GetProperty("plan");
        Assert.Equal(WeekSamples.Week49From, plan.GetProperty("week").GetProperty("from").GetString());
        Assert.Equal(
            ["Ship the jump", "Coins in"],
            plan.GetProperty("goals").EnumerateArray().Select(g => g.GetProperty("title").GetString()));
        Assert.Equal(
            ["open", "reached"],
            plan.GetProperty("goals").EnumerateArray().Select(g => g.GetProperty("status").GetString()));
        Dictionary<string, JsonElement> tasks = plan.GetProperty("tasks").EnumerateArray()
            .ToDictionary(t => t.GetProperty("text").GetString()!);
        Assert.Equal(7, tasks.Count);
        Assert.Equal("open", tasks["Fix the jump"].GetProperty("status").GetString());
        Assert.Equal("Jump feels floaty", tasks["Fix the jump"].GetProperty("item").GetProperty("title").GetString());
        Assert.Equal("done", tasks["Coins"].GetProperty("status").GetString());
        Assert.Equal("blocked", tasks["Boss"].GetProperty("status").GetString());
        Assert.Equal(["Hopper#1"], tasks["Boss"].GetProperty("waitsFor").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal("done", tasks["Call the tester"].GetProperty("status").GetString());
        Assert.Equal("collaborator", tasks["Draw the boss"].GetProperty("owner").GetString());
        JsonElement release = plan.GetProperty("releases").EnumerateArray().Single();
        Assert.Equal("Hopper", release.GetProperty("project").GetString());
        Assert.Equal("missing", release.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Week_NoPlanHoldsToday_HasNullWeekAndPlanButListsTheWeeks()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);

        (HttpStatusCode status, JsonElement body) = await Get(root, WeekSamples.NoPlan(), "/api/week");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("week").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("plan").ValueKind);
        JsonElement[] weeks = [.. body.GetProperty("weeks").EnumerateArray()];
        Assert.Equal(2, weeks.Length);
        Assert.All(weeks, w => Assert.False(w.GetProperty("current").GetBoolean()));
    }

    [Fact]
    public async Task Week_ListedWeek_IsThatWeeksPlan()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);

        (HttpStatusCode status, JsonElement body) =
            await Get(root, WeekSamples.InWeek49(), "/api/week?week=" + WeekSamples.Week50);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(WeekSamples.Week50, body.GetProperty("week").GetString());
        JsonElement plan = body.GetProperty("plan");
        Assert.Equal(WeekSamples.Week50From, plan.GetProperty("week").GetProperty("from").GetString());
        Assert.Equal(
            ["Polish", "Review"],
            plan.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("text").GetString()));
        // Today is still in week 49: the list marks that week, not the one asked for.
        Assert.Equal(
            [true, false],
            body.GetProperty("weeks").EnumerateArray().Select(w => w.GetProperty("current").GetBoolean()));
    }

    [Fact]
    public async Task Week_WellFormedButNotListed_Is404NoPlan()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);

        await AssertError(root, WeekSamples.InWeek49(), "/api/week?week=202701", HttpStatusCode.NotFound, "no_plan");
    }

    [Theory]
    [InlineData("?week=2026")]
    [InlineData("?week=202654")]
    [InlineData("?week=..%2Fx")]
    [InlineData("?week=../x")]
    [InlineData("?week=20264a")]
    [InlineData("?week=")]
    [InlineData("?week=202649&week=202650")]
    [InlineData("?week=202649&week=202649")]
    [InlineData("?other=1")]
    public async Task Week_MalformedOrRepeatedQuery_Is400Invalid(string query)
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);

        await AssertError(root, WeekSamples.InWeek49(), "/api/week" + query, HttpStatusCode.BadRequest, "invalid");
    }

    [Fact]
    public async Task Week_PlansIsAFile_Is502WeekFailed()
    {
        using TempFactoryRoot root = new();
        root.AddProject("Hopper", "# Hopper\n", WeekSamples.Backlog);
        File.WriteAllText(root.PlansPath, "not a folder\n");

        await AssertError(root, WeekSamples.InWeek49(), "/api/week", HttpStatusCode.BadGateway, "week_failed");
    }

    [Fact]
    public async Task Week_PlansFolderMissing_Is502WeekFailed()
    {
        using TempFactoryRoot root = new();
        root.AddProject("Hopper", "# Hopper\n", WeekSamples.Backlog);

        await AssertError(root, WeekSamples.InWeek49(), "/api/week", HttpStatusCode.BadGateway, "week_failed");
    }

    [Theory]
    [InlineData("/api/week")]
    [InlineData("/api/week?week=202649")]
    public async Task Week_PlanWithAnUnknownKey_Is502WeekFailed(string path)
    {
        using TempFactoryRoot root = new();
        root.AddProject("Hopper", "# Hopper\n", WeekSamples.Backlog);
        root.AddPlan(
            WeekSamples.Week49, WeekSamples.Week49From, WeekSamples.Week49To,
            "[]", "[{\"text\": \"T\", \"owner\": \"you\", \"extra\": 1}]", "[]");

        await AssertError(root, WeekSamples.InWeek49(), path, HttpStatusCode.BadGateway, "week_failed");
    }

    [Fact]
    public async Task Week_TaskWhoseStoryAJobBuilds_IsRunning()
    {
        using TempFactoryRoot root = new();
        WeekSamples.AddWeeks(root);
        root.AddJob(
            WeekSamples.RunningJob,
            "{\"project\": \"Hopper\", \"stage\": \"build\", \"stories\": [\"Hopper/backlog/001-jump.md\"]}");

        (HttpStatusCode status, JsonElement body) = await Get(root, WeekSamples.InWeek49(), "/api/week");

        Assert.Equal(HttpStatusCode.OK, status);
        Dictionary<string, string?> statuses = body.GetProperty("plan").GetProperty("tasks").EnumerateArray()
            .ToDictionary(t => t.GetProperty("text").GetString()!, t => t.GetProperty("status").GetString());
        Assert.Equal("running", statuses["Fix the jump"]);
        Assert.Equal("running", statuses["Build the jump"]);
        Assert.Equal("done", statuses["Coins"]);
    }

    [Fact]
    public async Task WeekSources_StartNoPythonOrProcess()
    {
        string folder = Path.Combine(RepoRoot.Find(), "src", "PlayRoom.Server");
        foreach (string name in new[] { "WeekEndpoint.cs", "WeekBadge.cs" })
        {
            string text = await File.ReadAllTextAsync(Path.Combine(folder, name));

            Assert.DoesNotContain("job.py", text, StringComparison.Ordinal);
            Assert.DoesNotContain("python", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ProcessStartInfo", text, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Diagnostics.Process", text, StringComparison.Ordinal);
        }
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> Get(
        TempFactoryRoot root, TimeProvider clock, string path)
    {
        using ServerFactory factory = new(root.Path, clock);
        using HttpClient client = factory.CreateTokenClient();
        using HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, document.RootElement.Clone());
    }

    /// <summary>Asserts the status, the exact fixed body <c>{"error":"&lt;code&gt;"}</c> (so no path or exception
    /// text) and <c>no-store</c>.</summary>
    private static async Task AssertError(
        TempFactoryRoot root, TimeProvider clock, string path, HttpStatusCode expected, string code)
    {
        using ServerFactory factory = new(root.Path, clock);
        using HttpClient client = factory.CreateTokenClient();
        using HttpResponseMessage response = await client.GetAsync(path);
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("{\"error\":\"" + code + "\"}", body);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(root.Path, body, StringComparison.Ordinal);
    }
}
