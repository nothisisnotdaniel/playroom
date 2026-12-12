using System.Text.RegularExpressions;

namespace PlayRoom.Server.Tests;

/// <summary>530: <c>.github/workflows/pull-request.yml</c> runs release.yml's macOS tests on every pull request
/// into <c>develop</c> or <c>main</c> as one fixed-name check, <c>PR tests</c>. Both workflows are read as text
/// with a small line/indentation helper (no YAML package): the trigger, the permissions, the one job, its steps
/// (compared with release.yml's <c>macos</c> job), the token and secret scans, the SHA pins and the docs.</summary>
public sealed partial class PullRequestWorkflowTests
{
    private const string CheckName = "PR tests";

    private static readonly string Root = RepoRoot.Find();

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

    /// <summary>Lines <c>Start</c> (the key or item line) up to, not including, <c>End</c>.</summary>
    private sealed record Block(string[] Lines, int Start, int End);

    private static string Text(string file) =>
        File.ReadAllText(Path.Combine(Root, ".github", "workflows", file)).ReplaceLineEndings("\n");

    private static string[] Lines(string file) => Text(file).Split('\n');

    private static Block Job() => Child(TopLevel(Lines("pull-request.yml"), "jobs"), "tests");

    private static Block ReleaseMacos() => Child(TopLevel(Lines("release.yml"), "jobs"), "macos");

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private static bool IsComment(string line) => line.TrimStart(' ').StartsWith('#');

    private static bool IsCode(string line) => line.Trim().Length > 0 && !IsComment(line);

    private static IEnumerable<string> Code(IEnumerable<string> lines) => lines.Where(IsCode);

    /// <summary>The line at <paramref name="start"/> and every following line indented deeper than it (blank and
    /// comment lines inside included, trailing ones dropped). For a <c>- </c> item the dash's column counts.</summary>
    private static Block BlockAt(string[] lines, int start)
    {
        int indent = Indent(lines[start]);
        int end = start + 1;
        int last = start + 1;
        while (end < lines.Length && (!IsCode(lines[end]) || Indent(lines[end]) > indent))
        {
            end++;
            if (IsCode(lines[end - 1]))
            {
                last = end;
            }
        }

        return new Block(lines, start, last);
    }

    private static Block TopLevel(string[] lines, string key)
    {
        int index = Array.FindIndex(lines, line => line == key + ":" || line.StartsWith(key + ": ", StringComparison.Ordinal));
        Assert.True(index >= 0, "no top-level " + key);
        return BlockAt(lines, index);
    }

    /// <summary>The child key's block inside <paramref name="parent"/>, at the parent's first child indentation.</summary>
    private static Block Child(Block parent, string key)
    {
        int indent = ChildIndent(parent);
        for (int i = parent.Start + 1; i < parent.End; i++)
        {
            string line = parent.Lines[i];
            if (IsCode(line) && Indent(line) == indent
                && (line.Trim() == key + ":" || line.TrimStart(' ').StartsWith(key + ": ", StringComparison.Ordinal)))
            {
                return BlockAt(parent.Lines, i);
            }
        }

        Assert.Fail("no " + key + " in block at line " + (parent.Start + 1));
        return parent;
    }

    private static int ChildIndent(Block parent)
    {
        for (int i = parent.Start + 1; i < parent.End; i++)
        {
            if (IsCode(parent.Lines[i]))
            {
                return Indent(parent.Lines[i]);
            }
        }

        return -1;
    }

    /// <summary>The keys of a block's code lines at exactly <paramref name="indent"/>, in order.</summary>
    private static List<string> Keys(Block block, int indent)
    {
        return block.Lines[(block.Start + 1)..block.End]
            .Where(line => IsCode(line) && Indent(line) == indent && !line.TrimStart(' ').StartsWith('-'))
            .Select(line => line.Trim().Split(':')[0])
            .ToList();
    }

    private static string Value(Block block, string key)
    {
        string line = block.Lines[Child(block, key).Start].Trim();
        return line[(key.Length + 1)..].Trim();
    }

    /// <summary>The trimmed code lines inside a block, without its key line.</summary>
    private static List<string> Body(Block block) =>
        Code(block.Lines[(block.Start + 1)..block.End]).Select(line => line.Trim()).ToList();

    /// <summary>The values of a list block's <c>- "x"</c> items, quotes removed.</summary>
    private static List<string> Items(Block block) =>
        Body(block).Select(line =>
        {
            Assert.StartsWith("- ", line, StringComparison.Ordinal);
            return line[2..].Trim().Trim('"');
        }).ToList();

    /// <summary>Each <c>- name:</c> item under a job's <c>steps:</c>.</summary>
    private static List<Block> Steps(Block job)
    {
        Block steps = Child(job, "steps");
        int indent = ChildIndent(steps);
        List<Block> found = [];
        for (int i = steps.Start + 1; i < steps.End; i++)
        {
            if (IsCode(steps.Lines[i]) && Indent(steps.Lines[i]) == indent)
            {
                Assert.StartsWith("- name: ", steps.Lines[i].TrimStart(' '), StringComparison.Ordinal);
                found.Add(BlockAt(steps.Lines, i));
            }
        }

        return found;
    }

    private static string StepName(Block step) => step.Lines[step.Start].Trim()["- name: ".Length..];

    private static Block Step(Block job, string name) => Assert.Single(Steps(job), step => StepName(step) == name);

    /// <summary>A step's lines with the step's own indentation removed (relative indentation kept).</summary>
    private static List<string> Dedent(Block step)
    {
        int indent = Indent(step.Lines[step.Start]);
        return step.Lines[step.Start..step.End]
            .Select(line => line.Length >= indent && line[..indent].Trim().Length == 0 ? line[indent..] : line.TrimStart(' '))
            .ToList();
    }

    [GeneratedRegex("^\\s*uses: ([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)@([0-9a-f]{40}) # v[0-9][^ ]*$")]
    private static partial Regex PinnedUses();
}
