using System;
using System.Collections.Generic;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Run;

// The tool's own commands the tick and start-up steps call (slice 138 of 140 of #252, part 2): a call whose program is
// this process's own executable and whose verb runs here is run in this process (SelfCommands) with the standard files
// bash gave the child; another program, or a tool replaced by another executable, is still started (ChildProcess). Each
// method takes the arguments of the ChildProcess method it stands for, and its standard files are the ones that
// method gives a child. ChildProcess itself only ever starts a process
[SupportedOSPlatform("linux")]
internal static class ToolProcess
{
    // ChildProcess.Run
    public static int Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        bool discardOutput,
        ulong blockedSignals,
        int? input = null
    )
    {
        ShellOutput output = discardOutput ? ShellOutput.Null : ShellOutput.Inherit;
        ShellErrors errors = discardOutput ? ShellErrors.Output : ShellErrors.Null;
        ShellIo io = input is { } descriptor
            ? ShellIo.FromDescriptor(descriptor: descriptor, output: output, errors: errors)
            : ShellIo.Of(input: ShellInput.Inherit, output: output, errors: errors);

        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: io)?.Status
            ?? ChildProcess.Run(
                path: path,
                arguments: arguments,
                environment: environment,
                discardOutput: discardOutput,
                blockedSignals: blockedSignals,
                input: input
            );
    }

    // ChildProcess.Capture
    public static ChildOutput Capture(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ShellIo.ReadQuietly)
            ?? ChildProcess.Capture(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals
            );
    }

    // ChildProcess.Read
    public static ChildOutput Read(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ShellIo.ReadFromNull)
            ?? ChildProcess.Read(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals
            );
    }

    // ChildProcess.RunToOutput
    public static int RunToOutput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        int output
    )
    {
        return SelfCommands
            .Run(
                path: path,
                arguments: arguments,
                environment: environment,
                io: ShellIo.FromNull,
                outputDescriptor: output
            )
            ?.Status
            ?? ChildProcess.RunToOutput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                output: output
            );
    }

    // ChildProcess.RunPipedToOutput
    public static int RunPipedToOutput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input,
        int output
    )
    {
        ShellIo io = ShellIo.Piped(bytes: input, output: ShellOutput.Inherit, errors: ShellErrors.Inherit);

        return SelfCommands
            .Run(path: path, arguments: arguments, environment: environment, io: io, outputDescriptor: output)
            ?.Status
            ?? ChildProcess.RunPipedToOutput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input,
                output: output
            );
    }

    // ChildProcess.RunFromNull
    public static int RunFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        return SelfCommands
            .Run(path: path, arguments: arguments, environment: environment, io: ShellIo.FromNull)
            ?.Status
            ?? ChildProcess.RunFromNull(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals
            );
    }

    // ChildProcess.ReadFromInputQuietly
    public static ChildOutput ReadFromInputQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input
    )
    {
        ShellIo io = ShellIo.Piped(bytes: input, output: ShellOutput.Capture, errors: ShellErrors.Null);

        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: io)
            ?? ChildProcess.ReadFromInputQuietly(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input
            );
    }

    // ChildProcess.ReadFromInput
    public static ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input
    )
    {
        ShellIo io = ShellIo.Piped(bytes: input, output: ShellOutput.Capture, errors: ShellErrors.Inherit);

        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: io)
            ?? ChildProcess.ReadFromInput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input
            );
    }

    // ChildProcess.ReadFromInputQuietlyAsynchronously
    public static ChildOutput ReadFromInputQuietlyAsynchronously(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ReadOnlyMemory<byte> input
    )
    {
        ShellIo io = ShellIo.Piped(bytes: input, output: ShellOutput.Capture, errors: ShellErrors.Null);

        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: io)
            ?? ChildProcess.ReadFromInputQuietlyAsynchronously(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input
            );
    }

    // ChildProcess.Shell
    public static ChildOutput Shell(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        ShellIo io
    )
    {
        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: io)
            ?? ChildProcess.Shell(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                io: io
            );
    }

    // ChildProcess.ReadQuietly
    public static ChildOutput ReadQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        return SelfCommands.Run(
            path: path,
            arguments: arguments,
            environment: environment,
            io: ShellIo.ReadFromNullQuietly
        )
            ?? ChildProcess.ReadQuietly(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals
            );
    }

    // ChildProcess.ReadFromDescriptorQuietly
    public static ChildOutput ReadFromDescriptorQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals,
        int input
    )
    {
        ShellIo io = ShellIo.FromDescriptor(descriptor: input, output: ShellOutput.Capture, errors: ShellErrors.Null);

        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: io)
            ?? ChildProcess.ReadFromDescriptorQuietly(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals,
                input: input
            );
    }

    // ChildProcess.RunAsIs
    public static int RunAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ulong blockedSignals
    )
    {
        return SelfCommands.Run(path: path, arguments: arguments, environment: environment, io: ShellIo.AsIs)?.Status
            ?? ChildProcess.RunAsIs(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: blockedSignals
            );
    }
}
