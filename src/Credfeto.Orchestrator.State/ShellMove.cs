using System;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// mv's copy_internal (GNU coreutils 9.12, move mode, no options) once renaming without replacing failed: the checks
// on a name that is there already (same_file_ok, a directory in the way), the plain rename, and the copy and removal
// of a move across file systems, each as the probes of the real mv showed it
[SupportedOSPlatform("linux")]
internal static class ShellMove
{
    public static string? Over(
        ReadOnlySpan<byte> source,
        int directory,
        ReadOnlySpan<byte> destination,
        int renameError
    )
    {
        ShellFileStatus? found = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: source,
            follow: false,
            error: out int sourceError
        );

        if (found is not { } from)
        {
            return $"mv: cannot stat {ShellSteps.Show(source)}: {UnixFiles.Describe(sourceError)}";
        }

        if (renameError == ShellSteps.Exists)
        {
            string? refused = Replacing(source: source, from: from, directory: directory, destination: destination);

            if (refused is not null)
            {
                return refused;
            }

            renameError = UnixFiles.RenameAt(
                fromDirectory: UnixFiles.WorkingDirectory,
                from: source,
                toDirectory: directory,
                to: destination,
                flags: 0
            );

            if (renameError == 0)
            {
                return null;
            }
        }

        if (renameError != ShellSteps.CrossDevice)
        {
            return $"mv: cannot move {ShellSteps.Show(source)} to {ShellSteps.Show(destination)}: "
                + UnixFiles.Describe(renameError);
        }

