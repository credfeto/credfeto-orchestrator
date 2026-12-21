using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// run's --start-up values (StartUpOptions): the bytes where they reach a message or a comparison, the text where they
// reach a command. The oneshot, checkout, state and config directories and the owner are UTF-8 (run refuses them
// otherwise), so their text and bytes agree. Owner is empty when main had none. SshAuthSockBytes is the socket's bytes
// (null when bash had none), and BlockedSignals the signals bash's children had blocked (run's --blocked-signals).
// StatusUrl, McpUrl, the three lists, LoginAttempts and LoginDelay (slice 115 of ~122) are the GitHub steps' values as
// bash passed them (run check refuses login values that are not plain decimal numbers). PrioritiesUrl,
// PrioritiesAttempts and PrioritiesDelay (slice 116 of ~122) are the work queue's, likewise.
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
)
{
    public ReadOnlyMemory<byte> StatusUrl { get; init; }

    public ReadOnlyMemory<byte> McpUrl { get; init; }

    public IReadOnlyList<ReadOnlyMemory<byte>> Components { get; init; } = [];

    public IReadOnlyList<ReadOnlyMemory<byte>> SeriousImpacts { get; init; } = [];

    public IReadOnlyList<ReadOnlyMemory<byte>> OutageStatuses { get; init; } = [];

    public string LoginAttempts { get; init; } = "3";

    public string LoginDelay { get; init; } = "2";

    public ReadOnlyMemory<byte> PrioritiesUrl { get; init; }

    public string PrioritiesAttempts { get; init; } = "3";

    public string PrioritiesDelay { get; init; } = "2";
}
