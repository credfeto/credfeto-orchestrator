using System;
using System.Collections.Generic;
using System.IO;

namespace Credfeto.Orchestrator.Run;

// What a program a command run in this process starts (git, podman, timeout) gets, as the command's own child would
// have given it (slice 133 of 140 of #252): the command's environment as entries on top of this process's, and the
// program found as .NET finds it, on the command's PATH
public static class SelfToolPrograms
{
    private const string PATH = "PATH";

    private const UnixFileMode ANY_EXECUTE =
        UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    // The environment block as entries on top of this process's: each of the block's names set to its value as getenv
    // reads it (variable), and each name this process has that the block lacks removed (null)
    public static IReadOnlyDictionary<string, string?> Overrides(
        Func<string, string?> variable,
        IEnumerable<string> blockNames,
        IEnumerable<string> ownNames
    )
    {
        Dictionary<string, string?> overrides = [with(StringComparer.Ordinal)];

        foreach (string name in ownNames)
        {
            overrides[name] = null;
        }

        foreach (string name in blockNames)
        {
            overrides[name] = variable(name);
        }

        return overrides;
    }

    // A program as the command's .NET child would have resolved it: a rooted name as it is; then beside the
    // executable and in the working directory, both the same for the child; then each directory of the command's PATH
    // holding the name with an execute bit set. When the command's PATH is this process's, the name is left for
    // Process to resolve, which does the same. A program that is not found is a path that is not there, so starting
    // it fails as the child's start would have, never finding it on this process's PATH instead
    public static Func<string, string> Resolver(Func<string, string?> variable)
    {
        string? path = variable(PATH);

        return StringComparer.Ordinal.Equals(x: path, y: Environment.GetEnvironmentVariable(PATH))
            ? static name => name
            : name => Resolve(name: name, path: path);
    }

    private static string Resolve(string name, string? path)
    {
        if (Path.IsPathRooted(name))
        {
            return name;
        }

        string? beside = BesideExecutable(name);

        if (beside is not null)
        {
            return beside;
        }

        string current = Path.Combine(path1: Directory.GetCurrentDirectory(), path2: name);

        if (File.Exists(current) || path is null)
        {
            return current;
        }

        foreach (string directory in path.Split(':'))
        {
            string candidate = Path.Combine(path1: directory, path2: name);

            if (File.Exists(candidate) && IsExecutable(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return current;
    }

    private static string? BesideExecutable(string name)
    {
        if (Environment.ProcessPath is not { } executable || Path.GetDirectoryName(executable) is not { } directory)
        {
            return null;
        }

        string candidate = Path.Combine(path1: directory, path2: name);

        return File.Exists(candidate) ? candidate : null;
    }

    private static bool IsExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        try
        {
            return (File.GetUnixFileMode(path) & ANY_EXECUTE) != UnixFileMode.None;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
