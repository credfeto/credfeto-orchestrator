using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers PullRequestStandOff's commands from its properties and records each call, and each warning, in turn as
// "<how> <path> <arguments>" (how: read for "< /dev/null", input for a pipe with stderr through, quiet for a pipe with
// stderr on /dev/null) or "warn <message>", the arguments space-separated; Inputs keeps what the piped calls got on
// their stdin, Environments what each command got
internal sealed class FakePullRequestStandOffTools : IPullRequestStandOffTools
{
    // The commands Find finds, by name
    public Dictionary<string, string> Found { get; } = new(StringComparer.Ordinal) { ["jq"] = "/bin/jq" };

    // The trusted-logins read's answer, get_trusted_apps' jq's, trusted_users_from's jq -c's and pr-standoff's
    public ChildOutput Logins { get; set; } = Output(status: 0, text: "[\"a\",\"b\"]\n");

    public ChildOutput Apps { get; set; } = Output(status: 0, text: "[\"copilot-pull-request-reviewer\"]\n");

    public ChildOutput Users { get; set; } = Output(status: 0, text: "[\"a\"]\n");

    public ChildOutput StandOff { get; set; } = Output(status: 0, text: "none\n");

    public bool SameDirectory { get; set; } = true;

    public bool SameFiles { get; set; } = true;

    public bool Settings { get; set; } = true;

    public bool Runnable { get; set; } = true;

    public List<string> Calls { get; } = [];

    public List<string> Inputs { get; } = [];

    public List<IReadOnlyList<ReadOnlyMemory<byte>>> Environments { get; } = [];

    public static ChildOutput Output(int status, string text)
    {
        return new(Status: status, Started: true, Output: Encoding.UTF8.GetBytes(text));
    }

    public bool SameWorkingDirectory(int child)
    {
        return this.SameDirectory;
    }

    public byte[]? Find(IReadOnlyList<string> directories, string name)
    {
        return this.Found.TryGetValue(key: name, value: out string? path) ? Encoding.UTF8.GetBytes(path) : null;
    }

    public bool CanRun(ReadOnlySpan<byte> path)
    {
        return this.Runnable;
    }

    public bool SameStandardFiles(int child)
    {
        return this.SameFiles;
    }

    public bool SameSettings(int child)
    {
        return this.Settings;
    }

    public ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Record(how: "read", path: path, arguments: arguments, environment: environment);

        return this.Logins;
    }

    // jq (get_trusted_apps) or the tool (pr-standoff), by the first argument
    public ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    )
    {
        this.Record(how: "input", path: path, arguments: arguments, environment: environment);
        this.Inputs.Add(Encoding.UTF8.GetString(input.Span));

        return arguments[0].Span.SequenceEqual("jq"u8) ? this.Apps : this.StandOff;
    }

    public ChildOutput ReadFromInputQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    )
    {
        this.Record(how: "quiet", path: path, arguments: arguments, environment: environment);
        this.Inputs.Add(Encoding.UTF8.GetString(input.Span));

        return this.Users;
    }

    public void Warn(ReadOnlySpan<byte> message)
    {
        this.Calls.Add("warn " + Encoding.UTF8.GetString(message));
    }

    private void Record(
        string how,
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    )
    {
        this.Calls.Add(
            how
                + " "
                + Encoding.UTF8.GetString(path)
                + " "
                + string.Join(separator: ' ', values: arguments.Select(static a => Encoding.UTF8.GetString(a.Span)))
        );
        this.Environments.Add(environment);
    }
}
