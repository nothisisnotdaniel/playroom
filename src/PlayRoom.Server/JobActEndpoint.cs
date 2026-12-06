using System.Net.Http.Headers;
using System.Text.Json;

namespace PlayRoom.Server;

/// <summary>Lets one request file write or delete run at a time in this server.</summary>
internal sealed class JobActLock
{
    public SemaphoreSlim Gate { get; } = new(1, 1);
}

/// <summary>A checked <c>POST /api/job/act</c> body. <c>Note</c> is the cleaned note of a rework, else
/// <c>null</c>.</summary>
internal sealed record JobActRequest(string Id, string Action, int Round, string? Note);

/// <summary>The <c>200</c> answer: the request now waiting, or <c>null</c> after a cancel.</summary>
internal sealed record JobActResponse(JobRequestView? Request);

/// <summary><c>POST /api/job/act</c>: asks the next <c>/game</c> session to approve or rework a <c>needs-human</c>
/// job, or cancels that request, by writing or deleting the job's <c>human.json</c> (<see cref="JobAction"/>). Nothing
/// else is written, no git and no process runs. The id is matched exactly (ordinal) against
/// <see cref="GameJobReader.ListFolders"/> and never joined into a path; under one server-wide
/// <see cref="JobActLock"/> the job's stage and round are read again, the entry is checked with
/// <see cref="NoFollowStat"/>, and the file is written or deleted only through <see cref="SafeFileWriter"/>.</summary>
internal static class JobActEndpoint
{
    public const string Route = "/api/job/act";

    public const int MaxBodyBytes = 8 * 1024;

    public const string Cancel = "cancel";

    public const string Invalid = "invalid";

    public const string NotWaiting = "not_waiting";

    public const string Changed = "changed";

    public const string Pending = "pending";

    public const string NotPending = "not_pending";

    public const string WriteFailed = "write_failed";

    /// <summary>The longest a request waits for another one's write to finish.</summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    private static readonly HashSet<string> KnownFields = new(StringComparer.Ordinal) { "id", "action", "round", "note" };

