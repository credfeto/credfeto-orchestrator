using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// run's --start-up values (StartUpOptions): the bytes where they reach a message or a comparison, the text where they
// reach a command. The oneshot, checkout and state directories and the owner are UTF-8 (run refuses them otherwise), so
// their text and bytes agree. Owner is empty when main had none.
[DebuggerDisplay("OneshotDirectory={OneshotDirectory}")]
public sealed record StartUpValues(
    ReadOnlyMemory<byte> Command,
    ReadOnlyMemory<byte> EnvFile,
    string OneshotDirectory,
    string CheckoutDirectory,
    ReadOnlyMemory<byte> OneshotDirectoryBytes,
    ReadOnlyMemory<byte> CheckoutDirectoryBytes,
    string User,
    string StateDirectory,
    string Owner,
    string? Path,
    string? Home,
    string? SshAuthSock
);
