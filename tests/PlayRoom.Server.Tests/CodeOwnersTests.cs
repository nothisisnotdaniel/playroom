namespace PlayRoom.Server.Tests;

/// <summary>#18: <c>.github/CODEOWNERS</c> makes GitHub ask the owner for a review when a pull request changes the
/// workflows, the signing certificate pin or the updater, and <c>CLAUDE.md</c> says so.</summary>
public sealed class CodeOwnersTests
{
    private static readonly string Root = RepoRoot.Find();

    // AC-3: exactly the three rules, each with the one owner.
    [Fact]
    public void CodeOwners_HoldsExactlyTheThreeOwnerRules()
    {
        List<string> rules = File.ReadAllLines(Path.Combine(Root, ".github", "CODEOWNERS"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "/.github/ @nothisisnotdaniel",
                "/scripts/updater.sh @nothisisnotdaniel",
                "/signing-cert.sha1 @nothisisnotdaniel",
            ],
            rules);
    }

    // AC-4: the bullet that describes the pull-request workflow also names the file and its paths.
    [Fact]
    public void Conventions_NameCodeOwnersNextToThePullRequestWorkflow()
    {
        string text = File.ReadAllText(Path.Combine(Root, "CLAUDE.md")).ReplaceLineEndings("\n");
        string bullet = Assert.Single(
            text.Split("\n- "),
            part => part.Contains(".github/workflows/pull-request.yml", StringComparison.Ordinal));

        Assert.Contains("`.github/CODEOWNERS`", bullet, StringComparison.Ordinal);
        Assert.Contains("`/.github/`", bullet, StringComparison.Ordinal);
        Assert.Contains("`/signing-cert.sha1`", bullet, StringComparison.Ordinal);
        Assert.Contains("`/scripts/updater.sh`", bullet, StringComparison.Ordinal);
    }
}
