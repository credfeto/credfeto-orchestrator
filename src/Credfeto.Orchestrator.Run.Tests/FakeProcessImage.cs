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

    // Spawn's answer: the child's pid, or an error number negated
    public int SpawnAnswer { get; init; } = 4321;

    // WaitForwarding's answer: the child's wait status, or an error number negated
    public int WaitAnswer { get; init; }

    public ulong? Forwarded { get; private set; }

    // OpenLoopChannel's answer (slice 118 of ~123)
    public LoopChannel? Channel { get; init; } = new(ChildReads: 5, ToChild: 6, FromChild: 7, ChildWrites: 8);

    // The loop WaitForwarding was given
    public LoopService? Loop { get; private set; }

    public byte[]? SpawnPath { get; private set; }

    public IReadOnlyList<byte[]>? SpawnArguments { get; private set; }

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

    public int Spawn(ReadOnlySpan<byte> path, IReadOnlyList<ReadOnlyMemory<byte>> arguments, ulong blockedSignals)
    {
        this.Calls.Add($"spawn {blockedSignals:x}");
        this.SpawnPath = path.ToArray();
        this.SpawnArguments = [.. arguments.Select(argument => argument.ToArray())];

        return this.SpawnAnswer;
    }

    public void Close(int descriptor)
    {
        this.Calls.Add($"close {descriptor}");
    }

    public LoopChannel? OpenLoopChannel()
    {
        this.Calls.Add("loop-channel");

        return this.Channel;
    }

    public int WaitForwarding(int pid, ulong forward, LoopService? loop)
    {
        this.Calls.Add(loop is null ? $"wait {pid}" : $"wait {pid} loop");
        this.Forwarded = forward;
        this.Loop = loop;

        return this.WaitAnswer;
    }

    public int EndAs(int waitStatus)
    {
        this.Calls.Add($"end-as {waitStatus:x}");

        return (waitStatus & 0x7f) == 0 ? (waitStatus >> 8) & 0xff : 128 + (waitStatus & 0x7f);
    }
}
