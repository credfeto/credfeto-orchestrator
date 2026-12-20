using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Config;

// check_required_tools (lib/core) asked bash's `command -v` for each tool. Following links, bash takes the first file
// of that name in the PATH that is not a directory and that the effective user may run (eaccess X_OK); failing that it
// falls back to the first name that exists at all, which counts as found unless it is a directory. So a name is found
// when the first that exists is not a directory, or when a directory comes first and a runnable file follows. PATH is
// split at each colon; an empty element is the working directory; an element that is "~" or starts with "~/" has HOME
// put in place of the "~". PATH unset finds nothing.
[SupportedOSPlatform("linux")]
public static class RequiredTools
{
    // The one name check_required_tools reported when neither digest tool was found
    public const string DigestTools = "sha256sum or shasum";

    private const char SEPARATOR = ':';

    private const char TILDE = '~';

    private const string TILDE_SLASH = "~/";

    private const string WORKING_DIRECTORY = ".";

    private const string REPLACEMENT_CHARACTER = "�";

    // X_OK
    private const int RUN = 1;

    // In check_required_tools' order: it stopped at the first one missing, then checked the two digest tools
    public static IReadOnlyList<string> Names { get; } =
    ["curl", "jq", "podman", "gh", "git", "awk", "grep", "flock", "timeout"];

    private static readonly IReadOnlyList<string> DigestNames = ["sha256sum", "shasum"];

    // The first tool check_required_tools would report missing, empty when it found them all, or null (refusal holds
    // why) when the search cannot be made as bash makes it: a value that is not UTF-8, or a tilde element bash would
    // expand another way (~user, ~+, ~-, or HOME unset or empty)
    public static string? FirstMissing(string? path, string? home, out string refusal)
    {
        IReadOnlyList<string>? directories = Directories(path: path, home: home, refusal: out refusal);

        if (directories is null)
        {
            return null;
        }

        string? missing = Names.FirstOrDefault(name => !IsFound(directories: directories, name: name));

        if (missing is not null)
        {
            return missing;
        }

        return DigestNames.Any(name => IsFound(directories: directories, name: name)) ? string.Empty : DigestTools;
    }

    // The directories bash searches, in order; null when it cannot be told
    public static IReadOnlyList<string>? Directories(string? path, string? home, out string refusal)
    {
        refusal = string.Empty;

        if (path is null)
        {
            return [];
        }

        if (path.Contains(REPLACEMENT_CHARACTER, StringComparison.Ordinal))
        {
            refusal = "PATH is not UTF-8";

            return null;
        }

        List<string> directories = [];

        foreach (string element in path.Split(SEPARATOR))
        {
            string? directory = Directory(element: element, home: home, refusal: out refusal);

            if (directory is null)
            {
                return null;
            }

            directories.Add(directory);
        }

        return directories;
    }

    private static string? Directory(string element, string? home, out string refusal)
    {
        refusal = string.Empty;

        if (element.Length == 0)
        {
            return WORKING_DIRECTORY;
        }

        if (element[0] != TILDE)
        {
            return element;
        }

        if (
            !StringComparer.Ordinal.Equals(x: element, y: "~")
            && !element.StartsWith(TILDE_SLASH, StringComparison.Ordinal)
        )
        {
            refusal = "a PATH element starts with a ~ form other than ~ and ~/";

            return null;
        }

        if (string.IsNullOrEmpty(home) || home.Contains(REPLACEMENT_CHARACTER, StringComparison.Ordinal))
        {
            refusal = "a PATH element starts with ~ and HOME is unset, empty or not UTF-8";

            return null;
        }

        return home + element[1..];
    }

    // The file bash runs for name (slice 111 of ~119: the tool runs curl as lib/discord did): the first in the
    // directories that is not a directory and that the effective user may run, following links; null when there is
    // none, where bash fails to run it
    public static byte[]? Find(IReadOnlyList<string> directories, string name)
    {
        foreach (string directory in directories)
        {
            byte[] candidate = Encoding.UTF8.GetBytes(directory + "/" + name);
            ShellFileStatus? status = UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: candidate,
                follow: true,
                error: out _
            );

            if (status is { IsDirectory: false } && CanRun(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool IsFound(IReadOnlyList<string> directories, string name)
    {
        bool directoryFirst = false;

        foreach (string directory in directories)
        {
            byte[] candidate = Encoding.UTF8.GetBytes(directory + "/" + name);
            ShellFileStatus? status = UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: candidate,
                follow: true,
                error: out _
            );

            if (status is not { } exists)
            {
                continue;
            }

            if (exists.IsDirectory)
            {
                directoryFirst = true;

                continue;
            }

            if (!directoryFirst || CanRun(candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CanRun(byte[] path)
    {
        return UnixFiles.AccessAt(
                directory: UnixFiles.WorkingDirectory,
                path: path,
                access: RUN,
                flags: UnixFiles.EffectiveAccess
            ) == 0;
    }
}
