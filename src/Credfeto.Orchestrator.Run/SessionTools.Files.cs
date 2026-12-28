using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// Session's files (slice 127 of 128 of #252): temporary files and directories made by mktemp as lib/podman made them
// (TMPDIR set to the directory given, mode 0600 or 0700), what is at a path judged by test as bash judged it, the
// per-item directory's idleness by find as transcript_item_idle judged it, and plain reads and writes
public sealed partial class SessionTools
{
    // transcript_item_idle: exit 0 idle, 1 not, 2 when find cannot read the directory
    private const string IDLE_SCRIPT =
        "d=$1; m=$2; c=$3; "
        + "f=$(find \"$d\" -type f -print -quit 2>/dev/null) || exit 2; "
        + "if [ \"$c\" = 1 ] || [ -z \"$f\" ]; then "
        + "r=$(find \"$d\" -maxdepth 0 ! -mmin \"+$m\" -print 2>/dev/null) || exit 2; [ -z \"$r\" ] || exit 1; fi; "
        + "[ -n \"$f\" ] || exit 0; "
        + "r=$(find \"$d\" -type f ! -mmin \"+$m\" -print -quit 2>/dev/null) || exit 2; [ -z \"$r\" ]";

    // What test says is at the path: -L first (then -e), unless links are followed
    private const string KIND_SCRIPT =
        "p=$1; if [ \"$2\" = 0 ] && [ -L \"$p\" ]; then if [ -e \"$p\" ]; then echo link; else echo dangling; fi; "
        + "elif [ -S \"$p\" ]; then echo socket; elif [ -d \"$p\" ]; then echo directory; "
        + "elif [ -f \"$p\" ]; then echo file; elif [ -e \"$p\" ]; then echo other; else echo missing; fi";

    public string? TemporaryFile(string directory, string suffix)
    {
        return MakeTemporary(directory: directory, arguments: ["--suffix=" + suffix]);
    }

    public string? TemporaryDirectory(string directory, string suffix)
    {
        return MakeTemporary(directory: directory, arguments: ["-d", "--suffix=" + suffix]);
    }

    public bool WriteFile(string path, ReadOnlySpan<byte> content)
    {
        try
        {
            using FileStream stream = new(path: path, mode: FileMode.Create, access: FileAccess.Write);
            stream.Write(content);

            return true;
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

    public byte[]? ReadFile(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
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

    public bool CopyFile(string source, string destination)
    {
        return Attempt(() => File.Copy(sourceFileName: source, destFileName: destination, overwrite: true));
    }

    public bool MakeDirectories(string path)
    {
        return Attempt(() => Directory.CreateDirectory(path));
    }

    public bool OwnerOnly(string path)
    {
        return Attempt(() =>
            File.SetUnixFileMode(
                path: path,
                mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            )
        );
    }

    public bool Touch(string path)
    {
        return Attempt(() =>
            Directory.SetLastWriteTimeUtc(path: path, lastWriteTimeUtc: TimeProvider.System.GetUtcNow().UtcDateTime)
        );
    }

    public bool Delete(string path)
    {
        return path.Length == 0 || Attempt(() => File.Delete(path));
    }

    public bool DeleteTree(string path)
    {
        SessionPathKind kind = this.Kind(path: path, follow: false);

        return kind switch
        {
            SessionPathKind.Missing => true,
            SessionPathKind.Directory => Attempt(() => Directory.Delete(path: path, recursive: true)),
            _ => this.Delete(path),
        };
    }

    public SessionPathKind Kind(string path, bool follow)
    {
        SessionOutput output = Run(
            path: Shell,
            arguments: ["sh", "-c", KIND_SCRIPT, "sh", path, follow ? "1" : "0"],
            environment: ProcessEnvironment.ReadOwn(),
            io: ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Null)
        );

        return output.Trimmed switch
        {
            "link" => SessionPathKind.Link,
            "dangling" => SessionPathKind.DanglingLink,
            "socket" => SessionPathKind.Socket,
            "directory" => SessionPathKind.Directory,
            "file" => SessionPathKind.File,
            "other" => SessionPathKind.Other,
            _ => SessionPathKind.Missing,
        };
    }

    public IReadOnlyList<string>? Entries(string directory)
    {
        try
        {
            return
            [
                .. Directory
                    .EnumerateFileSystemEntries(directory)
                    .Where(entry => !Path.GetFileName(entry.AsSpan()).StartsWith('.'))
                    .Order(StringComparer.Ordinal),
            ];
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

    public IReadOnlyList<string> Files(string directory)
    {
        SessionOutput found = this.Program(
            name: "find",
            arguments: [directory, "-name", ".git", "-prune", "-o", "-type", "f", "-print0"],
            input: null
        );
        string prefix = directory + "/";

        return
        [
            .. found
                .Text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(path =>
                    path.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal)
                        ? path[prefix.Length..]
                        : path
                )
                .Order(StringComparer.Ordinal),
        ];
    }

    public bool? Idle(string directory, int minutes, bool directoryTimeCounts)
    {
        SessionOutput output = Run(
            path: Shell,
            arguments:
            [
                "sh",
                "-c",
                IDLE_SCRIPT,
                "sh",
                directory,
                minutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
                directoryTimeCounts ? "1" : "0",
            ],
            environment: ProcessEnvironment.ReadOwn(),
            io: ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Null, errors: ShellErrors.Null)
        );

        return output.Status switch
        {
            0 => true,
            1 => false,
            _ => null,
        };
    }

    // TMPDIR=<directory> mktemp <arguments> (the caller's TMPDIR for none): the path, or null when it failed
    private static string? MakeTemporary(string directory, IReadOnlyList<string> arguments)
    {
        byte[]? mktemp = FindOnPath("mktemp");

        if (mktemp is null)
        {
            return null;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> environment =
            directory.Length == 0
                ? ProcessEnvironment.ReadOwn()
                : ChildEnvironment.WithTemporaryAssignment(
                    environment: ProcessEnvironment.ReadOwn(),
                    name: "TMPDIR",
                    value: Encoding.UTF8.GetBytes(directory)
                );
        SessionOutput output = Run(
            path: mktemp,
            arguments: ["mktemp", .. arguments],
            environment: environment,
            io: ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Inherit)
        );
        string path = output.Trimmed;

        return output.Status == 0 && path.Length > 0 ? path : null;
    }

    private static bool Attempt(Action action)
    {
        try
        {
            action();

            return true;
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
