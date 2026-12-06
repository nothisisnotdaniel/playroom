using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PlayRoom.Server;

/// <summary>The owner's request on a <c>needs-human</c> job, as its <c>human.json</c> holds it: the action
/// (<c>approve</c> or <c>rework</c>), the job's round when it was asked, the cleaned note (rework only) and the UTC
/// time it was asked (<c>YYYY-MM-DDTHH:MM:SSZ</c>).</summary>
internal sealed record JobRequest(string Action, int Round, string? Note, string Requested);

/// <summary>A request as the API shows it: the parsed request, or only <c>action</c> <c>unreadable</c> (the other
/// fields are then left out).</summary>
internal sealed record JobRequestView(
    string Action,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Round,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Requested)
{
    public static JobRequestView Unreadable { get; } = new(JobAction.Unreadable, null, null, null);

    public static JobRequestView From(JobRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new JobRequestView(request.Action, request.Round, request.Note, request.Requested);
    }
}

/// <summary>A job's request file <c>factory/jobs/&lt;id&gt;/human.json</c> in ControlRoom's format, which GameFactory
/// picks up in its next <c>/game</c> session: the schema (<see cref="Parse"/>: exact keys per action, at most
/// <see cref="MaxFileBytes"/>), <see cref="Render"/> (one JSON object and one line break, non-ASCII as UTF-8) and a
/// no-follow <see cref="Read"/>. PlayRoom only writes or deletes this one file (<see cref="JobActEndpoint"/>).</summary>
internal static partial class JobAction
{
    public const string FileName = "human.json";

    public const int MaxFileBytes = 4 * 1024;

    public const string Approve = "approve";

    public const string Rework = "rework";

    public const string Unreadable = "unreadable";

    public const string NeedsHuman = "needs-human";

    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    private static readonly string[] ApproveKeys = ["action", "round", "requested"];

    private static readonly string[] ReworkKeys = ["action", "round", "note", "requested"];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The request held in a file's bytes; <c>null</c> when they are over <see cref="MaxFileBytes"/>, not
    /// valid UTF-8, not one JSON object with exactly its action's keys (each once), or a value has the wrong type or
    /// form (round a whole number from 0, <c>requested</c> the exact UTC form, a note that
    /// <see cref="BacklogEditor.CleanNote"/> keeps as it is).</summary>
    public static JobRequest? Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaxFileBytes)
        {
            return null;
        }

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);
        try
        {
            _ = StrictUtf8.GetString(bytes);
            using JsonDocument document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (!fields.TryAdd(property.Name, property.Value.Clone()))
                {
                    return null;
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or DecoderFallbackException)
        {
            return null;
        }

        string? action = StringOf(fields, "action");
        string[]? keys = action switch
        {
            Approve => ApproveKeys,
            Rework => ReworkKeys,
            _ => null,
        };
        if (action is null || keys is null || fields.Count != keys.Length || !keys.All(fields.ContainsKey))
        {
            return null;
        }

        int? round = RoundOf(fields);
        string? requested = StringOf(fields, "requested");
        if (round is null || requested is null || !IsTime(requested))
        {
            return null;
        }

        string? note = null;
        if (action == Rework)
        {
            string? raw = StringOf(fields, "note");
            note = BacklogEditor.CleanNote(raw);
            if (note is null || !string.Equals(note, raw, StringComparison.Ordinal))
            {
                return null;
            }
        }

        return new JobRequest(action, round.Value, note, requested);
    }

    /// <summary>The file bytes of a request: <c>{"action":…,"round":…[,"note":…],"requested":…}</c> and one line
    /// break, UTF-8. Strings escape only the quote, the backslash and control characters, so a 1,000-scalar note
    /// stays under <see cref="MaxFileBytes"/>; the caller still checks the length.</summary>
    public static byte[] Render(JobRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        StringBuilder text = new();
        text.Append("{\"action\":");
        AppendString(text, request.Action);
        text.Append(",\"round\":").Append(request.Round.ToString(CultureInfo.InvariantCulture));
        if (request.Note is not null)
        {
            text.Append(",\"note\":");
            AppendString(text, request.Note);
        }

        text.Append(",\"requested\":");
        AppendString(text, request.Requested);
        text.Append("}\n");
        return StrictUtf8.GetBytes(text.ToString());
    }

    /// <summary>The <c>requested</c> text of an instant, in UTC.</summary>
    public static string FormatTime(DateTimeOffset time)
    {
        return time.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>The job folder's request: <c>null</c> when nothing is at <c>human.json</c>, the parsed request, or
    /// <see cref="JobRequestView.Unreadable"/> for a symlink (even a dangling one), a folder or other non-regular
    /// entry, a file over the cap or a bad schema. The entry is checked with <see cref="NoFollowStat"/> and read
    /// only through <see cref="SafeFileReader"/>.</summary>
    public static JobRequestView? Read(JobFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string path = Path.Combine(folder.Path, FileName);
        PathKind kind = NoFollowStat.Of(path).Kind;
        if (kind == PathKind.Missing)
        {
            return null;
        }

        if (kind != PathKind.File)
        {
            return JobRequestView.Unreadable;
        }

        byte[]? bytes = SafeFileReader.ReadBytes(path, MaxFileBytes);
        JobRequest? request = bytes is null ? null : Parse(bytes);
        return request is null ? JobRequestView.Unreadable : JobRequestView.From(request);
    }

    /// <summary>The job with <see cref="GameJob.Request"/> set to its request's action (or <c>unreadable</c>) when
    /// it is <c>needs-human</c>; any other stage gets <c>null</c>, and its folder is not looked at.</summary>
    public static GameJob WithRequest(GameJob job, JobFolder folder)
    {
        ArgumentNullException.ThrowIfNull(job);
        string? action = string.Equals(job.Stage, NeedsHuman, StringComparison.Ordinal) ? Read(folder)?.Action : null;
        return job with { Request = action };
    }

    private static void AppendString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (char c in value)
        {
            if (c is '"' or '\\')
            {
                text.Append('\\').Append(c);
            }
            else if (c < ' ' || c == '\u007f')
            {
                text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            }
            else
            {
                text.Append(c);
            }
        }

        text.Append('"');
    }

    /// <summary>The field's string, or <c>null</c> when it is missing, not a string, or holds an escaped lone
    /// surrogate (<see cref="JsonElement.GetString"/> throws then), so such text never goes further.</summary>
    internal static string? StringOf(Dictionary<string, JsonElement> fields, string name)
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

    private static int? RoundOf(Dictionary<string, JsonElement> fields)
    {
        return fields.TryGetValue("round", out JsonElement value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int round) && round >= 0
            ? round
            : null;
    }

    private static bool IsTime(string text)
    {
        return TimePattern().IsMatch(text)
            && DateTime.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _);
    }

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();
}
