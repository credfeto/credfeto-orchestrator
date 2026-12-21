using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The run lock's and the digest lock's files, opened for real in this process: each stays open across the exec, as
// the files bash's redirections open do
[Collection(DescriptorSerial.Name)]
public sealed class StartUpToolsDescriptorTests : TestBase
{
    // O_CLOEXEC in the octal flags /proc/self/fdinfo shows
    private const int CLOSE_ON_EXEC = 0x80000;

    [Fact]
    [SupportedOSPlatform("linux")]
    public Task AFileOpenedOnTheDescriptorItGoesOnIsKeptOpenAcrossExecAsync()
    {
        int free = NextOpened();

        return this.OpenAndCheckAsync(at: free, expected: free);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public Task AFileMovedToTheDescriptorItGoesOnIsKeptOpenAcrossExecAsync()
    {
        int target = LowestFreeFrom(900);

        return this.OpenAndCheckAsync(at: target, expected: target);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public Task AFileWithNoPlaceGoesOnADescriptorFromTenAndIsKeptOpenAcrossExecAsync()
    {
        return this.OpenAndCheckAsync(at: null, expected: null);
    }

    // slice 116: the work queue's answer, opened again from 10 close-on-exec, so the commands run before the hand-back
    // never get it, and kept open across the exec only once the queue passed
    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task AHandedBackAnswerIsCloseOnExecUntilItIsKeptAsync()
    {
        string directory = Directory.CreateTempSubdirectory("s116-").FullName;

        try
        {
            string path = Path.Combine(directory, "tmp.answer");
            await File.WriteAllBytesAsync(
                path: path,
                bytes: "ok\00\0[]\00\0"u8.ToArray(),
                cancellationToken: this.CancellationToken()
            );
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: static () => [],
                error: TextWriter.Null
            );
            int opened = tools.OpenForHandBack(Encoding.UTF8.GetBytes(path));

            try
            {
                Assert.True(
                    opened >= RunLock.FirstVariableDescriptor,
                    userMessage: "descriptor " + opened.ToString(CultureInfo.InvariantCulture)
                );
                Assert.Equal(expected: CLOSE_ON_EXEC, actual: await this.FlagsAsync(opened) & CLOSE_ON_EXEC);
                Assert.True(tools.KeepAcrossExec(opened), userMessage: "kept");
                Assert.Equal(expected: 0, actual: await this.FlagsAsync(opened) & CLOSE_ON_EXEC);
            }
            finally
            {
                if (opened >= 0)
                {
                    tools.CloseDescriptor(opened);
                }
            }

            Assert.Equal(
                expected: -1,
                actual: tools.OpenForHandBack(Encoding.UTF8.GetBytes(Path.Combine(directory, "gone")))
            );
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [SupportedOSPlatform("linux")]
    private async Task OpenAndCheckAsync(int? at, int? expected)
    {
        string directory = Directory.CreateTempSubdirectory("s114-").FullName;

        try
        {
            StartUpTools tools = new(
                getVariable: static _ => null,
                environment: static () => [],
                error: TextWriter.Null
            );
            int opened = tools.OpenForWriting(
                path: Encoding.UTF8.GetBytes(Path.Combine(directory, "x.lock")),
                at: at,
                error: out int error
            );

            try
            {
                Assert.Equal(expected: 0, actual: error);
                Assert.Equal(expected: expected ?? opened, actual: opened);
                Assert.True(
                    opened >= (expected ?? RunLock.FirstVariableDescriptor),
                    userMessage: "descriptor " + opened.ToString(CultureInfo.InvariantCulture)
                );
                Assert.Equal(expected: 0, actual: await this.FlagsAsync(opened) & CLOSE_ON_EXEC);
            }
            finally
            {
                if (opened >= 0)
                {
                    tools.CloseDescriptor(opened);
                }
            }
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    // The descriptor the next open takes (the lowest free one, which is not always the lowest absent from
    // /proc/self/fd: one another thread is opening is taken already): a file opened and closed again
    private static int NextOpened()
    {
        string probe = Path.GetTempFileName();

        try
        {
            using (File.OpenHandle(path: probe))
            {
                return Directory
                    .EnumerateFileSystemEntries("/proc/self/fd")
                    .Where(entry => StringComparer.Ordinal.Equals(new FileInfo(entry).LinkTarget, probe))
                    .Select(static entry => int.Parse(Path.GetFileName(entry), CultureInfo.InvariantCulture))
                    .First();
            }
        }
        finally
        {
            File.Delete(probe);
        }
    }

    // A descriptor from first that no file is open on
    private static int LowestFreeFrom(int first)
    {
        HashSet<int> used =
        [
            .. Directory
                .EnumerateFileSystemEntries("/proc/self/fd")
                .Select(static entry => int.Parse(Path.GetFileName(entry), CultureInfo.InvariantCulture)),
        ];
        int descriptor = first;

        while (used.Contains(descriptor))
        {
            ++descriptor;
        }

        return descriptor;
    }

    private async Task<int> FlagsAsync(int descriptor)
    {
        string[] lines = await File.ReadAllLinesAsync(
            path: "/proc/self/fdinfo/" + descriptor.ToString(CultureInfo.InvariantCulture),
            cancellationToken: this.CancellationToken()
        );
        string line = lines.First(static l => l.StartsWith("flags:", StringComparison.Ordinal));

        return Convert.ToInt32(line["flags:".Length..].Trim(), fromBase: 8);
    }
}
