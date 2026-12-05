using System.Net;

namespace PlayRoom.Server.Tests;

/// <summary>The web app shell: PlayRoom's own names and scripts on RoomKit's shared ones, the Games tab, the feel
/// checks section, and nothing of ControlRoom.</summary>
public sealed class WebAppTests
{
    [Fact]
    public async Task Index_IsPlayRoomWithGamesTabAndFeelChecks()
    {
        string index = await GetText("/");

        Assert.Contains("<title>PlayRoom</title>", index, StringComparison.Ordinal);
        Assert.Contains("/play.js", index, StringComparison.Ordinal);
        Assert.Contains("/play.css", index, StringComparison.Ordinal);
        Assert.DoesNotContain("act.js", index, StringComparison.Ordinal);
        Assert.Contains("id=\"games\"", index, StringComparison.Ordinal);
        Assert.Contains("id=\"assets\"", index, StringComparison.Ordinal);
        Assert.Contains("id=\"feel-checks\"", index, StringComparison.Ordinal);
        Assert.DoesNotContain("ControlRoom", index, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/board.js")]
    [InlineData("/app.js")]
    [InlineData("/play.js")]
    [InlineData("/room.js")]
    [InlineData("/status.js")]
    [InlineData("/week.js")]
    [InlineData("/manifest.webmanifest")]
    public async Task OwnFiles_NameNoOtherApp(string path)
    {
        string text = await GetText(path);

        Assert.DoesNotContain("ControlRoom", text, StringComparison.Ordinal);
        Assert.DoesNotContain("controlroom", text, StringComparison.Ordinal);
        Assert.DoesNotContain(":8100", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Board_KnowsTheGameFactoryStagesAndReviewers()
    {
        string board = await GetText("/board.js");

        foreach (string stage in new[] { "spike", "prototype", "design", "build", "playtest", "review", "approve", "needs-human" })
        {
            Assert.Contains("\"" + stage + "\"", board, StringComparison.Ordinal);
        }

        foreach (string reviewer in new[] { "security", "gameplay", "performance", "code", "ux", "art" })
        {
            Assert.Contains("\"" + reviewer + "\"", board, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FactoryProject_IsLabelledAndShownAfterTheGames()
    {
        string room = await GetText("/room.js");
        string board = await GetText("/board.js");
        string app = await GetText("/app.js");
        string play = await GetText("/play.js");

        Assert.Contains("const FactoryName = \"factory\";", room, StringComparison.Ordinal);
        Assert.Contains("const FactoryLabel = \"GameFactory (the factory itself)\";", room, StringComparison.Ordinal);
        Assert.Contains("function projectLabel(name)", room, StringComparison.Ordinal);
        Assert.Contains("function gamesFirst(names)", room, StringComparison.Ordinal);
        // One declaration only: a second const of the same name in another classic script stops the page.
        Assert.DoesNotContain("const FactoryName", board + app + play, StringComparison.Ordinal);

        // Board cards, the board filter, the backlog heading and picker, and the feel checks show the label.
        Assert.Contains("\"card-project\", projectLabel(", board, StringComparison.Ordinal);
        Assert.Contains("name ? projectLabel(name) : BoardTexts.allProjects", board, StringComparison.Ordinal);
        Assert.Contains("return gamesFirst([...names].sort());", board, StringComparison.Ordinal);
        Assert.Contains("Number(a.project === FactoryName) - Number(b.project === FactoryName)", board, StringComparison.Ordinal);
        Assert.Contains("element(\"h2\", null, projectLabel(", app, StringComparison.Ordinal);
        Assert.Contains("option.textContent = projectLabel(name);", app, StringComparison.Ordinal);
        Assert.Contains("readableProjects = gamesFirst(readableNames(projects));", app, StringComparison.Ordinal);
        Assert.Contains("\"play-feel-title\", projectLabel(", play, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Play_DrawsTheGameViews()
    {
        string play = await GetText("/play.js");

        Assert.Contains("function renderPlaytest(", play, StringComparison.Ordinal);
        Assert.Contains("function renderVerdict(", play, StringComparison.Ordinal);
        Assert.Contains("function showGames(", play, StringComparison.Ordinal);
        Assert.Contains("function showAssets(", play, StringComparison.Ordinal);
        Assert.Contains("function showFeelChecks(", play, StringComparison.Ordinal);
        Assert.Contains("/api/shot", play, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Manifest_NamesPlayRoom()
    {
        Assert.Contains("\"PlayRoom\"", await GetText("/manifest.webmanifest"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Index_HasTheThisWeekTabAndLoadsWeekJs()
    {
        string index = await GetText("/");
        string room = await GetText("/room.js");

        Assert.Contains("data-view=\"week\"", index, StringComparison.Ordinal);
        Assert.Contains("<span class=\"tab-label\">This week</span>", index, StringComparison.Ordinal);
        Assert.Contains("<main id=\"week\" hidden></main>", index, StringComparison.Ordinal);
        Assert.Contains("<script src=\"/week.js\" defer></script>", index, StringComparison.Ordinal);
        // week.js comes before app.js, which calls its functions.
        Assert.True(
            index.IndexOf("/week.js", StringComparison.Ordinal) < index.IndexOf("/app.js", StringComparison.Ordinal),
            "week.js loads before app.js");
        Assert.Contains("  \"/week.js\",\n", room, StringComparison.Ordinal);
        Assert.DoesNotContain("const CacheVersion = \"v3\";", room, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Week_AsksTheWeekApiAndRendersGoalsTasksReleases()
    {
        string week = await GetText("/week.js");

        Assert.Contains("const WeekApi = \"/api/week\";", week, StringComparison.Ordinal);
        Assert.Contains("WeekApi + \"?week=\" + encodeURIComponent(week)", week, StringComparison.Ordinal);
        // The arrows and the week list go to #week/YYYYWW, which loads /api/week?week=.
        Assert.Contains("location.hash = weekHash(target);", week, StringComparison.Ordinal);
        Assert.Contains("location.hash = weekHash(picker.value);", week, StringComparison.Ordinal);
        Assert.Contains("button.disabled = target === null;", week, StringComparison.Ordinal);
        // Goals, then tasks, then releases.
        Assert.Contains(
            "return [weekGoals(plan.goals), weekTasks(plan.tasks), weekReleases(plan.releases)];",
            week,
            StringComparison.Ordinal);
        // Yours first, done ones inside a closed <details>.
        Assert.Contains("for (const task of [...mine, ...others])", week, StringComparison.Ordinal);
        Assert.Contains("const fold = element(\"details\", \"week-done\");", week, StringComparison.Ordinal);
        Assert.Contains("fold.open = false;", week, StringComparison.Ordinal);
        Assert.Contains("noPlan: \"No plan for this week\"", week, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", week, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", week, StringComparison.Ordinal);
        Assert.DoesNotContain("outerHTML", week, StringComparison.Ordinal);
    }

    [Fact]
    public async Task App_RoutesTheWeekAndSetsTheBadge()
    {
        string app = await GetText("/app.js");

        Assert.Contains("week: \"This week\"", app, StringComparison.Ordinal);
        Assert.Contains("if (isWeekHash(hash)) {", app, StringComparison.Ordinal);
        Assert.Contains("showWeek(parseWeekHash(location.hash));", app, StringComparison.Ordinal);
        Assert.Contains("setRoomKitBadge(Math.min(count, 999));", app, StringComparison.Ordinal);
        // On start (and after a token is saved) the badge is loaded from the current week.
        Assert.Contains("loadJobCounts();\nloadWeekBadge();\n", app, StringComparison.Ordinal);
        Assert.Contains(
            "const response = await authFetch(WeekApi, { cache: \"no-store\" });", app, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", app, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Week_SetsTheBadgeOnlyForTheCurrentWeek()
    {
        string week = await GetText("/week.js");

        Assert.Contains(
            "if (isCurrentWeekAnswer(week, data, weeks)) {\n    setWeekBadge(data);\n  }",
            week,
            StringComparison.Ordinal);
        Assert.Contains("task && task.owner === WeekOwner && task.status !== \"done\"", week, StringComparison.Ordinal);
    }

    private static async Task<string> GetText(string path)
    {
        using TempFactoryRoot root = new();
        using ServerFactory factory = new(root.Path);
        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }
}
