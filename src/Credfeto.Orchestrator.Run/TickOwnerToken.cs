using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// load_token_for_owner's answer: the token (empty for none), and when the owner's token file is unsafe, the file and
// why (read_token_if_safe's warning), both empty otherwise
[DebuggerDisplay("Problem={Problem}")]
public sealed record TickOwnerToken(string Token, string File, string Problem);
