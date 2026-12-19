using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman;

// The parts of a Claude 429 message parse_reset_time's regex captured (BASH_REMATCH 2's month word and day, 3, 4 less
// its colon, 5 and 6), as bytes: Word and Day are null when the message gave no date, Minutes when it gave no minutes
[DebuggerDisplay("Hour={Hour.Length} Pm={Pm} Zone={Zone.Length}")]
internal sealed record RateLimitReset(byte[]? Word, byte[]? Day, byte[] Hour, byte[]? Minutes, bool Pm, byte[] Zone);
