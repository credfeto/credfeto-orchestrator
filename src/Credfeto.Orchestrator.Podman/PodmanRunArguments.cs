using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

// The podman arguments run-container reads on stdin, as bash's printf '%s\0' writes them: each one ended by a NUL.
// They are held only in memory and handed to podman; nothing here writes them anywhere.
public static class PodmanRunArguments
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    // Reads every argument; refuses (bash then runs the container) when there is none, when the last is not ended by a
    // NUL, or when one is not UTF-8, since it could not be handed to podman as it came
    public static async ValueTask<IReadOnlyList<string>> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        await using MemoryStream buffer = new();
        await input.CopyToAsync(destination: buffer, cancellationToken: cancellationToken);

        return Split(buffer.ToArray());
    }

    public static IReadOnlyList<string> Split(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            throw new PodmanRefusedException("no podman arguments were given on stdin");
        }

        if (bytes[^1] != 0)
        {
            throw new PodmanRefusedException("the podman arguments on stdin do not end with a NUL");
        }

        List<string> arguments = [];

        while (!bytes.IsEmpty)
        {
            int end = bytes.IndexOf((byte)0);
            arguments.Add(Decode(bytes[..end]));
            bytes = bytes[(end + 1)..];
        }

        return arguments;
    }

    private static string Decode(ReadOnlySpan<byte> argument)
    {
        try
        {
            return StrictUtf8.GetString(argument);
        }
        catch (DecoderFallbackException exception)
        {
            throw new PodmanRefusedException(
                message: "a podman argument on stdin is not UTF-8",
                innerException: exception
            );
        }
    }
}
