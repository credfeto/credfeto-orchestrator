using System;
using System.Security.Cryptography;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The hash RestNotices' waiting latch keys on (slice 130 of 141 of #252): the SHA-256 of the content as lowercase hex,
// what $(printf ... | sha256sum | awk '{ print $1 }') kept, computed in this process
internal static class RestDiscordHash
{
    public static byte[] Of(ReadOnlySpan<byte> content)
    {
        return Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(content)));
    }
}
