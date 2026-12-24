using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What notify_discord_blocked_item hands build_discord_blocked_item_payload besides the URL, repository and type: the
// title cut to 240 characters (without its "Blocked: "), the priority, the sub-status and the reason cut to 900
[DebuggerDisplay("Priority={Priority}")]
internal sealed record BlockedNoticeFields(byte[] Title, byte[] Priority, byte[] Substatus, byte[] Reason);
