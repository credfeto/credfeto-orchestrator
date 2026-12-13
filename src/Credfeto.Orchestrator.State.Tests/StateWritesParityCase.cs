using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.State.Tests;

// One case of test/fixtures/state-writes-parity.json: Arguments, Stdout and each file's path, content and link target
// are printf %b text; Left is every path left under the state directory, as StateWritesTree.ListAsync gives it.
// ToolStatus is what the tool must exit with for a write that has no bash since slice 86 (null when the function asks
// the tool nothing), ToolStdout what link-pivot-dir prints for a link_pivot case (its words, each followed by a
// newline, as printf %b text), Locale the LC_ALL the case runs under, when it has one of its own, and Cwd the
// directory under the state directory (printf %b text) the case runs in, when it has one
[DebuggerDisplay("Function={Function}, Tool={Tool}, Status={Status}")]
public sealed record StateWritesParityCase(
    string Function,
    IReadOnlyList<string> Arguments,
    int Umask,
    bool SessionDirectory,
    IReadOnlyList<StateWritesParityFile> Files,
    IReadOnlyDictionary<string, string> Globals,
    string Tool,
    int? ToolStatus,
    string? ToolStdout,
    string? Locale,
    string? Cwd,
    string Stdout,
    int Status,
    IReadOnlyList<string> Left
);
