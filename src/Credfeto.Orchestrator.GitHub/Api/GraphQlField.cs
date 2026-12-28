using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.GitHub.Api;

// One -f (a string) or -F (Typed: true, false, null and integers as JSON, anything else a string) name=value of a
// GraphQL call; the field named query is the query, every other one a variable
[DebuggerDisplay("{Name}={Value}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct GraphQlField(string Name, string Value, bool Typed);
