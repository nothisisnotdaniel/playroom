using System.Diagnostics;
using static PlayRoom.Server.Tests.WorkflowText;

namespace PlayRoom.Server.Tests;

/// <summary>#18: runs the <c>Version</c> and <c>Prune old prereleases</c> steps of <c>release.yml</c>, taken from
/// the real file, the way GitHub does by default (<c>bash -e</c>, no pipefail). Each test has its own temp folder
/// with copies of <c>.github/scripts/</c> and a fake <c>git</c> and <c>gh</c> first on <c>PATH</c>, which log their
/// arguments and refuse every call they do not expect. No real tag or release is ever read or changed.</summary>
public sealed class ReleaseWorkflowTests : IDisposable
{
    private const string PushedCommit = "1111111111111111111111111111111111111111";
    private const string MergeCommit = "2222222222222222222222222222222222222222";
    private const string TagListing = "git tag --list v*";
    private const string ReleaseListing =
        "gh release list --limit 1000 --json tagName,isPrerelease --jq .[] | select(.isPrerelease) | .tagName";

    /// <summary>Only a guard against a hanging step: the test waits for the process to exit, never for time.</summary>
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(60);

    private const string FakeGit = """
        #!/bin/sh
        printf 'git %s\n' "$*" >> "$FAKE_CALLS"
        if [ "$#" -eq 3 ] && [ "$*" = 'tag --list v*' ]; then
          printf '%s' "$FAKE_LISTING"
          exit "$FAKE_LISTING_EXIT"
        fi
        echo "fake git: unexpected call: $*" >&2
        exit 97
        """;