        return Across(source: source, from: from, directory: directory, destination: destination);
    }

    // What mv refuses before replacing an existing name: the same file under both names, or a directory
    private static string? Replacing(
        ReadOnlySpan<byte> source,
        ShellFileStatus from,
        int directory,
        ReadOnlySpan<byte> destination
    )
    {
        if (UnixFiles.StatusAt(directory: directory, path: destination, follow: false, error: out _) is not { } to)
        {
            return null;
        }

        if (!SameFileOk(source: source, from: from, directory: directory, destination: destination, to: to))
        {
            return $"mv: {ShellSteps.Show(source)} and {ShellSteps.Show(destination)} are the same file";
        }

        return to.IsDirectory && !from.IsDirectory
            ? $"mv: cannot overwrite directory {ShellSteps.Show(destination)} with non-directory"
            : null;
    }

    // copy.c same_file_ok for mv: two links are fine unless they are the same name (or one link under two names); a
    // link onto a file with more links is fine unless the link resolves to that very name; a link onto anything else
    // is refused when it resolves to it; a link in the way is replaced; two names of one file are refused
    private static bool SameFileOk(
        ReadOnlySpan<byte> source,
        ShellFileStatus from,
        int directory,
        ReadOnlySpan<byte> destination,
        ShellFileStatus to
    )
    {
        bool same = from.IsSameFile(to);

        if (from.IsSymbolicLink && to.IsSymbolicLink)
        {
            bool sameName = SameName(
                sourceDirectory: UnixFiles.WorkingDirectory,
                source: source,
                destinationDirectory: directory,
                destination: destination
            );

            return !sameName && !same;
        }

        if (from.IsSymbolicLink && to.Links > 1 && UnixFiles.CanonicalName(source) is { } resolved)
        {
            return !SameName(
                sourceDirectory: UnixFiles.WorkingDirectory,
                source: resolved,
                destinationDirectory: directory,
                destination: destination
            );
        }

        if (to.IsSymbolicLink)
        {
            return true;
        }

        if (!from.IsSymbolicLink)
        {
            return !same;
        }

        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: source, follow: true, error: out _)
                is not { } target
            || !target.IsSameFile(to);
    }

    // gnulib same_nameat: the same last part in the same directory (the directories compared without following a
    // link)
    private static bool SameName(
        int sourceDirectory,
        ReadOnlySpan<byte> source,
        int destinationDirectory,
        ReadOnlySpan<byte> destination
    )
    {
        if (!ShellSteps.LastComponent(source).SequenceEqual(ShellSteps.LastComponent(destination)))
        {
            return false;
        }

        return UnixFiles.StatusAt(
                directory: sourceDirectory,
                path: ShellSteps.DirectoryName(source),
                follow: false,
                error: out _
            )
                is { } left
            && UnixFiles.StatusAt(
                directory: destinationDirectory,
                path: ShellSteps.DirectoryName(destination),
                follow: false,
                error: out _
            )
                is { } right
            && left.IsSameFile(right);
    }

    // A move across file systems: a directory in the way refused, the name removed (nothing there is fine), the file
    // or link copied with its times and mode (and owner, where allowed), then the source removed
    private static string? Across(
        ReadOnlySpan<byte> source,
        ShellFileStatus from,
        int directory,
        ReadOnlySpan<byte> destination
    )
    {
        if (
            UnixFiles.StatusAt(directory: directory, path: destination, follow: false, error: out _)
                is { IsDirectory: true }
            && !from.IsDirectory
        )
        {
            return $"mv: cannot overwrite directory {ShellSteps.Show(destination)} with non-directory";
        }

        int error = UnixFiles.RemoveAt(directory: directory, path: destination, flags: 0);

        if (error is not 0 and not ShellSteps.NotFound)
        {
            return $"mv: inter-device move failed: {ShellSteps.Show(source)} to {ShellSteps.Show(destination)}; "
                + $"unable to remove target: {UnixFiles.Describe(error)}";
        }

        string? failed = from.IsSymbolicLink
            ? CopyLink(source: source, from: from, directory: directory, destination: destination)
            : CopyFile(source: source, from: from, directory: directory, destination: destination);

        if (failed is not null)
        {
            return failed;
        }

        error = UnixFiles.RemoveAt(directory: UnixFiles.WorkingDirectory, path: source, flags: 0);

        return error == 0 ? null : $"mv: cannot remove {ShellSteps.Show(source)}: {UnixFiles.Describe(error)}";
    }

    private static string? CopyLink(
        ReadOnlySpan<byte> source,
        ShellFileStatus from,
        int directory,
        ReadOnlySpan<byte> destination
    )
    {
        byte[]? target = UnixFiles.ReadLinkAt(
            directory: UnixFiles.WorkingDirectory,
            path: source,
            error: out int error
        );

        if (target is null)
        {
            return $"mv: cannot read symbolic link {ShellSteps.Show(source)}: {UnixFiles.Describe(error)}";
        }

        error = UnixFiles.MakeSymbolicLinkAt(target: target, directory: directory, path: destination);

        if (error != 0)
        {
            return $"mv: cannot create symbolic link {ShellSteps.Show(destination)}: {UnixFiles.Describe(error)}";
        }

        _ = UnixFiles.SetTimesAt(directory: directory, path: destination, times: from, flags: UnixFiles.NoFollow);

        return null;
    }

    private static string? CopyFile(
        ReadOnlySpan<byte> source,
        ShellFileStatus from,
        int directory,
        ReadOnlySpan<byte> destination
    )
    {
        if (!from.IsRegularFile)
        {
            return $"mv: {ShellSteps.Show(source)} is not a regular file or link, which the tool does not copy";
        }

        int input = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: source,
            flags: ShellSteps.ReadOnlyNoFollow,
            mode: 0,
            error: out int error
        );

        if (input < 0)
        {
            return $"mv: cannot open {ShellSteps.Show(source)} for reading: {UnixFiles.Describe(error)}";
        }

        try
        {
            int output = UnixFiles.OpenAt(
                directory: directory,
                path: destination,
                flags: ShellSteps.NewExclusive,
                mode: (int)(from.Permissions & ShellSteps.OwnerAll),
                error: out error
            );

            if (output < 0)
            {
                return $"mv: cannot create regular file {ShellSteps.Show(destination)}: {UnixFiles.Describe(error)}";
            }

            error = CopyContent(input: input, output: output, from: from);
            int closed = UnixFiles.CloseDescriptor(output);
            error = error != 0 ? error : closed;

            if (error == 0)
            {
                return null;
            }

            _ = UnixFiles.RemoveAt(directory: directory, path: destination, flags: 0);

            return $"mv: cannot copy {ShellSteps.Show(source)} to {ShellSteps.Show(destination)}: "
                + UnixFiles.Describe(error);
        }
        finally
        {
            ShellSteps.Release(input);
        }
    }

    // The bytes, then the owner and group (when they differ and the kernel allows it), the times and the mode
    private static int CopyContent(int input, int output, ShellFileStatus from)
    {
        byte[] buffer = new byte[ShellSteps.CopyChunk];

        while (true)
        {
            int count = UnixFiles.ReadSome(descriptor: input, buffer: buffer, error: out int error);

            if (count < 0)
            {
                return error;
            }

            if (count == 0)
            {
                break;
            }

            error = UnixFiles.WriteAll(descriptor: output, content: buffer.AsSpan(start: 0, length: count));

            if (error != 0)
            {
                return error;
            }
        }

        bool otherOwner =
            UnixFiles.StatusOf(descriptor: output, error: out _) is { } made
            && (made.Owner, made.Group) != (from.Owner, from.Group);

        if (otherOwner)
        {
            _ = UnixFiles.SetDescriptorOwner(descriptor: output, owner: from.Owner, group: from.Group);
        }

        int timesError = UnixFiles.SetTimesAt(directory: output, path: [], times: from, flags: 0);

        return timesError != 0 ? timesError : UnixFiles.SetDescriptorMode(descriptor: output, mode: from.Permissions);
    }
}
