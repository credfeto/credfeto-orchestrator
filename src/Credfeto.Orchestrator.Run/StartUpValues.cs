using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// run's --start-up values (StartUpOptions): the bytes where they reach a message or a comparison, the text where they
// reach a command. The oneshot, checkout, state and config directories and the owner are UTF-8 (run refuses them
// otherwise), so their text and bytes agree. Owner is empty when main had none. SshAuthSockBytes is the socket's bytes
// (null when bash had none), and BlockedSignals the signals bash's children had blocked (run's --blocked-signals).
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
    string? SshAuthSock,
    string ConfigDirectory,
    ReadOnlyMemory<byte> ConfigDirectoryBytes,
    ReadOnlyMemory<byte>? SshAuthSockBytes,
    ulong BlockedSignals,
    string Work,
    string RetentionDays
);
