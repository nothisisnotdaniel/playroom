using System.Globalization;
using System.Text.Json;

namespace PlayRoom.Server.Tests;

/// <summary>One item of a fake GitHub backlog; <paramref name="Story"/> is <c>null</c> for an item without one.</summary>
internal sealed record FakeItem(int Number, string Mark, string Title, string? Story = null, string? Category = null);

/// <summary>One recorded job.py call: its arguments joined by spaces and its standard input.</summary>
internal sealed record JobCall(string Line, string? Input);

/// <summary>Stands in for the factory's <c>job.py</c>: GitHub backlogs in memory that <c>backlog show</c> prints and
/// <c>backlog title|story|drop</c> change. It records every call and starts no process; a project it does not know, and
/// any other command, is refused with exit 1.</summary>
internal sealed class FakeJobRunner : IJobPyRunner
{
    /// <summary>RoomKit passes the project as one argument.</summary>
    private const string ProjectOption = "--project=";

    private readonly object gate = new();

    private readonly Dictionary<string, List<FakeItem>> backlogs = new(StringComparer.Ordinal);

    private readonly Dictionary<string, string> failures = new(StringComparer.Ordinal);

    private readonly List<JobCall> calls = [];

    private TaskCompletionSource? hold;

    /// <summary>Every call so far, in order.</summary>
    public IReadOnlyList<JobCall> Calls
    {
        get
        {
            lock (gate)
            {
                return [.. calls];
            }
        }
    }

    /// <summary>The calls that are no <c>backlog show</c>.</summary>
    public IReadOnlyList<JobCall> Writes => [.. Calls.Where(call => !IsShow(call))];

    /// <summary>How often the project's backlog was read.</summary>
    public int Shows(string project)
    {
        return Calls.Count(call => call.Line == "backlog show --project=" + project + " --stories");
    }

    /// <summary>Sets the project's items, in Project order.</summary>
    public void Set(string project, params FakeItem[] items)
    {
        lock (gate)
        {
            backlogs[project] = [.. items];
        }
    }

    /// <summary>Makes every read of the project fail with this stderr, or work again with <c>null</c>.</summary>
    public void Fail(string project, string? stderr)
    {
        lock (gate)
        {
            if (stderr is null)
            {
                failures.Remove(project);
            }
            else
            {
                failures[project] = stderr;
            }
        }
    }

    /// <summary>Keeps every read open until <see cref="Release"/> (or until the host stops).</summary>
    public void Hold()
    {
        lock (gate)
        {
            hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void Release()
    {
        lock (gate)
        {
            hold?.TrySetResult();
            hold = null;
        }
    }

    public Task<JobPyResult> Run(IReadOnlyList<string> arguments, CancellationToken cancellation)
    {
        return Answer(arguments, null, cancellation);
    }

    public Task<JobPyResult> Run(IReadOnlyList<string> arguments, string input, CancellationToken cancellation)
    {
        return Answer(arguments, input, cancellation);
    }

    private async Task<JobPyResult> Answer(
        IReadOnlyList<string> arguments, string? input, CancellationToken cancellation)
    {
        JobCall call = new(string.Join(' ', arguments), input);
        Task? wait;
        lock (gate)
        {
            calls.Add(call);
            wait = IsShow(call) ? hold?.Task : null;
        }

        if (wait is not null)
        {
            await wait.WaitAsync(cancellation);
        }

        lock (gate)
        {
            return arguments.ToArray() is ["backlog", string command, string option, .. string[] rest]
                && option.StartsWith(ProjectOption, StringComparison.Ordinal)
                && backlogs.TryGetValue(option[ProjectOption.Length..], out List<FakeItem>? items)
                    ? Backlog(command, option[ProjectOption.Length..], items, rest, input)
                    : Refused();
        }
    }

    private JobPyResult Backlog(string command, string project, List<FakeItem> items, string[] rest, string? input)
    {
        if (command == "show")
        {
            return failures.TryGetValue(project, out string? stderr)
                ? new JobPyResult(9, "", stderr)
                : new JobPyResult(0, Json(items), "");
        }

        string? number = rest.FirstOrDefault(argument => argument.All(char.IsAsciiDigit));
        int index = items.FindIndex(item => item.Number.ToString(CultureInfo.InvariantCulture) == number);
        if (index < 0)
        {
            return Refused();
        }

        switch (command)
        {
            case "drop":
                items.RemoveAt(index);
                break;
            case "title":
                items[index] = items[index] with { Title = rest[^1] };
                break;
            case "story":
                items[index] = items[index] with { Story = input };
                break;
            default:
                return Refused();
        }

        return new JobPyResult(0, "", "");
    }

    private static bool IsShow(JobCall call) => call.Line.StartsWith("backlog show ", StringComparison.Ordinal);

    private static JobPyResult Refused() => new(1, "", "error: refused by the fake job.py\n");

    private static string Json(List<FakeItem> items)
    {
        return JsonSerializer.Serialize(new
        {
            items = items.Select(item => new
            {
                number = item.Number,
                mark = item.Mark,
                title = item.Title,
                category = item.Category,
                story = item.Story,
            }),
            stop = (int?)null,
        });
    }
}
