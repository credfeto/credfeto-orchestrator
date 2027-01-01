using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// Every case of the preload fixture: given the same files, the same provider and the same agent replies, the preload
// must send the agent exactly the requests the real ssh-add -q sent, byte for byte, and exit with its status. A case
// whose certificate expires is run at each second ssh-add may have read the clock at (before to after).
public sealed class SshKeyPreloadParityTests : TestBase
{
    private const string INTERNAL_PROVIDER = "internal";

    public static Task<TheoryData<int, string>> CasesAsync()
    {
        return SshKeyPreloadParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task ThePreloadSendsWhatSshAddSentAsync(int index, string name)
    {
        Assert.NotEmpty(name);
        CancellationToken cancellationToken = this.CancellationToken();
        SshKeyPreloadParityCase parity = await SshKeyPreloadParityFixture.CaseAsync(
            index: index,
            cancellationToken: cancellationToken
        );

        (int Status, IReadOnlyList<string> Requests) first = default;

        for (long now = parity.Before; now <= parity.After; now++)
        {
            (int Status, IReadOnlyList<string> Requests) run = await RunAsync(
                parity: parity,
                now: now,
                cancellationToken: cancellationToken
            );

            if (
                run.Status == parity.Status
                && run.Requests.SequenceEqual(second: parity.Requests, comparer: StringComparer.Ordinal)
            )
            {
                return;
            }

            if (now == parity.Before)
            {
                first = run;
            }
        }

        Assert.Equal(expected: parity.Requests, actual: first.Requests);
        Assert.Equal(expected: parity.Status, actual: first.Status);
    }

    private static async Task<(int Status, IReadOnlyList<string> Requests)> RunAsync(
        SshKeyPreloadParityCase parity,
        long now,
        CancellationToken cancellationToken
    )
    {
        using TestDirectory directory = new();
        using RecordingSshAgent agent = new(
            path: Path.Combine(path1: directory.Path, path2: "agent.sock"),
            reply: parity.Reply
        );
        FakeSshKeyFiles files = new(home: parity.Home, now: now);

        foreach (SshKeyPreloadParityFile file in parity.Files)
        {
            files.Add(path: parity.Home + "/.ssh/" + file.Name, content: file.Content, mode: file.Mode);
        }

        int status = await agent.WhileServingAsync(async () =>
            await new SshKeyPreloader(files).PreloadAsync(
                socket: Encoding.UTF8.GetBytes(agent.Path),
                provider: Encoding.UTF8.GetBytes(parity.Provider ?? INTERNAL_PROVIDER),
                cancellationToken: cancellationToken
            )
        );

        return (status, agent.Requests.ToList());
    }
}
