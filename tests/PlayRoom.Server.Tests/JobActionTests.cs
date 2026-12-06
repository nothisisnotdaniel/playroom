using System.Text;

namespace PlayRoom.Server.Tests;

/// <summary>The <c>human.json</c> schema: render and parse round trip, exact keys per action, the exact UTC time,
/// the size cap, and the no-follow read.</summary>
public sealed class JobActionTests
{
    private static readonly UTF8Encoding Utf8 = new(false);

    [Theory]
    [InlineData("approve", 0, null)]
    [InlineData("approve", 7, null)]
    [InlineData("rework", 3, "Make it \"snappier\" \\ – über 🙂")]
    public void RenderThenParse_GivesTheSameRequest(string action, int round, string? note)
    {
        JobRequest request = new(action, round, note, "2026-12-05T21:30:15Z");

        byte[] bytes = JobAction.Render(request);

        Assert.Equal(request, JobAction.Parse(bytes));
        Assert.EndsWith("}\n", Utf8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Render_EscapesOnlyWhatJsonNeeds()
    {
        byte[] bytes = JobAction.Render(new JobRequest("rework", 1, "a\"b\\c\u0001d é 🙂", "2026-12-05T21:30:15Z"));

        Assert.Equal(
            "{\"action\":\"rework\",\"round\":1,\"note\":\"a\\\"b\\\\c\\u0001d é 🙂\",\"requested\":\"2026-12-05T21:30:15Z\"}\n",
            Utf8.GetString(bytes));
    }

    [Fact]
    public void FormatTime_IsUtc()
    {
        Assert.Equal("2026-12-05T21:30:15Z",
            JobAction.FormatTime(new DateTimeOffset(2026, 12, 5, 22, 30, 15, TimeSpan.FromHours(1))));
    }

    [Theory]
    [InlineData("{\"action\":\"approve\",\"round\":1}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\",\"note\":\"x\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\",\"extra\":1}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"rework\",\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"rework\",\"round\":1,\"note\":\"two  spaces\",\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"rework\",\"round\":1,\"note\":\" padded\",\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"rework\",\"round\":1,\"note\":\"\",\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"cancel\",\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"unreadable\",\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":-1,\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":1.5,\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":\"1\",\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"requested\":\"2026-12-05T21:30:15+00:00\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"requested\":\"2026-12-05 21:30:15Z\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"requested\":\"2026-13-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"requested\":\"2026-12-05T21:30:15.5Z\"}")]
    [InlineData("{\"action\":\"approve\",\"round\":1,\"requested\":1}")]
    [InlineData("[{\"action\":\"approve\"}]")]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("{\"action\":\"rework\",\"round\":1,\"note\":\"\\ud800\",\"requested\":\"2026-12-05T21:30:15Z\"}")]
    [InlineData("{\"action\":\"\\udc00\",\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\"}")]
    public void Parse_RefusesABadSchema(string text)
    {
        Assert.Null(JobAction.Parse(Utf8.GetBytes(text)));
    }

    [Fact]
    public void Parse_RefusesInvalidUtf8AndOversize()
    {
        byte[] good = Utf8.GetBytes("{\"action\":\"rework\",\"round\":1,\"note\":\"xy\",\"requested\":\"2026-12-05T21:30:15Z\"}");
        byte[] invalid = [.. good];
        invalid[Array.IndexOf(invalid, (byte)'x')] = 0xFF;
        string padded = "{\"action\":\"approve\",\"round\":1,\"requested\":\"2026-12-05T21:30:15Z\"}";

        Assert.NotNull(JobAction.Parse(good));
        Assert.Null(JobAction.Parse(invalid));
        Assert.NotNull(JobAction.Parse(Utf8.GetBytes(padded + new string(' ', JobAction.MaxFileBytes - padded.Length))));
        Assert.Null(JobAction.Parse(Utf8.GetBytes(padded + new string(' ', JobAction.MaxFileBytes + 1 - padded.Length))));
    }

    [Fact]
    public void Read_IsNullWithoutAFileAndTheRequestWithOne()
    {
        using TempFactoryRoot root = new();
        JobFolder folder = new(GameSamples.HumanId, GameSamples.AddHumanJob(root));

        Assert.Null(JobAction.Read(folder));

        root.AddHumanJson(GameSamples.HumanId, "{\"action\":\"approve\",\"round\":3,\"requested\":\"2026-12-05T21:30:15Z\"}\n");
        Assert.Equal(new JobRequestView("approve", 3, null, "2026-12-05T21:30:15Z"), JobAction.Read(folder));
    }

    [Fact]
    public void Read_IsUnreadableForALinkAFolderOrABadFile()
    {
        using TempFactoryRoot root = new();
        JobFolder folder = new(GameSamples.HumanId, GameSamples.AddHumanJob(root));
        string path = root.HumanJsonPath(GameSamples.HumanId);
        string target = Path.Combine(root.Path, "elsewhere.json");
        File.WriteAllText(target, "{\"action\":\"approve\",\"round\":3,\"requested\":\"2026-12-05T21:30:15Z\"}\n");

        File.CreateSymbolicLink(path, target);
        Assert.Same(JobRequestView.Unreadable, JobAction.Read(folder));
        File.Delete(path);

        File.CreateSymbolicLink(path, Path.Combine(root.Path, "missing.json"));
        Assert.Same(JobRequestView.Unreadable, JobAction.Read(folder));
        File.Delete(path);

        Directory.CreateDirectory(path);
        Assert.Same(JobRequestView.Unreadable, JobAction.Read(folder));
        Directory.Delete(path);

        root.AddHumanJson(GameSamples.HumanId, "{\"action\":\"approve\",\"round\":3}");
        Assert.Same(JobRequestView.Unreadable, JobAction.Read(folder));
    }
}
