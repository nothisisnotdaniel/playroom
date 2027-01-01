using System.Text.RegularExpressions;
using static PlayRoom.Server.Tests.WorkflowText;

namespace PlayRoom.Server.Tests;

/// <summary>530: <c>.github/workflows/pull-request.yml</c> runs release.yml's macOS tests on every pull request
/// into <c>develop</c> or <c>main</c> as one fixed-name check, <c>PR tests</c>. Both workflows are read as text
/// with the line/indentation helper <see cref="WorkflowText"/>: the trigger, the permissions, the one job, its steps
/// (compared with release.yml's <c>macos</c> job), the token and secret scans, the SHA pins and the docs.</summary>
public sealed partial class PullRequestWorkflowTests
{
    private const string CheckName = "PR tests";

    // AC-1: only pull_request, with exactly the four types and the two base branches.
    [Fact]
    public void Trigger_IsOnlyAPullRequestIntoDevelopOrMain()
    {
        string[] lines = Lines("pull-request.yml");
        Block on = TopLevel(lines, "on");

        Assert.Equal(["pull_request"], Keys(on, 2));
        Block pullRequest = Child(on, "pull_request");
        Assert.Equal(["types", "branches"], Keys(pullRequest, 4));
        List<string> types = Items(Child(pullRequest, "types"));
        Assert.Equal(4, types.Count);
        Assert.Contains("opened", types);
        Assert.Contains("synchronize", types);
        Assert.Contains("reopened", types);
        Assert.Contains("ready_for_review", types);
        Assert.DoesNotContain("closed", types);
        List<string> branches = Items(Child(pullRequest, "branches"));
        Assert.Equal(2, branches.Count);
        Assert.Contains("develop", branches);
        Assert.Contains("main", branches);
    }

    // AC-1: a required check must always report, so there is no path filter.
    [Fact]
    public void Trigger_HasNoPathFilters()
    {
        string text = Text("pull-request.yml");

        Assert.DoesNotContain("paths:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("paths-ignore", text, StringComparison.Ordinal);
    }

    // AC-1: no forbidden trigger; the header comment may name pull_request_target and workflow_run, never in YAML.
    [Fact]
    public void Trigger_UsesNoPullRequestTargetWorkflowRunOrPush()
    {
        string code = string.Join("\n", Code(Lines("pull-request.yml")));

        Assert.DoesNotContain("pull_request_target", code, StringComparison.Ordinal);
        Assert.DoesNotContain("workflow_run", code, StringComparison.Ordinal);
        Assert.DoesNotContain("push:", Text("pull-request.yml"), StringComparison.Ordinal);
    }

    // Scope: the workflow's name, its top-level keys, and one run per pull request at a time.
    [Fact]
    public void Workflow_IsNamedAndCancelsOlderRunsOfTheSamePullRequest()
    {
        string[] lines = Lines("pull-request.yml");

        Assert.Equal(["name", "on", "permissions", "concurrency", "jobs"], Keys(new Block(lines, -1, lines.Length), 0));
        Assert.Contains("name: Pull request", lines);
        Block concurrency = TopLevel(lines, "concurrency");
        Assert.Equal(
            ["group: pull-request-${{ github.event.pull_request.number }}", "cancel-in-progress: true"],
            Body(concurrency));
    }

    // AC-2: nothing granted at the top, one job, and that job has release.yml's macos permissions.
    [Fact]
    public void Permissions_AreEmptyAtTheTopAndReadOnlyForTheOneJob()
    {
        string[] lines = Lines("pull-request.yml");

        Assert.Contains("permissions: {}", lines);
        Assert.Equal(["tests"], Keys(TopLevel(lines, "jobs"), 2));
        Assert.Equal(["contents: read", "attestations: read"], Body(Child(Job(), "permissions")));
        Assert.Equal(Body(Child(ReleaseMacos(), "permissions")), Body(Child(Job(), "permissions")));
    }

    // AC-2: no permissions block anywhere in the workflow grants write.
    [Fact]
    public void Permissions_NeverGrantWrite()
    {
        string[] lines = Lines("pull-request.yml");
        int found = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            if (!IsComment(lines[i]) && lines[i].TrimStart(' ').StartsWith("permissions:", StringComparison.Ordinal))
            {
                found++;
                Block block = BlockAt(lines, i);
                foreach (string line in lines[block.Start..block.End])
                {
                    Assert.DoesNotContain("write", line, StringComparison.Ordinal);
                }
            }
        }

        Assert.Equal(2, found);
    }

    // AC-3: the fixed check name, no expression, no matrix, no if:, on release.yml's macos runner.
    [Fact]
    public void Job_HasTheFixedNameNoMatrixNoIfAndReleaseYmlsRunner()
    {
        Block job = Job();
        List<string> keys = Keys(job, 4);

        Assert.Equal(["name", "runs-on", "permissions", "steps"], keys);
        Assert.Single(keys, key => key == "name");
        Assert.Equal("PR tests", Value(job, "name"));
        Assert.DoesNotContain("${{", Value(job, "name"), StringComparison.Ordinal);
        Assert.DoesNotContain("strategy", keys);
        Assert.DoesNotContain("matrix", keys);
        Assert.DoesNotContain("if", keys);
        Assert.DoesNotContain("matrix", Text("pull-request.yml"), StringComparison.Ordinal);
        Assert.Equal(Value(ReleaseMacos(), "runs-on"), Value(job, "runs-on"));
        Assert.Equal("macos-15", Value(job, "runs-on"));
    }