    /// <summary>Maps the route through <see cref="RoomRoutes.MapPost"/>, so RoomKit's token gate covers it.</summary>
    public static void Map(RoomRoutes routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        JobActLock actLock = new();
        routes.MapPost(Route, async (FactoryRoot root, TimeProvider time, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!IsJson(context.Request.ContentType))
            {
                return Error(StatusCodes.Status415UnsupportedMediaType, Invalid);
            }

            byte[]? body = await ReadBody(context.Request, context.RequestAborted);
            JobActRequest? request = body is null ? null : ParseBody(body);
            if (request is null)
            {
                return Error(StatusCodes.Status400BadRequest, Invalid);
            }

            // Bounded, so one hung volume can't queue every later POST behind it.
            if (!await actLock.Gate.WaitAsync(LockTimeout, context.RequestAborted))
            {
                return Error(StatusCodes.Status500InternalServerError, WriteFailed);
            }

            try
            {
                return Act(root.Path, request, time);
            }
            finally
            {
                actLock.Gate.Release();
            }
        });
    }

    /// <summary>The checked body: one JSON object of only <c>id</c>, <c>action</c>, <c>round</c> and <c>note</c>,
    /// each at most once; <c>id</c> a string; <c>action</c> <c>approve</c>, <c>rework</c> or <c>cancel</c>;
    /// <c>round</c> a whole number from 0; a <c>note</c> only on a rework, which must pass
    /// <see cref="BacklogEditor.CleanNote"/>. <c>null</c> for anything else.</summary>
    public static JobActRequest? ParseBody(byte[] body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (!KnownFields.Contains(property.Name) || !fields.TryAdd(property.Name, property.Value.Clone()))
                {
                    return null;
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return null;
        }

        string? id = StringOf(fields, "id");
        string? action = StringOf(fields, "action");
        if (id is null || action is null
            || !fields.TryGetValue("round", out JsonElement roundValue)
            || roundValue.ValueKind != JsonValueKind.Number
            || !roundValue.TryGetInt32(out int round) || round < 0)
        {
            return null;
        }

        bool hasNote = fields.ContainsKey("note");
        if (action is JobAction.Approve or Cancel)
        {
            return hasNote ? null : new JobActRequest(id, action, round, null);
        }

        if (action == JobAction.Rework)
        {
            string? note = BacklogEditor.CleanNote(StringOf(fields, "note"));
            return note is null ? null : new JobActRequest(id, action, round, note);
        }

        return null;
    }

    private static IResult Act(string factoryRoot, JobActRequest request, TimeProvider time)
    {
        JobFolder? folder = GameJobReader.ListFolders(factoryRoot)
            .FirstOrDefault(candidate => string.Equals(candidate.Id, request.Id, StringComparison.Ordinal));
        GameJob? job = folder is null ? null : GameJobReader.Read(folder);
        if (folder is null || job is null)
        {
            return Results.Content(JobEndpoint.NotFoundBody, "application/json", statusCode: StatusCodes.Status404NotFound);
        }

        if (!string.Equals(job.Stage, JobAction.NeedsHuman, StringComparison.Ordinal))
        {
            return Error(StatusCodes.Status409Conflict, NotWaiting);
        }

        int round = job.Round ?? 0;
        if (request.Round != round)
        {
            return Error(StatusCodes.Status409Conflict, Changed);
        }

        string path = Path.Combine(folder.Path, JobAction.FileName);
        PathKind kind = NoFollowStat.Of(path).Kind;
        if (kind is not (PathKind.Missing or PathKind.File))
        {
            // A symlink (dangling or not), a folder or anything else is left as it is: never written through or removed.
            return Error(StatusCodes.Status500InternalServerError, WriteFailed);
        }

        try
        {
            if (request.Action == Cancel)
            {
                if (kind == PathKind.Missing)
                {
                    return Error(StatusCodes.Status409Conflict, NotPending);
                }

                SafeFileWriter.Delete(path);
                return Results.Json(new JobActResponse(null));
            }

            if (kind == PathKind.File)
            {
                return Error(StatusCodes.Status409Conflict, Pending);
            }

            JobRequest written = new(request.Action, round, request.Note, JobAction.FormatTime(time.GetUtcNow()));
            byte[]? bytes = RenderOrNull(written);
            if (bytes is null || bytes.Length > JobAction.MaxFileBytes)
            {
                return Error(StatusCodes.Status400BadRequest, Invalid);
            }

            SafeFileWriter.Write(path, bytes);
            return Results.Json(new JobActResponse(JobRequestView.From(written)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Error(StatusCodes.Status500InternalServerError, WriteFailed);
        }
    }

    /// <summary>The field's string, or <c>null</c> when it is missing, not a string, or holds an escaped lone
    /// surrogate (<see cref="JsonElement.GetString"/> throws then), so such text never goes further.</summary>
    private static string? StringOf(Dictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The file bytes, or <c>null</c> when the text can't be encoded (a lone surrogate, which
    /// <see cref="BacklogEditor.CleanNote"/> already refuses; kept as a second guard).</summary>
    private static byte[]? RenderOrNull(JobRequest request)
    {
        try
        {
            return JobAction.Render(request);
        }
        catch (System.Text.EncoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>True for <c>application/json</c> with no charset or <c>utf-8</c>.</summary>
    private static bool IsJson(string? contentType)
    {
        if (contentType is null || !MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? media))
        {
            return false;
        }

        return string.Equals(media.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
            && (media.CharSet is null || string.Equals(media.CharSet, "utf-8", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The body when it is at most <see cref="MaxBodyBytes"/> long, else <c>null</c>; at most one byte more
    /// than the cap is ever read.</summary>
    private static async Task<byte[]?> ReadBody(HttpRequest request, CancellationToken cancel)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        byte[] buffer = new byte[MaxBodyBytes + 1];
        int total = 0;
        int read;
        while (total < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(total), cancel)) > 0)
        {
            total += read;
        }

        return total > MaxBodyBytes ? null : buffer[..total];
    }

    private static IResult Error(int status, string error)
    {
        return Results.Content("{\"error\":\"" + error + "\"}", "application/json", statusCode: status);
    }
}
