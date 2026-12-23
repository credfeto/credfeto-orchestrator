using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Unicode;
using Credfeto.Orchestrator.Config;

namespace Credfeto.Orchestrator.Run;

// What the run's steps for the child oneshot (PullRequestRead, PullRequestBlocked) share about running a command as
// that oneshot's bash ran it: the directories PATH names, how bash finds a command and the environment it gives it
public static class ShellCommands
{
    // The directories bash searches for a command, from PATH and HOME as the child sent them; null when PATH is unset
    // or either is not UTF-8, or the search could differ from bash's (RequiredTools.Directories)
    public static IReadOnlyList<string>? Directories(ReadOnlyMemory<byte>? path, ReadOnlyMemory<byte>? home)
    {
        if (!OperatingSystem.IsLinux() || path is not { } given || !Utf8.IsValid(given.Span))
        {
            return null;
        }

        if (home is { } set && !Utf8.IsValid(set.Span))
        {
            return null;
        }

        string pathText = Encoding.UTF8.GetString(given.Span);
        string? homeText = home is { } value ? Encoding.UTF8.GetString(value.Span) : null;

        return RequiredTools.Directories(path: pathText, home: homeText, refusal: out _);
    }

    // bash runs a command name holding a "/" as it is, else the first it finds in PATH; null when it would not run it
    public static byte[]? Find(ICommandLookup tools, ReadOnlySpan<byte> command, IReadOnlyList<string> directories)
    {
        return command.Contains((byte)'/')
            ? AsGiven(tools: tools, command: command)
            : Searched(tools: tools, command: command, directories: directories);
    }

    // A command name holding a "/": the name itself when bash could run it, else null
    private static byte[]? AsGiven(ICommandLookup tools, ReadOnlySpan<byte> command)
    {
        return tools.CanRun(command) ? command.ToArray() : null;
    }

    // A command name without a "/": the first match in the PATH directories, or null for an empty or non-UTF-8 name
    private static byte[]? Searched(ICommandLookup tools, ReadOnlySpan<byte> command, IReadOnlyList<string> directories)
    {
        if (command.IsEmpty || !Utf8.IsValid(command))
        {
            return null;
        }

        string name = Encoding.UTF8.GetString(command);

        return tools.Find(directories: directories, name: name);
    }

    // The environment bash gave the command at commandPath: its exported variables, "_" the command's path
    public static IReadOnlyList<ReadOnlyMemory<byte>> Environment(
        IReadOnlyList<ReadOnlyMemory<byte>> exported,
        ReadOnlyMemory<byte> commandPath
    )
    {
        return ChildEnvironment.WithAssignment(environment: exported, name: "_", value: commandPath.Span);
    }
}
