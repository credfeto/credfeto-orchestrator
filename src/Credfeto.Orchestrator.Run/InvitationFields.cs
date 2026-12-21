using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One line of the tool's github repo-invitations answer as `IFS=$'\t' read -r id repository expired` splits it (slice
// 115 of ~122): tab is IFS white space, so tabs before the first field are skipped and a run of tabs ends a field; the
// last variable takes the rest of the line, its trailing tabs dropped; a variable the line does not reach is empty
[DebuggerDisplay("Id={Id}, Repository={Repository}")]
public sealed record InvitationFields(
    ReadOnlyMemory<byte> Id,
    ReadOnlyMemory<byte> Repository,
    ReadOnlyMemory<byte> Expired
)
{
    private const byte TAB = (byte)'\t';

    public static InvitationFields Read(ReadOnlySpan<byte> line)
    {
        ReadOnlySpan<byte> rest = line.TrimStart(TAB);
        ReadOnlyMemory<byte> id = Word(ref rest);
        ReadOnlyMemory<byte> repository = Word(ref rest);

        return new(Id: id, Repository: repository, Expired: rest.TrimEnd(TAB).ToArray());
    }

    // The field up to the next tab, then the run of tabs after it skipped
    private static byte[] Word(ref ReadOnlySpan<byte> rest)
    {
        int end = rest.IndexOf(TAB);

        if (end < 0)
        {
            byte[] all = rest.ToArray();
            rest = [];

            return all;
        }

        byte[] word = rest[..end].ToArray();
        rest = rest[end..].TrimStart(TAB);

        return word;
    }
}
