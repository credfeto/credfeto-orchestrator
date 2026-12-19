using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// A message built from byte runs: text the tool writes and bytes bash passed, which need not be UTF-8
internal sealed class MessageBytes
{
    private readonly List<byte> _bytes = [];

    public MessageBytes Add(ReadOnlySpan<byte> part)
    {
        this._bytes.AddRange(part);

        return this;
    }

    public byte[] ToArray()
    {
        return [.. this._bytes];
    }
}
