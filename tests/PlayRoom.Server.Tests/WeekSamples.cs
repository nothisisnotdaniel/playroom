namespace PlayRoom.Server.Tests;

/// <summary>A clock that always reads one fixed instant, with UTC as its local time zone, so the local date never
/// depends on the machine's time or zone.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    /// <summary>Noon UTC on the given day.</summary>
    public static FixedClock On(int year, int month, int day)
    {
        return new FixedClock(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero));
    }
}

/// <summary>Weekly plans for the week tests: a game <c>Hopper</c> (no git repo) with a backlog, and plans for weeks
/// 202649 (2026-12-01 to 2026-12-07, Tuesday to Monday) and 202650, written by the test, never copied from a real
/// root.</summary>
internal static class WeekSamples
{
    public const string Week49 = "202649";

    public const string Week49From = "2026-12-01";

    public const string Week49To = "2026-12-07";

    public const string Week50 = "202650";

    public const string Week50From = "2026-12-08";

    public const string Week50To = "2026-12-14";

    /// <summary>A GameFactory job id that builds Hopper's item 1.</summary>
    public const string RunningJob = "101-run-item.0123456789abcdef0123456789abcdef";

    public const string Backlog =
        "# Hopper backlog\n\n"
        + "- [ ] [#1](backlog/001-jump.md) Jump feels floaty\n"
        + "- [x] [#2](backlog/002-coins.md) Coins\n"
        + "- [ ] [#3](backlog/003-boss.md) Boss fight (after: #1)\n";

    /// <summary>Week 49's goals: one open, one reached.</summary>
    public const string Goals =
        "[{\"title\": \"Ship the jump\", \"status\": \"open\", \"note\": \"\"},"
        + " {\"title\": \"Coins in\", \"status\": \"reached\", \"note\": \"done Monday\"}]";

    /// <summary>Week 49's tasks: yours open (#1), yours done (#2), yours blocked (#3, after #1), yours done without a
    /// ref, yours open without a ref, a collaborator's open one and the factory's open one. Three are yours and
    /// not done.</summary>
    public const string Tasks =
        "[{\"text\": \"Fix the jump\", \"owner\": \"you\", \"ref\": \"Hopper#1\"},"
        + " {\"text\": \"Coins\", \"owner\": \"you\", \"ref\": \"Hopper#2\"},"
        + " {\"text\": \"Boss\", \"owner\": \"you\", \"ref\": \"Hopper#3\"},"
        + " {\"text\": \"Call the tester\", \"owner\": \"you\", \"done\": true},"
        + " {\"text\": \"Play the build\", \"owner\": \"you\", \"done\": false},"
        + " {\"text\": \"Draw the boss\", \"owner\": \"collaborator\", \"done\": false},"
        + " {\"text\": \"Build the jump\", \"owner\": \"factory\", \"ref\": \"Hopper#1\"}]";

    public const int Week49Badge = 3;

    /// <summary>One release line for Hopper, which has no git repo (status <c>missing</c>).</summary>
    public const string Releases = "[{\"project\": \"Hopper\", \"version\": \"1.0.0\"}]";

    /// <summary>Week 50's tasks: one of yours open, one collaborator's.</summary>
    public const string Week50Tasks =
        "[{\"text\": \"Polish\", \"owner\": \"you\", \"done\": false},"
        + " {\"text\": \"Review\", \"owner\": \"collaborator\", \"done\": false}]";

    /// <summary>The game and both weeks' plans.</summary>
    public static void AddWeeks(TempFactoryRoot root)
    {
        root.AddProject("Hopper", "# Hopper\n", Backlog);
        root.AddPlan(Week49, Week49From, Week49To, Goals, Tasks, Releases);
        root.AddPlan(Week50, Week50From, Week50To, "[]", Week50Tasks, "[]");
    }

    /// <summary>A day inside week 49.</summary>
    public static FixedClock InWeek49() => FixedClock.On(2026, 12, 3);

    /// <summary>A day no plan holds.</summary>
    public static FixedClock NoPlan() => FixedClock.On(2027, 1, 20);
}
