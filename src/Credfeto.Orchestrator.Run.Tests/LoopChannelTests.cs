using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The loop's channel for real (slice 118 of ~123): a bash child reopening its ends through this process's descriptor
// table, as lib/pinned-exec's run_loop_next_item does, while WaitForwarding answers it
[SupportedOSPlatform("linux")]
public sealed class LoopChannelTests : TestBase, IDisposable
{
    // One round trip: next and the index, then one answer read a field at a time; prints "<kind> <index>" a line, or
    // "eof" when nothing could be read
    private const string ROUND =
        "ask() { local fd k='' n=''; printf 'next\\0%s\\0' \"$1\" 1<> \"/proc/$PPID/fd/$W\" || return 1; "
        + "exec {fd}< \"/proc/$PPID/fd/$R\" || return 1; "
        + "IFS= read -r -d '' -u \"$fd\" k || k=eof; [ \"$k\" != item ] || IFS= read -r -d '' -u \"$fd\" n; "
        + "exec {fd}<&-; printf '%s %s\\n' \"$k\" \"$n\" >> \"$OUT\"; }; "
        + "R=${1%:*}; W=${1#*:}; OUT=$2; ";

    private readonly string _directory;

    public LoopChannelTests()
    {
        this._directory = Path.Combine(AppContext.BaseDirectory, "loop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._directory);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._directory, recursive: true);
    }

    [Fact]
    public async Task TheChildGetsEachItemThenTheEndAsync()
    {
        (int status, string output) = await this.RunAsync(items: 2, script: "ask 0; ask 1; ask 2; ask 2; exit 5");

        Assert.Equal(expected: 5 << 8, actual: status);
        Assert.Equal(expected: "item 0\nitem 1\nend \nend \n", actual: output);
    }

    [Fact]
    public async Task AChildThatEndsMidLoopEndsTheWaitAsync()
    {
        (int status, string output) = await this.RunAsync(items: 3, script: "ask 0; exit 0");

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "item 0\n", actual: output);
    }

    [Fact]
    public async Task AChildThatNeverAsksIsWaitedForAsBeforeAsync()
    {
        (int status, string output) = await this.RunAsync(items: 3, script: "exit 3");

        Assert.Equal(expected: 3 << 8, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
    }

    // After anything that is not a request the run stops answering: the child reads the end of the file at once
    [Fact]
    public async Task AfterABadRequestTheChildReadsTheEndAsync()
    {
        (int status, string output) = await this.RunAsync(
            items: 3,
            script: "ask 0; printf 'junk\\0' 1<> \"/proc/$PPID/fd/$W\"; ask 1; ask 1; exit 0"
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "item 0\neof \neof \n", actual: output);
    }

    // The ends are close-on-exec: neither the child nor what it runs has them; it can only open them again
    [Fact]
    public async Task NoChildHasTheChannelsEndsAsync()
    {
        (int status, string output) = await this.RunAsync(
            items: 1,
            script: "export A B; A=$(readlink /proc/$PPID/fd/$R); B=$(readlink /proc/$PPID/fd/$W); "
                + "for f in /proc/$$/fd/*; do l=$(readlink $f); { [ \"$l\" = \"$A\" ] || [ \"$l\" = \"$B\" ]; } "
                + "&& echo \"has $f\" >> \"$OUT\"; done; "
                + "/bin/sh -c 'for f in /proc/self/fd/*; do l=$(readlink $f); "
                + "if [ \"$l\" = \"$A\" ] || [ \"$l\" = \"$B\" ]; then echo has; fi; done; exit 0' >> \"$OUT\"; "
                + "ask 0; exit 0"
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "item 0\n", actual: output);
    }

    private async Task<(int Status, string Output)> RunAsync(int items, string script)
    {
        ProcessImage process = new();
        LoopChannel? channel = process.OpenLoopChannel();
        Assert.NotNull(channel);
        string output = Path.Combine(this._directory, "answers");
        await File.WriteAllTextAsync(path: output, contents: string.Empty, cancellationToken: this.CancellationToken());

        LoopService loop = new(channel: channel, skeleton: new(items));
        bool stopped = false;

        try
        {
            int pid = process.Spawn(
                path: "/bin/bash"u8,
                arguments: Arguments("bash", "-c", ROUND + script, "bash", channel.Location, output),
                blockedSignals: 0
            );

            Assert.True(condition: pid > 0, userMessage: "the child started");

            int status = process.WaitForwarding(pid: pid, forward: 0, loop: loop);
            stopped = loop.Stopped;

            return (status, await File.ReadAllTextAsync(path: output, cancellationToken: this.CancellationToken()));
        }
        finally
        {
            process.Close(channel.ChildReads);
            process.Close(channel.FromChild);
            process.Close(channel.ChildWrites);

            if (!stopped)
            {
                process.Close(channel.ToChild);
            }
        }
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(params string[] arguments)
    {
        return [.. arguments.Select(argument => new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(argument)))];
    }
}
