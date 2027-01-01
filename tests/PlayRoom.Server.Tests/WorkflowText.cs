namespace PlayRoom.Server.Tests;

/// <summary>Reads the files in <c>.github/workflows/</c> as text with a small line/indentation helper (no YAML
/// package). Shared by the workflow tests.</summary>
internal static class WorkflowText
{
    internal static readonly string Root = RepoRoot.Find();

    /// <summary>Lines <c>Start</c> (the key or item line) up to, not including, <c>End</c>.</summary>
    internal sealed record Block(string[] Lines, int Start, int End);

    internal static string Text(string file) =>
        File.ReadAllText(Path.Combine(Root, ".github", "workflows", file)).ReplaceLineEndings("\n");

    internal static string[] Lines(string file) => Text(file).Split('\n');

    internal static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    internal static bool IsComment(string line) => line.TrimStart(' ').StartsWith('#');

    internal static bool IsCode(string line) => line.Trim().Length > 0 && !IsComment(line);

    internal static IEnumerable<string> Code(IEnumerable<string> lines) => lines.Where(IsCode);

    /// <summary>The line at <paramref name="start"/> and every following line indented deeper than it (blank and
    /// comment lines inside included, trailing ones dropped). For a <c>- </c> item the dash's column counts.</summary>
    internal static Block BlockAt(string[] lines, int start)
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

    internal static Block TopLevel(string[] lines, string key)
    {
        int index = Array.FindIndex(lines, line => line == key + ":" || line.StartsWith(key + ": ", StringComparison.Ordinal));
        Assert.True(index >= 0, "no top-level " + key);
        return BlockAt(lines, index);
    }

    /// <summary>The child key's block inside <paramref name="parent"/>, at the parent's first child indentation.</summary>
    internal static Block Child(Block parent, string key)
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

    internal static int ChildIndent(Block parent)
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
    internal static List<string> Keys(Block block, int indent)
    {
        return block.Lines[(block.Start + 1)..block.End]
            .Where(line => IsCode(line) && Indent(line) == indent && !line.TrimStart(' ').StartsWith('-'))
            .Select(line => line.Trim().Split(':')[0])
            .ToList();
    }

    internal static string Value(Block block, string key)
    {
        string line = block.Lines[Child(block, key).Start].Trim();
        return line[(key.Length + 1)..].Trim();
    }

    /// <summary>The trimmed code lines inside a block, without its key line.</summary>
    internal static List<string> Body(Block block) =>
        Code(block.Lines[(block.Start + 1)..block.End]).Select(line => line.Trim()).ToList();

    /// <summary>The values of a list block's <c>- "x"</c> items, quotes removed.</summary>
    internal static List<string> Items(Block block) =>
        Body(block).Select(line =>
        {
            Assert.StartsWith("- ", line, StringComparison.Ordinal);
            return line[2..].Trim().Trim('"');
        }).ToList();

    /// <summary>Each <c>- name:</c> item under a job's <c>steps:</c>.</summary>
    internal static List<Block> Steps(Block job)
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

    internal static string StepName(Block step) => step.Lines[step.Start].Trim()["- name: ".Length..];

    internal static Block Step(Block job, string name) => Assert.Single(Steps(job), step => StepName(step) == name);

    /// <summary>A step's lines with the step's own indentation removed (relative indentation kept).</summary>
    internal static List<string> Dedent(Block step)
    {
        int indent = Indent(step.Lines[step.Start]);
        return step.Lines[step.Start..step.End]
            .Select(line => line.Length >= indent && line[..indent].Trim().Length == 0 ? line[indent..] : line.TrimStart(' '))
            .ToList();
    }
}
