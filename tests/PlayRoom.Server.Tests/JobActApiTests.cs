using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PlayRoom.Server.Tests;

/// <summary><c>POST /api/job/act</c>: writes or deletes only a <c>needs-human</c> job's <c>human.json</c>, with the
/// fixed clock's time, and refuses everything else without writing. Each test has its own temp factory root.</summary>
public sealed class JobActApiTests
{
    private static readonly UTF8Encoding Utf8 = new(false);

    [Fact]
    public async Task Approve_WritesTheExactRequestAndNothingElse()
    {
        using TempFactoryRoot root = NewRoot();
        Dictionary<string, byte[]> before = Snapshot(root);

        (HttpStatusCode status, string body) = await Post(root, Body("approve", 3));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            "{\"request\":{\"action\":\"approve\",\"round\":3,\"requested\":\"" + GameSamples.RequestedText + "\"}}",
            body);
        Assert.Equal(
            "{\"action\":\"approve\",\"round\":3,\"requested\":\"" + GameSamples.RequestedText + "\"}\n",
            File.ReadAllText(root.HumanJsonPath(GameSamples.HumanId), Utf8));
        Dictionary<string, byte[]> after = Snapshot(root);
        Assert.True(after.Remove(Path.Combine(GameSamples.HumanId, "human.json")));
        AssertSameFiles(before, after);
    }

    [Fact]
    public async Task Approve_RoundIsZeroWhenTheStateHasNone()
    {
        using TempFactoryRoot root = new();
        GameSamples.AddGame(root);
        GameSamples.AddHumanJob(root, "{\"project\":\"Hopper\",\"stage\":\"needs-human\"}");

        (HttpStatusCode status, _) = await Post(root, Body("approve", 0));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            "{\"action\":\"approve\",\"round\":0,\"requested\":\"" + GameSamples.RequestedText + "\"}\n",
            File.ReadAllText(root.HumanJsonPath(GameSamples.HumanId), Utf8));
    }

    [Fact]
    public async Task Rework_WritesTheCleanedNoteAsUtf8WithJsonEscapes()
    {
        using TempFactoryRoot root = NewRoot();
        string note = "  Make the arc\n\n  \"less\"\tfloaty \\ please – über 🙂  ";
        string body = "{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3,\"note\":"
            + JsonSerializer.Serialize(note) + "}";

        (HttpStatusCode status, string answer) = await Post(root, body);

        Assert.Equal(HttpStatusCode.OK, status);
        string expected = "{\"action\":\"rework\",\"round\":3,\"note\":\"Make the arc \\\"less\\\" floaty \\\\ please – über 🙂\","
            + "\"requested\":\"" + GameSamples.RequestedText + "\"}\n";
        Assert.Equal(Utf8.GetBytes(expected), File.ReadAllBytes(root.HumanJsonPath(GameSamples.HumanId)));
        using JsonDocument document = JsonDocument.Parse(answer);
        JsonElement request = document.RootElement.GetProperty("request");
        Assert.Equal("rework", request.GetProperty("action").GetString());
        Assert.Equal("Make the arc \"less\" floaty \\ please – über 🙂", request.GetProperty("note").GetString());
        Assert.Equal(GameSamples.RequestedText, request.GetProperty("requested").GetString());
    }

    [Fact]
    public async Task Rework_AcceptsAThousandScalarNoteAndRefusesOneMore()
    {
        using TempFactoryRoot root = NewRoot();
        string longest = string.Concat(Enumerable.Repeat("🙂", 1000));

        (HttpStatusCode tooLong, string refused) = await Post(root, RawRework(longest + "a"));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong);
        Assert.Equal("{\"error\":\"invalid\"}", refused);
        Assert.False(File.Exists(root.HumanJsonPath(GameSamples.HumanId)));

        (HttpStatusCode accepted, _) = await Post(root, RawRework(longest));
        Assert.Equal(HttpStatusCode.OK, accepted);
        string expected = "{\"action\":\"rework\",\"round\":3,\"note\":\"" + longest + "\",\"requested\":\""
            + GameSamples.RequestedText + "\"}\n";
        Assert.Equal(Utf8.GetBytes(expected), File.ReadAllBytes(root.HumanJsonPath(GameSamples.HumanId)));
    }

    [Fact]
    public async Task Cancel_DeletesTheRequestAndRefusesWithoutOne()
    {
        using TempFactoryRoot root = NewRoot();
        root.AddHumanJson(GameSamples.HumanId, "{\"action\":\"approve\",\"round\":3,\"requested\":\"2026-12-05T20:00:00Z\"}\n");
        Dictionary<string, byte[]> before = Snapshot(root);

        (HttpStatusCode status, string body) = await Post(root, Body("cancel", 3));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("{\"request\":null}", body);
        Assert.False(File.Exists(root.HumanJsonPath(GameSamples.HumanId)));
        Assert.True(before.Remove(Path.Combine(GameSamples.HumanId, "human.json")));
        AssertSameFiles(before, Snapshot(root));

        (HttpStatusCode again, string refused) = await Post(root, Body("cancel", 3));
        Assert.Equal(HttpStatusCode.Conflict, again);
        Assert.Equal("{\"error\":\"not_pending\"}", refused);
    }

    [Theory]
    [InlineData("003-double-jump.00112233445566778899aabbccddeef0")]
    [InlineData("003-DOUBLE-JUMP.00112233445566778899aabbccddeeff")]
    [InlineData("../003-double-jump.00112233445566778899aabbccddeeff")]
    [InlineData("003-double-jump.00112233445566778899aabbccddeeff/")]
    [InlineData("")]
    public async Task UnknownId_IsNotFoundAndWritesNothing(string id)
    {
        using TempFactoryRoot root = NewRoot();
        Dictionary<string, byte[]> before = Snapshot(root);

        (HttpStatusCode status, string body) = await Post(root,
            "{\"id\":" + JsonSerializer.Serialize(id) + ",\"action\":\"approve\",\"round\":3}");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("{\"error\":\"not found\"}", body);
        AssertSameFiles(before, Snapshot(root));
    }

    [Fact]
    public async Task JobNotWaiting_IsRefused()
    {
        using TempFactoryRoot root = NewRoot();
        GameSamples.AddJob(root);
        Dictionary<string, byte[]> before = Snapshot(root);

        (HttpStatusCode status, string body) = await Post(root,
            "{\"id\":\"" + GameSamples.JobId + "\",\"action\":\"approve\",\"round\":2}");

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("{\"error\":\"not_waiting\"}", body);
        AssertSameFiles(before, Snapshot(root));
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("cancel")]
    public async Task RoundMismatch_IsChanged(string action)
    {
        using TempFactoryRoot root = NewRoot();
        Dictionary<string, byte[]> before = Snapshot(root);

        (HttpStatusCode status, string body) = await Post(root, Body(action, 2));

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("{\"error\":\"changed\"}", body);
        AssertSameFiles(before, Snapshot(root));
    }

    [Theory]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\",\"round\":3}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3,\"note\":\"Again\"}")]
    public async Task ExistingRequest_IsPendingAndKept(string body)
    {
        using TempFactoryRoot root = NewRoot();
        root.AddHumanJson(GameSamples.HumanId, "not even json");
        Dictionary<string, byte[]> before = Snapshot(root);

        (HttpStatusCode status, string answer) = await Post(root, body);

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("{\"error\":\"pending\"}", answer);
        AssertSameFiles(before, Snapshot(root));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    [InlineData("application/json; charset=iso-8859-1")]
    public async Task NonJsonContentType_IsUnsupported(string contentType)
    {
        using TempFactoryRoot root = NewRoot();

        (HttpStatusCode status, string body) = await Post(root, Body("approve", 3), contentType);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, status);
        Assert.Equal("{\"error\":\"invalid\"}", body);
        Assert.False(File.Exists(root.HumanJsonPath(GameSamples.HumanId)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("\"approve\"")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\",\"round\":3,\"extra\":1}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\",\"round\":3,\"round\":3}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\"}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\",\"round\":\"3\"}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\",\"round\":3.5}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\",\"round\":-1}")]
    [InlineData("{\"id\":3,\"action\":\"approve\",\"round\":3}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"merge\",\"round\":3}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"APPROVE\",\"round\":3}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"approve\",\"round\":3,\"note\":\"x\"}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"cancel\",\"round\":3,\"note\":\"x\"}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3,\"note\":\"   \"}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3,\"note\":null}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3,\"note\":\"a\\u0007b\"}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3,\"note\":\"a\\ud800b\"}")]
    [InlineData("{\"id\":\"\\ud800\",\"action\":\"approve\",\"round\":3}")]
    [InlineData("{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"\\udc00\",\"round\":3}")]
    public async Task BadBody_IsInvalid(string body)
    {
        using TempFactoryRoot root = NewRoot();
        Dictionary<string, byte[]> before = Snapshot(root);

        (HttpStatusCode status, string answer) = await Post(root, body);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("{\"error\":\"invalid\"}", answer);
        AssertSameFiles(before, Snapshot(root));
    }

    [Fact]
    public async Task BodyOverEightKiB_IsInvalid()
    {
        using TempFactoryRoot root = NewRoot();
        string body = Body("approve", 3);
        string padded = body + new string(' ', 8 * 1024 + 1 - body.Length);

        (HttpStatusCode status, string answer) = await Post(root, padded);
        (HttpStatusCode atCap, _) = await Post(root, body + new string(' ', 8 * 1024 - body.Length));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("{\"error\":\"invalid\"}", answer);
        Assert.Equal(HttpStatusCode.OK, atCap);
    }

    [Theory]
    [InlineData("approve", true)]
    [InlineData("cancel", true)]
    [InlineData("approve", false)]
    [InlineData("cancel", false)]
    public async Task SymlinkedRequestFile_IsLeftAsItIs(string action, bool dangling)
    {
        using TempFactoryRoot root = NewRoot();
        string target = Path.Combine(root.Path, "elsewhere.json");
        if (!dangling)
        {
            File.WriteAllText(target, "keep");
        }

        string link = root.HumanJsonPath(GameSamples.HumanId);
        File.CreateSymbolicLink(link, target);

        (HttpStatusCode status, string body) = await Post(root, Body(action, 3));

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal("{\"error\":\"write_failed\"}", body);
        Assert.Equal(target, new FileInfo(link).LinkTarget);
        Assert.Equal(!dangling, File.Exists(target));
        if (!dangling)
        {
            Assert.Equal("keep", File.ReadAllText(target));
        }

        Assert.Empty(TempFiles(root));
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("cancel")]
    public async Task FolderAtRequestFile_IsLeftAsItIs(string action)
    {
        using TempFactoryRoot root = NewRoot();
        Directory.CreateDirectory(root.HumanJsonPath(GameSamples.HumanId));

        (HttpStatusCode status, string body) = await Post(root, Body(action, 3));

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal("{\"error\":\"write_failed\"}", body);
        Assert.True(Directory.Exists(root.HumanJsonPath(GameSamples.HumanId)));
    }

    [Fact]
    public async Task WithoutToken_IsRefusedByRoomKit()
    {
        using TempFactoryRoot root = NewRoot();
        using ServerFactory factory = new(root.Path, new FixedClock(GameSamples.RequestTime));
        using HttpClient client = factory.CreateClient();
        using StringContent content = new(Body("approve", 3), Utf8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(JobActEndpoint.Route, content);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(File.Exists(root.HumanJsonPath(GameSamples.HumanId)));
    }

    [Fact]
    public async Task Get_DoesNotWrite()
    {
        using TempFactoryRoot root = NewRoot();
        using ServerFactory factory = new(root.Path, new FixedClock(GameSamples.RequestTime));
        using HttpClient client = factory.CreateTokenClient();

        using HttpResponseMessage response = await client.GetAsync(
            JobActEndpoint.Route + "?id=" + GameSamples.HumanId + "&action=approve&round=3");

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.False(File.Exists(root.HumanJsonPath(GameSamples.HumanId)));
    }

    [Fact]
    public async Task RequestFile_ChangesTheJobsFingerprint()
    {
        using TempFactoryRoot root = NewRoot();
        using ServerFactory factory = new(root.Path, new FixedClock(GameSamples.RequestTime));
        using HttpClient client = factory.CreateTokenClient();

        string none = await JobsFingerprint(client);
        Assert.Equal(none, await JobsFingerprint(client));
        Assert.Equal(HttpStatusCode.OK, await PostWith(client, Body("approve", 3)));
        string written = await JobsFingerprint(client);
        Assert.Equal(HttpStatusCode.OK, await PostWith(client, Body("cancel", 3)));
        string deleted = await JobsFingerprint(client);

        Assert.NotEqual(none, written);
        Assert.NotEqual(written, deleted);
        Assert.Equal(none, deleted);
    }

    private static TempFactoryRoot NewRoot()
    {
        TempFactoryRoot root = new();
        GameSamples.AddGame(root);
        GameSamples.AddHumanJob(root);
        return root;
    }

    private static string Body(string action, int round)
    {
        return "{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"" + action + "\",\"round\":" + round + "}";
    }

    /// <summary>A rework body with the note as raw UTF-8 (no <c>\u</c> escapes), as a browser's JSON.stringify sends
    /// it.</summary>
    private static string RawRework(string note)
    {
        return "{\"id\":\"" + GameSamples.HumanId + "\",\"action\":\"rework\",\"round\":3,\"note\":\"" + note + "\"}";
    }

    private static async Task<(HttpStatusCode Status, string Body)> Post(
        TempFactoryRoot root, string body, string contentType = "application/json")
    {
        using ServerFactory factory = new(root.Path, new FixedClock(GameSamples.RequestTime));
        using HttpClient client = factory.CreateTokenClient();
        using ByteArrayContent content = new(Utf8.GetBytes(body));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        using HttpResponseMessage response = await client.PostAsync(JobActEndpoint.Route, content);
        string answer = await response.Content.ReadAsStringAsync();
        Assert.Empty(TempFiles(root));
        return (response.StatusCode, answer);
    }

    private static async Task<HttpStatusCode> PostWith(HttpClient client, string body)
    {
        using StringContent content = new(body, Utf8, "application/json");
        using HttpResponseMessage response = await client.PostAsync(JobActEndpoint.Route, content);
        return response.StatusCode;
    }

    private static async Task<string> JobsFingerprint(HttpClient client)
    {
        using HttpResponseMessage response = await client.GetAsync("/api/changes");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("jobs").GetString()!;
    }

    /// <summary>Every regular file under the jobs folder (not through symlinks) with its bytes, by relative path.</summary>
    private static Dictionary<string, byte[]> Snapshot(TempFactoryRoot root)
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(root.JobsPath, "*", SearchOption.AllDirectories))
        {
            if (new FileInfo(file).LinkTarget is null)
            {
                files[Path.GetRelativePath(root.JobsPath, file)] = File.ReadAllBytes(file);
            }
        }

        return files;
    }

    private static void AssertSameFiles(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual)
    {
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        foreach ((string name, byte[] bytes) in expected)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(actual[name]), name + " changed");
        }
    }

    private static IEnumerable<string> TempFiles(TempFactoryRoot root)
    {
        return Directory.EnumerateFiles(root.JobsPath, "*.tmp", SearchOption.AllDirectories);
    }
}
