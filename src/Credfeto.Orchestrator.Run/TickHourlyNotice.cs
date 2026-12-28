using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One hourly-deduped notice of TickNotices: its dedup key and owner, the payload kind, the name its build-failure
// warning gives it, and the webhook list it goes to
[DebuggerDisplay("Kind={Kind}, Key={Key}")]
internal sealed record TickHourlyNotice(string Key, string Owner, string Kind, string Name, string Webhooks);
