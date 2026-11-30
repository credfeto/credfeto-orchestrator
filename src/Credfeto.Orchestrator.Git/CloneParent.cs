using System;
using System.IO;
using System.Linq;

namespace Credfeto.Orchestrator.Git;

// The parent directory clone_repository makes before it clones, as mkdir -p "$(dirname <dir>)" makes it
public static class CloneParent
{
    // The owner's write and search bits: GNU mkdir -p gives every directory it makes on the way to the last one
    // u+wx whatever the umask says, and the last one only what the umask leaves, which Directory.CreateDirectory
    // does not tell apart
    private const int OWNER_WRITE_AND_SEARCH = 0b011_000_000;

    // dirname <path>, as coreutils prints it: trailing slashes and the last name dropped, then the slashes before it;
    // "." when there is no slash, "/" when only slashes are left
    public static string Of(string path)
    {
        ReadOnlySpan<char> text = path.AsSpan().TrimEnd('/');

        if (text.IsEmpty)
        {
            return path.Length == 0 ? "." : "/";
        }

        int slash = text.LastIndexOf('/');

        if (slash < 0)
        {
            return ".";
        }

        ReadOnlySpan<char> parent = text[..slash].TrimEnd('/');

        return parent.IsEmpty ? "/" : parent.ToString();
    }

    // Refuses, before anything changes, a missing parent the tool would not make exactly as mkdir -p makes it: when the
    // umask takes away the owner's write or search bit, or cannot be read, and when the path holds a "." or ".."
    // name (mkdir -p makes the directory a ".." comes after; .NET drops it from the path first)
    public static void Check(string parent, bool missing, int? umask)
    {
        if (!missing)
        {
            return;
        }

        if (umask is null)
        {
            throw new GitRefusedException("the umask cannot be read, so the parent directory is left to mkdir -p");
        }

        if ((umask.Value & OWNER_WRITE_AND_SEARCH) != 0)
        {
            throw new GitRefusedException("the umask takes away u+wx, which mkdir -p gives the directories on the way");
        }

        string? dot = parent
            .Split('/')
            .FirstOrDefault(name =>
                StringComparer.Ordinal.Equals(x: name, y: ".") || StringComparer.Ordinal.Equals(x: name, y: "..")
            );

        if (dot is not null)
        {
            throw new GitRefusedException($"the parent directory '{parent}' has a '{dot}' in it");
        }

        CheckNearestThere(parent);
    }

    // The nearest path above the parent that is there must be a directory (a file, or a link that leads nowhere,
    // stops mkdir -p), so a dry run refuses what the write itself would fail to make
    private static void CheckNearestThere(string parent)
    {
        string? current = parent;

        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(current))
            {
                return;
            }

            if (File.Exists(current))
            {
                throw new GitRefusedException($"'{current}', above the parent directory, is not a directory");
            }

            current = Path.GetDirectoryName(current);
        }
    }

    // Makes the parent and every missing directory above it; one that cannot be made is refused, so bash's mkdir -p
    // runs and says why
    public static void Create(string parent)
    {
        try
        {
            Directory.CreateDirectory(parent);
        }
        catch (IOException exception)
        {
            throw new GitRefusedException(
                message: $"the parent directory '{parent}' cannot be made: {exception.Message}",
                innerException: exception
            );
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new GitRefusedException(
                message: $"the parent directory '{parent}' cannot be made: {exception.Message}",
                innerException: exception
            );
        }
    }
}
