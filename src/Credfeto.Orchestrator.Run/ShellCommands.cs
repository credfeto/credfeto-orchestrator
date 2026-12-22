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

        return RequiredTools.Directories(
            path: Encoding.UTF8.GetString(given.Span),
            home: home is { } value ? Encoding.UTF8.GetString(value.Span) : null,
            refusal: out _
        );
    }

    // bash runs a command name holding a "/" as it is, else the first it finds in PATH; null when it would not run it
    public static byte[]? Find(ICommandLookup tools, ReadOnlySpan<byte> command, IReadOnlyList<string> directories)
    {
        if (command.Contains((byte)'/'))
        {
            return tools.CanRun(command) ? command.ToArray() : null;
        }

        return command.IsEmpty || !Utf8.IsValid(command)
            ? null
            : tools.Find(directories: directories, name: Encoding.UTF8.GetString(command));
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