    private const string FakeGh = """
        #!/bin/sh
        printf 'gh %s\n' "$*" >> "$FAKE_CALLS"
        if [ "$*" = 'release list --limit 1000 --json tagName,isPrerelease --jq .[] | select(.isPrerelease) | .tagName' ]; then
          printf '%s' "$FAKE_LISTING"
          exit "$FAKE_LISTING_EXIT"
        fi
        if [ "$#" -eq 5 ] && [ "$1 $2 $4 $5" = 'release delete --cleanup-tag --yes' ]; then
          if [ "$3" = "$FAKE_UNDELETABLE" ]; then
            exit 1
          fi
          exit 0
        fi
        echo "fake gh: unexpected call: $*" >&2
        exit 97
        """;

    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "playroom-release-tests-" + Guid.NewGuid().ToString("N"));

    public ReleaseWorkflowTests()
    {
        string scripts = Path.Combine(_folder, ".github", "scripts");
        Directory.CreateDirectory(scripts);
        foreach (string file in Directory.GetFiles(Path.Combine(Root, ".github", "scripts")))
        {
            File.Copy(file, Path.Combine(scripts, Path.GetFileName(file)));
        }

        Directory.CreateDirectory(Path.Combine(_folder, "bin"));
        AddFake("git", FakeGit);
        AddFake("gh", FakeGh);
        File.WriteAllText(OutputFile, "");
        File.WriteAllText(CallsFile, "");
    }

    private string OutputFile => Path.Combine(_folder, "github-output");

    private string CallsFile => Path.Combine(_folder, "calls");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // AC-1: a failed tag listing makes no version, whether or not git printed something first.
    [Theory]
    [InlineData("push", "")]
    [InlineData("push", "v0.1.0\n")]
    [InlineData("pull_request", "")]
    [InlineData("pull_request", "v0.1.0\n")]
    public async Task Version_FailsAndWritesNothing_WhenGitFails(string eventName, string printed)
    {
        StepResult result = await RunVersion(eventName, "release v0.2.0", printed, listingExit: 1);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("git tag --list", result.Error, StringComparison.Ordinal);
        Assert.Equal("", File.ReadAllText(OutputFile));
        Assert.Equal([TagListing], Calls());
    }

    // AC-1: a repository without tags is not an error.
    [Theory]
    [InlineData("push", "0.0.1-develop.12", PushedCommit)]
    [InlineData("pull_request", "0.1.0", MergeCommit)]
    public async Task Version_IsStillMade_WithNoTags(string eventName, string version, string target)
    {
        StepResult result = await RunVersion(eventName, "release v0.1.0", "");

        AssertVersion(result, version, target);
    }

    // AC-6: the version still comes from the tags.
    [Theory]
    [InlineData("push", "0.2.1-develop.12", PushedCommit)]
    [InlineData("pull_request", "0.3.0", MergeCommit)]
    public async Task Version_ComesFromTheTags(string eventName, string version, string target)
    {
        StepResult result = await RunVersion(eventName, "release v0.3.0", "v0.1.0\nv0.2.0\n");

        AssertVersion(result, version, target);
    }

    // AC-6: a release whose tag exists is refused, with the message the step always had.
    [Fact]
    public async Task Version_RefusesAReleaseWhoseTagExists()
    {
        StepResult result = await RunVersion("pull_request", "release v0.2.0", "v0.1.0\nv0.2.0\n");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(
            "The release pull request title must be exactly 'release vX.Y.Z' for a new version",
            result.Error,
            StringComparison.Ordinal);
        Assert.Equal("", File.ReadAllText(OutputFile));
    }

    // AC-2: nothing is deleted from a listing that failed, also when it printed tags first.
    [Theory]
    [InlineData("")]
    [InlineData("v0.1.1-develop.1\nv0.1.1-develop.2\n")]
    public async Task Prune_FailsAndDeletesNothing_WhenTheListingFails(string printed)
    {
        StepResult result = await RunPrune("0.2.0", printed, listingExit: 1);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("gh release list", result.Error, StringComparison.Ordinal);
        Assert.Equal([ReleaseListing], Calls());
    }

    // AC-7: exactly the develop prereleases at or below the release go; newer ones and other tags stay.
    [Fact]
    public async Task Prune_DeletesOnlyDevelopPrereleasesAtOrBelowTheRelease()
    {
        StepResult result = await RunPrune(
            "0.2.0",
            "v0.2.1-develop.9\nv0.2.0-develop.8\nv0.2.0-beta\nnightly\nv0.1.1-develop.2\nv0.1.0\nv0.1.1-develop.1\n");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            [ReleaseListing, Delete("v0.2.0-develop.8"), Delete("v0.1.1-develop.2"), Delete("v0.1.1-develop.1")],
            Calls());
    }

    // AC-7: no prereleases is a normal, successful run.
    [Fact]
    public async Task Prune_SucceedsWithoutADelete_WhenTheListingIsEmpty()
    {
        StepResult result = await RunPrune("0.2.0", "");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal([ReleaseListing], Calls());
    }

    // AC-7: a prerelease makes nothing old, so gh is not called at all.
    [Fact]
    public async Task Prune_CallsNoGh_ForAPrereleaseVersion()
    {
        StepResult result = await RunPrune("0.2.0-develop.12", "v0.1.1-develop.1\n");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(Calls());
    }

    // AC-7: one delete that fails is a warning, and the others are still tried.
    [Fact]
    public async Task Prune_OnlyWarnsAndGoesOn_WhenOneDeleteFails()
    {
        StepResult result = await RunPrune(
            "0.2.0", "v0.1.1-develop.1\nv0.1.1-develop.2\n", undeletable: "v0.1.1-develop.1");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(
            "::warning::Could not delete prerelease v0.1.1-develop.1", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "::warning::Could not delete prerelease v0.1.1-develop.2", result.Output, StringComparison.Ordinal);
        Assert.Equal([ReleaseListing, Delete("v0.1.1-develop.1"), Delete("v0.1.1-develop.2")], Calls());
    }

    // AC-8: a failed prune never fails the release.
    [Fact]
    public void Prune_KeepsContinueOnError()
    {
        Assert.Equal("true", Value(ReleaseStep("release", "Prune old prereleases"), "continue-on-error"));
    }

    private sealed record StepResult(int ExitCode, string Output, string Error);

    private static string Delete(string tag) => "gh release delete " + tag + " --cleanup-tag --yes";

    private static Block ReleaseStep(string job, string name) =>
        Step(Child(TopLevel(Lines("release.yml"), "jobs"), job), name);

    private string[] Calls() => File.ReadAllLines(CallsFile);

    private void AssertVersion(StepResult result, string version, string target)
    {
        Assert.True(result.ExitCode == 0, result.Error);
        Assert.Equal(["RELEASE_VERSION=" + version, "RELEASE_TARGET=" + target], File.ReadAllLines(OutputFile));
        Assert.Equal([TagListing], Calls());
    }

    private void AddFake(string name, string script)
    {
        string file = Path.Combine(_folder, "bin", name);
        File.WriteAllText(file, script.ReplaceLineEndings("\n") + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private Task<StepResult> RunVersion(string eventName, string title, string tags, int listingExit = 0) =>
        RunStep("version", "Version", tags, listingExit, new()
        {
            ["GITHUB_EVENT_NAME"] = eventName,
            ["GITHUB_SHA"] = PushedCommit,
            ["GITHUB_RUN_NUMBER"] = "12",
            ["PR_TITLE"] = eventName == "push" ? "" : title,
            ["MERGE_SHA"] = eventName == "push" ? "" : MergeCommit,
        });

    private Task<StepResult> RunPrune(string version, string tags, int listingExit = 0, string undeletable = "") =>
        RunStep("release", "Prune old prereleases", tags, listingExit, new()
        {
            ["RELEASE_VERSION"] = version,
            ["FAKE_UNDELETABLE"] = undeletable,
        });

    /// <summary>Runs the step's <c>run:</c> script with only the given environment and waits for it to exit.</summary>
    private async Task<StepResult> RunStep(
        string job, string name, string listing, int listingExit, Dictionary<string, string> environment)
    {
        Block run = Child(ReleaseStep(job, name), "run");
        Assert.Equal("run: |", run.Lines[run.Start].Trim());
        List<string> script = Dedent(run with { Start = run.Start + 1 });
        string file = Path.Combine(_folder, "step.sh");
        await File.WriteAllTextAsync(file, string.Join("\n", script) + "\n");

        ProcessStartInfo start = new("bash")
        {
            WorkingDirectory = _folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add(file);
        string? path = Environment.GetEnvironmentVariable("PATH");
        start.Environment.Clear();
        start.Environment["PATH"] = Path.Combine(_folder, "bin") + Path.PathSeparator + path;
        start.Environment["GITHUB_OUTPUT"] = OutputFile;
        start.Environment["FAKE_CALLS"] = CallsFile;
        start.Environment["FAKE_LISTING"] = listing;
        start.Environment["FAKE_LISTING_EXIT"] = listingExit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach ((string key, string value) in environment)
        {
            start.Environment[key] = value;
        }

        using Process process = Process.Start(start)!;
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(StepTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            Assert.Fail("the step " + name + " did not exit within " + StepTimeout);
        }

        return new StepResult(process.ExitCode, await output, await error);
    }
}