    // AC-4: checkout, Set up .NET, Fetch RoomKit and Test, in that order.
    [Fact]
    public void Steps_AreCheckoutSetupDotnetFetchRoomKitAndTest_InThatOrder()
    {
        List<Block> steps = Steps(Job());

        Assert.Equal(4, steps.Count);
        Assert.Equal(["Check out the pull request", "Set up .NET", "Fetch RoomKit", "Test"], steps.Select(StepName));
        Assert.Contains(
            steps[0].Lines[steps[0].Start..steps[0].End],
            line => line.TrimStart(' ').StartsWith("uses: actions/checkout@", StringComparison.Ordinal));
    }

    // AC-4: the last three steps are release.yml's macos steps, unchanged.
    [Theory]
    [InlineData("Set up .NET")]
    [InlineData("Fetch RoomKit")]
    [InlineData("Test")]
    public void Steps_AreCopiedUnchangedFromReleaseYmlsMacosJob(string name)
    {
        List<string> ours = Dedent(Step(Job(), name));
        List<string> theirs = Dedent(Step(ReleaseMacos(), name));

        Assert.True(ours.Count > 1, name + " has no body");
        Assert.Equal(theirs, ours);
    }

    // AC-5: the checkout keeps no credentials and takes the default ref.
    [Fact]
    public void Checkout_KeepsNoCredentialsAndUsesTheDefaultRef()
    {
        Block checkout = Steps(Job())[0];
        List<string> body = Code(checkout.Lines[checkout.Start..checkout.End]).Select(line => line.Trim()).ToList();

        Assert.Contains("persist-credentials: false", body);
        Assert.DoesNotContain(body, line => line.StartsWith("ref:", StringComparison.Ordinal));
    }

    // AC-5: no secret; the token only as GH_TOKEN in Fetch RoomKit's env:; no expression or PR field in a run: script.
    [Fact]
    public void Workflow_UsesNoSecretsAndKeepsTheTokenAndPullRequestFieldsOutOfShells()
    {
        string[] lines = Lines("pull-request.yml");

        Assert.DoesNotContain("secrets.", Text("pull-request.yml"), StringComparison.Ordinal);
        int token = Assert.Single(Enumerable.Range(0, lines.Length), i => lines[i].Contains("github.token", StringComparison.Ordinal));
        Assert.Equal("GH_TOKEN: ${{ github.token }}", lines[token].Trim());
        Block env = Child(Step(Job(), "Fetch RoomKit"), "env");
        Assert.InRange(token, env.Start, env.End - 1);

        int scripts = 0;
        foreach (Block step in Steps(Job()))
        {
            for (int i = step.Start; i < step.End; i++)
            {
                if (Regex.IsMatch(lines[i], "^\\s*(- )?run:"))
                {
                    scripts++;
                    Block run = BlockAt(lines, i);
                    foreach (string line in lines[run.Start..run.End])
                    {
                        Assert.DoesNotContain("${{", line, StringComparison.Ordinal);
                        Assert.DoesNotContain("github.event.pull_request.", line, StringComparison.Ordinal);
                    }
                }
            }
        }

        Assert.Equal(2, scripts);
    }

    // AC-6: every action is pinned to a full commit SHA with a tag comment, the same SHA as in release.yml.
    [Fact]
    public void Actions_ArePinnedToReleaseYmlsShas()
    {
        List<string> uses = Lines("pull-request.yml").Where(line => line.TrimStart(' ').StartsWith("uses:", StringComparison.Ordinal)).ToList();
        string[] release = Lines("release.yml");

        Assert.Equal(2, uses.Count);
        foreach (string use in uses)
        {
            Match match = PinnedUses().Match(use);
            Assert.True(match.Success, "not pinned to a 40-hex SHA with a # v comment: " + use);
            List<Match> theirs = release.Select(line => PinnedUses().Match(line))
                .Where(m => m.Success && m.Groups[1].Value == match.Groups[1].Value).ToList();
            Assert.NotEmpty(theirs);
            Assert.All(theirs, m => Assert.Equal(match.Groups[2].Value, m.Groups[2].Value));
        }
    }

    // AC-8: the conventions and the README name the workflow and its check.
    [Theory]
    [InlineData("CLAUDE.md")]
    [InlineData("README.md")]
    public void Docs_NameTheWorkflowAndItsCheck(string file)
    {
        string text = File.ReadAllText(Path.Combine(Root, file));

        Assert.Contains("pull-request.yml", text, StringComparison.Ordinal);
        Assert.Contains(CheckName, text, StringComparison.Ordinal);
    }

    private static Block Job() => Child(TopLevel(Lines("pull-request.yml"), "jobs"), "tests");

    private static Block ReleaseMacos() => Child(TopLevel(Lines("release.yml"), "jobs"), "macos");

    [GeneratedRegex("^\\s*uses: ([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)@([0-9a-f]{40}) # v[0-9][^ ]*$")]
    private static partial Regex PinnedUses();
}
