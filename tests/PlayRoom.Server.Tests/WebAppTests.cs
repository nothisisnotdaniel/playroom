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
        Assert.Contains("id=\"games\"", index, StringComparison.Ordinal);
        Assert.Contains("id=\"assets\"", index, StringComparison.Ordinal);
        Assert.Contains("id=\"feel-checks\"", index, StringComparison.Ordinal);
        Assert.DoesNotContain("ControlRoom", index, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/board.js")]
    [InlineData("/act.js")]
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

    [Fact]
    public async Task Act_IsLoadedAfterBoardJsAndCached()
    {
        string index = await GetText("/");
        string room = await GetText("/room.js");

        Assert.Contains("<script src=\"/board.js\" defer></script>\n  <script src=\"/act.js\" defer></script>\n", index,
            StringComparison.Ordinal);
        Assert.True(
            index.IndexOf("/act.js", StringComparison.Ordinal) < index.IndexOf("/app.js", StringComparison.Ordinal),
            "act.js loads before app.js");
        Assert.Contains("  \"/board.js\",\n  \"/act.js\",\n", room, StringComparison.Ordinal);
        Assert.DoesNotContain("const CacheVersion = \"v4\";", room, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Act_HasTheDecisionSectionWithFixedTexts()
    {
        string act = await GetText("/act.js");

        Assert.Contains("const ActRoute = \"/api/job/act\";", act, StringComparison.Ordinal);
        Assert.Contains("heading: \"Your decision\"", act, StringComparison.Ordinal);
        Assert.Contains("hintStart: \"Nothing happens until the next /game session for \"", act, StringComparison.Ordinal);
        Assert.Contains("hintEnd: \" runs.\"", act, StringComparison.Ordinal);
        Assert.Contains("ActTexts.hintStart + actProject(job) + ActTexts.hintEnd", act, StringComparison.Ordinal);
        Assert.Contains("waitingStart: \"Waiting for the next /game session for \"", act, StringComparison.Ordinal);
        Assert.Contains("ActTexts.waitingStart + actProject(job) + \": \" + label + (when ? ActTexts.sent + when : \"\")",
            act, StringComparison.Ordinal);
        Assert.Contains("approveSent: \"Approve\"", act, StringComparison.Ordinal);
        Assert.Contains("reworkSent: \"Rework\"", act, StringComparison.Ordinal);
        Assert.Contains("sent: \" sent \"", act, StringComparison.Ordinal);
        Assert.Contains("cancel: \"Cancel request\"", act, StringComparison.Ordinal);
        Assert.Contains("noteTooLong: \"Shorten your note to 1,000 characters or fewer.\"", act, StringComparison.Ordinal);
        Assert.Contains("const ActNoteMaxLength = 1000;", act, StringComparison.Ordinal);
        // Approve only after a confirm; Send off while the note is blank or too long.
        Assert.Contains("if (window.confirm(ActTexts.confirmApprove)) {", act, StringComparison.Ordinal);
        Assert.Contains("send.disabled = true;", act, StringComparison.Ordinal);
        Assert.Contains("send.disabled = actSending || state.empty || state.tooLong;", act, StringComparison.Ordinal);
        // One fixed text per error code.
        foreach (string code in new[] { "invalid", "\"not found\"", "not_waiting", "changed", "pending", "not_pending", "write_failed" })
        {
            Assert.Contains("  " + code + ": \"", act, StringComparison.Ordinal);
        }

        // The note is shown as text only.
        Assert.Contains("element(\"p\", \"act-note-text\", note)", act, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", act, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", act, StringComparison.Ordinal);
        Assert.DoesNotContain("outerHTML", act, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Board_MountsTheDecisionAndShowsTheSentChip()
    {
        string board = await GetText("/board.js");

        Assert.Contains("const decision = renderJobDecision(data);", board, StringComparison.Ordinal);
        Assert.Contains("approveSent: \"Approve sent\"", board, StringComparison.Ordinal);
        Assert.Contains("reworkSent: \"Rework sent\"", board, StringComparison.Ordinal);
        Assert.Contains("element(\"span\", \"chip chip-sent card-request\", sent)", board, StringComparison.Ordinal);
        // A live refresh waits while a note is typed, the section has focus or a send runs.
        Assert.Contains("if (refresh && !force && jobDecisionBusy()) {", board, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", board, StringComparison.Ordinal);
    }

    [Fact]
    public async Task App_ShowsOneFixedTextPerGithubReason()
    {
        string app = await GetText("/app.js");

        Assert.Contains("githubLoading: \"Loading the backlog…\"", app, StringComparison.Ordinal);
        Assert.Contains(
            "githubFailed: \"Couldn't read this backlog from GitHub. It will try again shortly.\"",
            app,
            StringComparison.Ordinal);
        Assert.Contains("noGithubStory: \"This item has no story on GitHub.\"", app, StringComparison.Ordinal);
        Assert.Contains("storyFailed: \"Can't load this story.\"", app, StringComparison.Ordinal);
        Assert.Contains("return Texts.githubLoading;", app, StringComparison.Ordinal);
        Assert.Contains("return Texts.githubFailed;", app, StringComparison.Ordinal);
        // Backlogs: the text alone, before the edit button, plan, groups, "No backlog lines." and Add form.
        string section = Function(app, "renderProject");
        int text = section.IndexOf(
            "section.appendChild(element(\"p\", reasonClass(project.reason), reason));\n      return section;",
            StringComparison.Ordinal);
        Assert.True(text > 0, "the reason text ends the section");
        foreach (string later in new[] { "editToggle(", "renderPlan(", "renderGroup(", "Texts.noLines", "addForm(" })
        {
            Assert.True(section.IndexOf(later, StringComparison.Ordinal) > text, later + " comes after the reason text");
        }

        // The project stays in the picker, and the older reasons keep their texts.
        Assert.Contains("|| reasonText(project) !== null)", Function(app, "readableNames"), StringComparison.Ordinal);
        string reasons = Function(app, "reasonText");
        Assert.Contains("project.reason === \"no_worktree\"", reasons, StringComparison.Ordinal);
        Assert.Contains("project.reason === \"not_develop\"", reasons, StringComparison.Ordinal);
        Assert.Contains("element(\"p\", \"error\", Texts.unreadable)", section, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Story_MapsEveryFailureToAFixedText()
    {
        string app = await GetText("/app.js");
        string view = Function(app, "storyProblemView");

        Assert.Contains("problem.status === 503 ? githubReasonText(problem.reason) : null", view, StringComparison.Ordinal);
        Assert.Contains(
            "if (problem.status === 404 && problem.reason === \"github_backlog\") {", view, StringComparison.Ordinal);
        Assert.Contains("text: Texts.noGithubStory, waits: false", view, StringComparison.Ordinal);
        Assert.Contains("text: Texts.storyFailed, waits: false", view, StringComparison.Ordinal);
        // The server's own texts of a failed read are never used.
        Assert.DoesNotContain("project.error", app, StringComparison.Ordinal);
        Assert.DoesNotContain(".message", app, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Story_WaitingForGithubIsFetchedAgainOnLiveChecks()
    {
        string app = await GetText("/app.js");
        string retry = Function(app, "retryWaitingStory");

        Assert.Contains(
            "if (old === null) {\n    return retryWaitingStory(target);",
            Function(app, "refreshStory"),
            StringComparison.Ordinal);
        Assert.Contains("return true;", retry, StringComparison.Ordinal);
        // Only the story or a 404 ends the waiting; false makes live.js ask again on the next check.
        Assert.Contains(
            "storyWaits = !(problem instanceof StoryProblem && problem.status === 404);",
            retry,
            StringComparison.Ordinal);
        // Both outcomes are dropped once the user has left the story.
        Assert.Equal(3, retry.Split("request !== storyRequest").Length);
        // The whole page as on a direct load, and no timer of its own.
        Assert.Contains("showLoadedStory(", retry, StringComparison.Ordinal);
        Assert.Contains("showLoadedStory(target, data, true);", Function(app, "loadStory"), StringComparison.Ordinal);
        Assert.DoesNotContain("setTimeout", app, StringComparison.Ordinal);
        Assert.DoesNotContain("setInterval", app, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FeelChecks_ShowALinePerUnreadBacklogWithoutAnEmptyHeading()
    {
        string play = await GetText("/play.js");
        string line = Function(play, "unreadLine");
        string checks = Function(play, "showFeelChecks");

        Assert.Contains("reasonClass(item.reason), projectLabel(asText(item.project)) + \": \"", line, StringComparison.Ordinal);
        Assert.Contains("+ githubReasonText(item.reason)", line, StringComparison.Ordinal);
        // Only the two known reasons, and the section shows for them alone, without the "Feel checks (0)" heading.
        Assert.Contains("&& githubReasonText(item.reason) !== null);", checks, StringComparison.Ordinal);
        Assert.Contains(
            "section.hidden = feelTasks.length === 0 && lines.length === 0;", checks, StringComparison.Ordinal);
        int alone = checks.IndexOf("section.replaceChildren(...lines);\n    return;", StringComparison.Ordinal);
        Assert.True(alone > 0, "the lines can stand alone");
        Assert.True(checks.IndexOf("PlayTexts.feelChecks", StringComparison.Ordinal) > alone, "before the heading");
        Assert.Contains("[details, ...lines]", checks, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Views_ShowTheReasonOfAnUnreadBacklog()
    {
        string play = await GetText("/play.js");
        string week = await GetText("/week.js");

        Assert.Contains("followUpUnread: \"couldn't read the backlog\"", play, StringComparison.Ordinal);
        Assert.Contains(
            "(unread ? PlayTexts.followUpUnread : PlayTexts.followUpMissing)",
            Function(play, "renderVerdict"),
            StringComparison.Ordinal);
        Assert.Contains("const unread = githubReasonText(game.backlogReason);", Function(play, "gameCard"), StringComparison.Ordinal);
        // This week: the fixed text of a known reason, never the body's own text.
        Assert.Contains(
            "githubReasonText(body.reason) !== null ? body.reason : null",
            Function(week, "weekReason"),
            StringComparison.Ordinal);
        Assert.Contains(
            "main.replaceChildren(element(\"p\", reasonClass(reason), githubReasonText(reason)));",
            Function(week, "showWeek"),
            StringComparison.Ordinal);
        Assert.DoesNotContain(".message", week, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnreadViews_AreFetchedAgainOnLiveChecks()
    {
        string app = await GetText("/app.js");
        string refresh = Function(app, "refreshUnreadView");

        Assert.Contains("roomKitHooks.on(\"backlogChecked\", refreshUnreadView);", app, StringComparison.Ordinal);
        foreach (string call in new[]
        {
            "currentView === \"backlogs\" && feelUnread) {\n    await showFeelChecks();",
            "currentView === \"games\" && gamesUnread) {\n    await showGames(true);",
            "currentView === \"week\" && weekUnread) {\n    await showWeek(parseWeekHash(location.hash), true);",
            "currentView === \"job\" && jobUnread && openJobId !== null) {\n    await loadJob(openJobId, true);",
        })
        {
            Assert.Contains(call, refresh, StringComparison.Ordinal);
        }

        // The flags come from the last answer, and the page's scripts have no timer for this.
        string play = await GetText("/play.js");
        string week = await GetText("/week.js");
        string load = Function(await GetText("/board.js"), "loadJob");
        Assert.Contains("feelUnread = unread.length > 0;", Function(play, "showFeelChecks"), StringComparison.Ordinal);
        Assert.Contains("gamesUnread = games.some(", Function(play, "showGames"), StringComparison.Ordinal);
        Assert.Contains("weekUnread = reason !== null;", Function(week, "showWeek"), StringComparison.Ordinal);
        Assert.Contains("jobUnread = Boolean(data && data.followUp)", load, StringComparison.Ordinal);
        Assert.DoesNotContain("setInterval", play, StringComparison.Ordinal);
        Assert.DoesNotContain("setInterval", week, StringComparison.Ordinal);
        // A refetch is no forced refresh, so it waits while the decision section is in use.
        Assert.Contains("if (refresh && !force && jobDecisionBusy()) {", load, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_FollowsThePickedProjectOnlyWhenItChanges()
    {
        string app = await GetText("/app.js");

        Assert.Contains(
            "const chosen = chosenBacklogProject() ?? \"\";\n  if (chosen !== searchedProject) {\n"
                + "    searchedProject = chosen;\n    setRoomKitSearchProject(chosen);",
            Function(app, "updateSearchProject"),
            StringComparison.Ordinal);
        Assert.Equal(2, app.Split("setRoomKitSearchProject(chosen)").Length);
        foreach (string caller in new[] { "applyBacklogChoice", "showProjects", "refreshBacklogs" })
        {
            Assert.Contains("updateSearchProject();", Function(app, caller), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Edit_OffersDropForSuggestedApprovedAndUserItems()
    {
        string edit = await GetText("/edit.js");

        Assert.Contains("const question = DropQuestions.get(mark);", edit, StringComparison.Ordinal);
        Assert.Contains("[\"?\", EditTexts.confirmDrop],", edit, StringComparison.Ordinal);
        Assert.Contains("[\" \", EditTexts.confirmDropApproved],", edit, StringComparison.Ordinal);
        Assert.Contains("[\"h\", EditTexts.confirmDropUser],", edit, StringComparison.Ordinal);
        Assert.Contains(
            "Drop this task? It is removed from the backlog and not marked as done.", edit, StringComparison.Ordinal);
        Assert.Contains("send({ action: \"drop\" });", edit, StringComparison.Ordinal);
    }

    /// <summary>The text of a top-level function of a script, up to its closing brace.</summary>
    private static string Function(string script, string name)
    {
        int start = script.IndexOf("function " + name + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, name + " exists");
        int end = script.IndexOf("\n}\n", start, StringComparison.Ordinal);
        Assert.True(end > start, name + " ends");
        return script[start..end];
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
