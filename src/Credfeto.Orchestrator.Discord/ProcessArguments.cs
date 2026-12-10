using System;
using System.Collections.Generic;
using System.IO;

namespace Credfeto.Orchestrator.Discord;

// The bytes of this process's arguments, from /proc/self/cmdline (the tool is built for Linux only). .NET hands Main
// its arguments decoded as UTF-8 with U+FFFD in place of every sequence that is not, which loses the bytes jq reads
public static class ProcessArguments
{
    private const string COMMAND_LINE = "/proc/self/cmdline";

    // Every argument the process was started with, the program first, or null when they cannot be read
    public static IReadOnlyList<ReadOnlyMemory<byte>>? ReadOwn()
    {
        try
        {
            return Split(File.ReadAllBytes(COMMAND_LINE));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The NUL-terminated arguments of a command line as /proc/<pid>/cmdline holds it
    public static IReadOnlyList<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> commandLine)
    {
        List<ReadOnlyMemory<byte>> arguments = [];
        int start = 0;

        while (start < commandLine.Length)
        {
            int end = commandLine.Span[start..].IndexOf((byte)0);
            int length = end < 0 ? commandLine.Length - start : end;
            arguments.Add(commandLine.Slice(start: start, length: length));
            start += length + 1;
        }

        return arguments;
    }
}
