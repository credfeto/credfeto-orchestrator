using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Run.Tests;

internal sealed class FakeProcessImage : IProcessImage
{
    public string? CannotRunAnswer { get; init; }

    public ulong? HardLimit { get; init; } = 1_048_576;

    public string? RestoreAnswer { get; init; }

    public int ExecErrno { get; init; } = 2;

    public List<string> Calls { get; } = [];

    public byte[]? ExecPath { get; private set; }

    public IReadOnlyList<byte[]>? ExecArguments { get; private set; }

    public string? SetVariableAnswer { get; init; }

    public string? SetVariable(string name, ReadOnlySpan<byte> value)
    {
        this.Calls.Add("setenv " + name + "=" + System.Text.Encoding.UTF8.GetString(value));

        return this.SetVariableAnswer;
    }

    public string? UnsetVariable(string name)
    {
        this.Calls.Add("unsetenv " + name);

        return this.SetVariableAnswer;
    }

    public string? CannotRun(ReadOnlySpan<byte> path)
    {
        this.Calls.Add("can-run " + Convert.ToHexStringLower(path));

        return this.CannotRunAnswer;
    }

    public ulong? OpenFilesHardLimit()
    {
        this.Calls.Add("hard-limit");

        return this.HardLimit;
    }

    public string? Restore(ulong ignoredSignals, ulong blockedSignals, ulong openFiles)
    {
        this.Calls.Add($"restore {ignoredSignals:x} {blockedSignals:x} {openFiles}");

        return this.RestoreAnswer;
    }

    public int Exec(ReadOnlySpan<byte> path, IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        this.Calls.Add("exec");
        this.ExecPath = path.ToArray();
        this.ExecArguments = [.. arguments.Select(argument => argument.ToArray())];

        return this.ExecErrno;
    }
}
