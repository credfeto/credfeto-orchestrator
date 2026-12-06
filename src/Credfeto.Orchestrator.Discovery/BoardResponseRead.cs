using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Discovery;

// One gh --jq read BoardWrites.ResponseField makes: the field path the filter follows, and whether the filter ends in
// `// empty` (null or false then prints nothing, not an empty line)
[DebuggerDisplay("EmptyAlternative={EmptyAlternative}")]
internal sealed record BoardResponseRead(IReadOnlyList<string> Path, bool EmptyAlternative);
